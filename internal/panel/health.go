package panel

import (
	"context"
	"crypto/tls"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/netip"
	"net/url"
	"strings"
	"sync"
	"time"

	"golang.org/x/net/proxy"

	"github.com/Sir-MmD/dns-ui/internal/config"
)

// The panel checks the relay itself: it reaches the first domains of a group through the same
// outbound a client uses and warns on Telegram when one stops answering. This is what showed a
// learned name that resolved to the filter address, or an exit the site refuses.
var (
	healthMu   sync.Mutex
	healthLast time.Time
	healthDown = map[string]bool{}      // key -> down, so an alert goes out once per change
	healthSent = map[string]string{}    // note key -> the day it was sent
	healthRun  = make(chan struct{}, 1) // one check at a time
)

// healthJob starts the relay check when the interval has passed.
func (p *Panel) healthJob(ctx context.Context) {
	h := config.LoadHealth(p.DB)
	if h.IntervalM <= 0 {
		return
	}
	healthMu.Lock()
	due := time.Since(healthLast) >= time.Duration(h.IntervalM)*time.Minute
	if due {
		healthLast = time.Now()
	}
	healthMu.Unlock()
	if !due {
		return
	}
	select {
	case healthRun <- struct{}{}:
	default:
		return // the previous check still runs
	}
	go func() {
		defer func() { <-healthRun }()
		p.healthCheck(ctx, h)
	}()
}

// healthGroup is one domain the check reaches, with the group it belongs to.
type healthGroup struct {
	Name  string
	Group string
}

// healthCheck reaches up to two domains of every Layer 7 group and reports the changes.
func (p *Panel) healthCheck(ctx context.Context, h config.Health) {
	groups, err := p.DB.Groups()
	if err != nil {
		return
	}
	dial := p.egressDial()
	var targets []healthGroup
	for _, g := range groups {
		if !g.Enabled || g.Layer != "L7" || len(g.Domains) == 0 {
			continue
		}
		n := 0
		for _, d := range g.Domains {
			d = strings.TrimSpace(strings.ToLower(d))
			// patterns and the dead names of a geosite list are not worth a check, and a name this
			// server cannot resolve at all would only repeat the same warning
			if !config.ValidHost(d) {
				continue
			}
			lctx, lcancel := context.WithTimeout(ctx, 4*time.Second)
			_, lerr := net.DefaultResolver.LookupHost(lctx, d)
			lcancel()
			if lerr != nil {
				continue
			}
			targets = append(targets, healthGroup{Name: d, Group: g.Name})
			if n++; n >= 2 {
				break
			}
		}
	}
	bad := 0
	for _, t := range targets {
		if ctx.Err() != nil {
			return
		}
		cctx, cancel := context.WithTimeout(ctx, 20*time.Second)
		err := reachThrough(cctx, dial, t.Name)
		cancel()
		key := "relay:" + t.Name
		was := healthDown[key]
		if err != nil {
			bad++
			healthDown[key] = true
			if !was {
				p.healthNote(ctx, key, fmt.Sprintf("DNS-UI: %s cannot be reached through the relay: %v. Group: %s.", t.Name, err, t.Group))
			}
			continue
		}
		delete(healthDown, key)
		if was {
			p.healthNote(ctx, key, fmt.Sprintf("DNS-UI: %s answers through the relay again. Group: %s.", t.Name, t.Group))
		}
	}
	p.Log.Info("relay check", "comp", "health", "names", len(targets), "failing", bad)
	p.healthClients(ctx, h)
	p.healthService(ctx)
}

// healthClients warns when a client has no address, or is close to its quota, once a day.
func (p *Panel) healthClients(ctx context.Context, h config.Health) {
	if !h.Alerts {
		return
	}
	clients, err := p.DB.Clients()
	if err != nil {
		return
	}
	pct := h.QuotaPct
	if pct <= 0 || pct > 100 {
		pct = 80
	}
	day := time.Now().Format("2006-01-02")
	for _, c := range clients {
		if !c.Enabled {
			continue
		}
		if len(c.IPs) == 0 && c.DDNSIP == "" {
			p.healthDayNote(ctx, "addr:"+fmt.Sprint(c.ID), day, fmt.Sprintf("DNS-UI: client %s has no address yet. It gets no answer until it adds an IP or announces one at its portal link.", c.Name))
		}
		used := 0.0
		quota := 0.0
		if c.DailyReq > 0 {
			used, quota = float64(c.UsedReq), float64(c.DailyReq)
			if c.ReqDay != day && c.ReqDay != "" {
				used = 0
			}
		} else if c.LimitGB > 0 {
			used, quota = float64(c.UsedBytes), c.LimitGB*1e9
		}
		if quota > 0 && used*100 >= quota*float64(pct) {
			// a request quota counts requests; a traffic quota counts bytes
			amount := fmt.Sprintf("%d of %d requests", int64(used), int64(quota))
			if c.DailyReq == 0 {
				amount = humanBytes(int64(used)) + " of " + humanBytes(int64(quota))
			}
			p.healthDayNote(ctx, "quota:"+fmt.Sprint(c.ID), day, fmt.Sprintf("DNS-UI: client %s has used %d%% of its quota (%s).", c.Name, int(used*100/quota), amount))
		}
	}
}

// healthNote sends one relay message on Telegram, when Telegram is on.
func (p *Panel) healthNote(ctx context.Context, key, text string) {
	t := config.LoadTelegram(p.DB)
	if !t.Enabled || t.Token == "" || t.ChatID == "" {
		p.Log.Warn("relay check", "comp", "health", "note", text)
		return
	}
	cctx, cancel := context.WithTimeout(ctx, 30*time.Second)
	defer cancel()
	if err := p.tgSend(cctx, t, text); err != nil {
		p.Log.Warn("relay check message not sent", "comp", "health", "err", err)
	}
}

// healthDayNote sends one message a day for a key.
func (p *Panel) healthDayNote(ctx context.Context, key, day, text string) {
	healthMu.Lock()
	older := healthSent[key]
	healthSent[key] = day
	if len(healthSent) > 2000 {
		healthSent = map[string]string{}
	}
	healthMu.Unlock()
	if older == day {
		return
	}
	p.healthNote(ctx, key, text)
}

// egressDial returns the dialer the panel itself uses to reach the internet the way a client
// does: through the node proxy when one is set, directly otherwise.
func (p *Panel) egressDial() func(network, addr string) (net.Conn, error) {
	direct := func(network, addr string) (net.Conn, error) {
		return (&net.Dialer{Timeout: 12 * time.Second}).Dial(network, addr)
	}
	raw := strings.TrimSpace(config.LoadGeneral(p.DB).NodeProxy)
	if raw == "" {
		return direct
	}
	u, err := url.Parse(raw)
	if err != nil || u.Host == "" {
		return direct
	}
	var auth *proxy.Auth
	if u.User != nil {
		pass, _ := u.User.Password()
		auth = &proxy.Auth{User: u.User.Username(), Password: pass}
	}
	pd, err := proxy.SOCKS5("tcp", u.Host, auth, &net.Dialer{Timeout: 12 * time.Second})
	if err != nil {
		return direct
	}
	cd, ok := pd.(proxy.ContextDialer)
	if !ok {
		return direct
	}
	return func(network, addr string) (net.Conn, error) {
		return cd.DialContext(context.Background(), network, addr)
	}
}

// dohLookupThrough asks Cloudflare for the A records of name over the given dialer. The plain
// resolvers here answer a blocked name with a 10.10.34.x address, so the check needs this path.
func dohLookupThrough(dial func(network, addr string) (net.Conn, error), name string) ([]netip.Addr, error) {
	tr := &http.Transport{
		DialContext:       func(_ context.Context, network, addr string) (net.Conn, error) { return dial(network, addr) },
		TLSClientConfig:   &tls.Config{ServerName: "cloudflare-dns.com"},
		DisableKeepAlives: true,
	}
	defer tr.CloseIdleConnections()
	hc := &http.Client{Transport: tr, Timeout: 8 * time.Second}
	u := "https://1.1.1.1/dns-query?name=" + url.QueryEscape(name) + "&type=A"
	req, err := http.NewRequest(http.MethodGet, u, nil)
	if err != nil {
		return nil, err
	}
	req.Header.Set("Accept", "application/dns-json")
	resp, err := hc.Do(req)
	if err != nil {
		return nil, err
	}
	defer resp.Body.Close()
	body, err := io.ReadAll(io.LimitReader(resp.Body, 64<<10))
	if err != nil {
		return nil, err
	}
	var out struct {
		Answer []struct {
			Type int    `json:"type"`
			Data string `json:"data"`
		} `json:"Answer"`
	}
	if err := json.Unmarshal(body, &out); err != nil {
		return nil, err
	}
	var ips []netip.Addr
	for _, a := range out.Answer {
		if a.Type != 1 {
			continue
		}
		if ip, err := netip.ParseAddr(a.Data); err == nil && ip.Is4() {
			ips = append(ips, ip)
		}
	}
	if len(ips) == 0 {
		return nil, fmt.Errorf("no address")
	}
	return ips, nil
}

// reachThrough finds the real address of name and completes a TLS handshake with it through the
// outbound: the same two steps a relayed client connection takes.
func reachThrough(ctx context.Context, dial func(network, addr string) (net.Conn, error), name string) error {
	ips, err := dohLookupThrough(dial, name)
	if err != nil {
		return fmt.Errorf("resolve: %w", err)
	}
	var last error
	for _, ip := range ips {
		c, err := dial("tcp", netip.AddrPortFrom(ip, 443).String())
		if err != nil {
			last = err
			continue
		}
		tc := tls.Client(c, &tls.Config{ServerName: name, InsecureSkipVerify: true}) //nolint:gosec
		c.SetDeadline(time.Now().Add(12 * time.Second))
		err = tc.HandshakeContext(ctx)
		tc.Close()
		if err == nil {
			return nil
		}
		last = err
	}
	if last == nil {
		last = fmt.Errorf("no address")
	}
	return fmt.Errorf("connect: %w", last)
}
