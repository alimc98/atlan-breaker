package panel

import (
	"net/netip"
	"strconv"
	"strings"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/dnssrv"
	"github.com/Sir-MmD/dns-ui/internal/engine"
	"github.com/Sir-MmD/dns-ui/internal/logs"
	"github.com/Sir-MmD/dns-ui/internal/match"
	"github.com/Sir-MmD/dns-ui/internal/resolver"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

// outPort is the local SOCKS port of a managed outbound (0 means the default).
func outPort(n *store.Node) int {
	if n.OutPort > 0 {
		return n.OutPort
	}
	if n.OutMode == "vless" {
		return 1080
	}
	return 40001
}

// nodeSocks is the socks5 URL the node's engine dials through.
func nodeSocks(n *store.Node) string {
	switch n.OutMode {
	case "warp", "vless":
		return "socks5://127.0.0.1:" + strconv.Itoa(outPort(n))
	case "socks":
		return strings.TrimSpace(n.OutURI)
	}
	return n.Egress
}

// nodeOutbound is the spec for a proxy the node runs itself (warp or vless).
func nodeOutbound(n *store.Node) *engine.OutboundConf {
	if n.OutMode != "warp" && n.OutMode != "vless" {
		return nil
	}
	o := &engine.OutboundConf{Mode: n.OutMode, Port: outPort(n), Fallback: n.OutFallback}
	if n.OutMode == "vless" {
		x, err := xrayClient(n.OutURI, o.Port)
		if err != nil {
			return nil // saveNode checks links: old data that no longer parses
		}
		o.Xray = x
	}
	return o
}

// snapshot is everything read from the database for one rebuild.
type snapshot struct {
	groups  []*store.Group
	nodes   []*store.Node
	clients []*store.Client
	gen     config.General
	dns     config.DNS
}

func (p *Panel) snapshot() (*snapshot, error) {
	s := &snapshot{gen: config.LoadGeneral(p.DB), dns: config.LoadDNS(p.DB)}
	var err error
	if s.groups, err = p.DB.Groups(); err != nil {
		return nil, err
	}
	if s.nodes, err = p.DB.Nodes(); err != nil {
		return nil, err
	}
	if s.clients, err = p.DB.Clients(); err != nil {
		return nil, err
	}
	return s, nil
}

// clientBlocked reports whether a client may not use the service now.
func clientBlocked(c *store.Client) bool {
	if !c.Enabled {
		return true
	}
	if c.Expires != "" {
		if t, err := time.ParseInLocation("2006-01-02", c.Expires, time.Local); err == nil && time.Now().After(t.Add(24*time.Hour)) {
			return true
		}
	}
	// over the limit with no speed left: stopped
	if c.LimitGB > 0 && c.SpeedMbps <= 0 && float64(c.UsedBytes) >= c.LimitGB*1e9 {
		return true
	}
	if c.DailyReq > 0 && c.ReqDay == today() && c.UsedReq >= c.DailyReq {
		return true
	}
	return false
}

func today() string { return time.Now().Format("2006-01-02") }

// rebuildSoon coalesces bursts of announces into one rebuild: the first call
// schedules a rebuild 2 seconds out, later calls inside that window only keep
// the schedule alive. The full Rebuild is too heavy to run per request.
func (p *Panel) rebuildSoon() {
	p.rebuildMu.Lock()
	defer p.rebuildMu.Unlock()
	if p.rebuildTimer != nil {
		p.rebuildTimer.Reset(2 * time.Second)
		return
	}
	p.rebuildTimer = time.AfterFunc(2*time.Second, func() {
		p.rebuildMu.Lock()
		p.rebuildTimer = nil
		p.rebuildMu.Unlock()
		if p.DNS == nil {
			return // a bare panel has nothing to republish into
		}
		p.Rebuild()
	})
}

// Rebuild reads the database and pushes the result to the DNS server, the local engine and
// every node. It is called after every change.
func (p *Panel) Rebuild() {
	p.buildMu.Lock()
	defer p.buildMu.Unlock()
	s, err := p.snapshot()
	if err != nil {
		p.Log.Error("rebuild failed", "err", err)
		return
	}
	ver := time.Now().UnixNano()
	p.cfgVer.Store(ver)

	// DNS policy
	pol := dnssrv.NewPolicy()
	pol.Whitelist = s.gen.Whitelist
	if s.dns.TTL > 0 {
		pol.TTL = uint32(s.dns.TTL)
	}
	nodeByID := map[int64]*store.Node{}
	for _, n := range s.nodes {
		nodeByID[n.ID] = n
		if !n.Enabled {
			continue
		}
		t := &dnssrv.Target{NodeID: n.ID, Name: n.Name}
		t.Addr4, _ = netip.ParseAddr(n.Addr)
		t.Addr6, _ = netip.ParseAddr(n.Addr6)
		t.Up = p.nodes.nodeAlive(n.ID)
		t.Addr4, _ = netip.ParseAddr(n.Addr)
		t.Addr6, _ = netip.ParseAddr(n.Addr6)
		pol.Targets[n.ID] = t
	}
	var mg []match.Group
	for _, g := range s.groups {
		n := nodeByID[g.NodeID]
		if !g.Enabled || n == nil || !n.Enabled {
			continue
		}
		r := &dnssrv.GroupRule{ID: g.ID, Name: g.Name, Layer: logs.L7, NodeID: g.NodeID, Mode: g.ExitMode}
		if g.Layer == "L4" {
			r.Layer = logs.L4
			r.Pool, _ = netip.ParseAddr(g.PoolIP)
			if !r.Pool.IsValid() {
				continue
			}
		} else {
			// the failover exits of an entry relay, in configured order: a dead
			// entry node makes the DNS answer the first live one instead
			for _, xid := range g.ExitIDs {
				if xid == g.NodeID {
					continue
				}
				if at, ok := pol.Targets[xid]; ok {
					r.Alternates = append(r.Alternates, at)
				}
			}
		}
		pol.Groups[g.ID] = r
		mg = append(mg, match.Group{ID: g.ID, Domains: g.Domains, Geosite: g.Geosite})
	}
	pol.Matcher = match.Build(mg, p.Geo.Get().Site)
	if len(pol.Matcher.Missing) > 0 {
		p.Log.Warn("geosite categories not found", "comp", "dns", "names", pol.Matcher.Missing)
	}
	var ccs []engine.ClientConf
	for _, c := range s.clients {
		cr := &dnssrv.ClientRule{ID: c.ID, Name: c.Name, All: c.AllGroups, Groups: map[int64]bool{}, Blocked: clientBlocked(c)}
		for _, g := range c.Groups {
			cr.Groups[g] = true
		}
		ips := clientAddrs(c)
		pol.AddClient(cr, ips)
		ccs = append(ccs, engine.ClientConf{ID: c.ID, IPs: ips, All: c.AllGroups, Groups: c.Groups, Blocked: cr.Blocked})
	}
	p.DNS.SetPolicy(pol)
	if p.learner != nil {
		if s.dns.LearnOff {
			p.DNS.SetLearner(nil)
		} else {
			p.DNS.SetLearner(p.learner)
		}
	}
	cache := 0
	if s.dns.Cache {
		cache = 50000
	}
	if r, err := resolver.New(s.dns.Upstreams, cache); err == nil {
		p.DNS.SetResolver(r)
	} else {
		p.Log.Error("bad upstream", "comp", "dns", "err", err)
	}
	p.Log.Info("rules loaded", "comp", "dns", "groups", len(pol.Groups), "rules", pol.Matcher.Rules)

	// engine configs, one per node
	throttle := p.usage.throttles(s)
	var trusted []string
	var localID int64
	for _, n := range s.nodes {
		if n.Local {
			localID = n.ID
			for _, a := range []string{n.Addr, n.Addr6} {
				if a != "" {
					trusted = append(trusted, a)
				}
			}
		}
	}
	hasExit := func(g *store.Group, id int64) bool {
		for _, x := range g.ExitIDs {
			if x == id {
				return true
			}
		}
		return false
	}
	for _, n := range s.nodes {
		eg := nodeSocks(n)
		cfg := engine.Config{Version: ver, NodeID: n.ID, L7: n.Enabled && n.L7, L4: n.Enabled && n.L4, Pool: n.Pool,
			Whitelist: s.gen.Whitelist, Clients: ccs, Throttle: throttle, Upstreams: s.dns.Upstreams, Geo: p.Geo.Get().Version,
			Egress: eg, EgressFB: n.OutFallback && eg != "", Outbound: nodeOutbound(n)}
		if !n.Local {
			cfg.Trusted = append(cfg.Trusted, trusted...)
			// a relayed connection reaches an exit from another server of the fleet, or from
			// the exit itself when the tunnel ends there: trust all of them, never the world
			for _, o := range s.nodes {
				if o.Addr != "" {
					cfg.Trusted = append(cfg.Trusted, o.Addr)
				}
				if o.Addr6 != "" {
					cfg.Trusted = append(cfg.Trusted, o.Addr6)
				}
			}
			cfg.Trusted = append(cfg.Trusted, "127.0.0.1", "::1")
		}
		for _, g := range s.groups {
			if !g.Enabled {
				continue
			}
			if g.NodeID == n.ID {
				conf := engine.GroupConf{ID: g.ID, Name: g.Name, Layer: g.Layer, Domains: g.Domains, Geosite: g.Geosite, Pool: g.PoolIP, Ports: g.Ports}
				if g.Layer == "L7" {
					// an entry relay hands the connection to the group's exit servers
					conf.Mode = g.ExitMode
					for _, xid := range g.ExitIDs {
						x := nodeByID[xid]
						if x == nil || !x.Enabled || !x.L7 || x.Addr == "" {
							continue
						}
						conf.Exits = append(conf.Exits, engine.ExitConf{ID: x.ID, Addr: x.Addr, Port: x.L7Port})
					}
				}
				cfg.Groups = append(cfg.Groups, conf)
			} else if g.Layer == "L7" && hasExit(g, n.ID) {
				// this node is an exit for the group: it matches the same names, but forwards
				// to the real site. The entry relay is trusted (the client IP it sends).
				cfg.Groups = append(cfg.Groups, engine.GroupConf{ID: g.ID, Name: g.Name, Layer: "L7", Domains: g.Domains, Geosite: g.Geosite})
			}
		}
		cfg.Trusted = dedupeStrings(cfg.Trusted)
		if n.Local {
			if err := p.Engine.Apply(cfg); err != nil {
				p.Log.Error("local engine", "comp", "engine", "err", err)
			}
			p.out.Apply(cfg.Outbound) // the panel server is a node too: it runs its own outbound
			continue
		}
		p.nodes.setConfig(n, cfg)
	}
	p.nodes.sync(s.nodes)
	p.updateNginxMap(s, localID)
}

func dedupeStrings(in []string) []string {
	if len(in) == 0 {
		return nil
	}
	seen := map[string]bool{}
	out := in[:0]
	for _, s := range in {
		if s != "" && !seen[s] {
			seen[s] = true
			out = append(out, s)
		}
	}
	return out
}
