package store

import (
	"database/sql"
	"errors"
	"strings"
)

// Port is one Layer 4 port row: protocol tcp, udp or both, a port and an optional last port.
type Port struct {
	Proto string `json:"proto"`
	From  int    `json:"from"`
	To    int    `json:"to,omitempty"`
}

// Last is the last port of the row.
func (p Port) Last() int {
	if p.To >= p.From {
		return p.To
	}
	return p.From
}

// Overlaps reports whether two rows share a protocol and a port.
func (p Port) Overlaps(q Port) bool {
	proto := p.Proto == "both" || q.Proto == "both" || p.Proto == q.Proto
	return proto && p.From <= q.Last() && q.From <= p.Last()
}

// Group is a DNS group.
type Group struct {
	ID       int64    `json:"id"`
	Name     string   `json:"name"`
	Enabled  bool     `json:"enabled"`
	Position int      `json:"position"`
	Domains  []string `json:"domains"`
	Geosite  []string `json:"geosite"`
	Layer    string   `json:"layer"` // L7 or L4
	NodeID   int64    `json:"node_id"`
	// ExitIDs are the foreign servers an entry relay hands this group's connections to.
	// The group's own node answers DNS and relays; the exits forward to the real site.
	ExitIDs  []int64 `json:"exit_node_ids"`
	ExitMode string  `json:"exit_mode"` // rr (round robin), single (first exit only), failover
	PoolIP   string  `json:"pool_ip"`
	PoolAuto bool    `json:"pool_auto"`
	Ports    []Port  `json:"ports"`
	Created  int64   `json:"created"`
	Updated  int64   `json:"updated"`
}

// NodeInfo is what a node last reported about itself.
type NodeInfo struct {
	Version  string   `json:"version,omitempty"`
	Arch     string   `json:"arch,omitempty"`
	Addrs    []string `json:"addrs,omitempty"` // addresses found on its interfaces
	CC       string   `json:"cc,omitempty"`
	Started  int64    `json:"started,omitempty"`
	LastSeen int64    `json:"last_seen,omitempty"`
	Error    string   `json:"error,omitempty"`
	Docker   bool     `json:"docker,omitempty"` // runs in the Docker image
}

// Node is a forwarding server. The panel server itself is the node with Local=true.
type Node struct {
	ID      int64    `json:"id"`
	Name    string   `json:"name"`
	Local   bool     `json:"local"`
	Enabled bool     `json:"enabled"`
	Addr    string   `json:"addr"`
	Addr6   string   `json:"addr6"`
	APIPort int      `json:"api_port"`
	L7      bool     `json:"l7"`
	L4      bool     `json:"l4"`
	Pool    []string `json:"pool"`
	L7Port  int      `json:"l7_port"` // public Layer 7 TLS port (exits are dialed on this)
	Egress  string   `json:"egress"`  // socks5 URL for this node's outgoing L7 dials (WARP, VLESS)
	// Outbound is how this node's outgoing Layer 7 connections leave it. Modes warp and vless
	// are managed: the node runs its own proxy (usque or xray) on 127.0.0.1:OutPort.
	OutMode     string   `json:"out_mode"`     // "", warp, vless, socks
	OutURI      string   `json:"out_uri"`      // vless:// link (vless) or socks5 URL (socks)
	OutPort     int      `json:"out_port"`     // local SOCKS port of a managed outbound
	OutFallback bool     `json:"out_fallback"` // try a direct connection first, the outbound when that fails
	CertSerial  string   `json:"-"`
	CertExpires int64    `json:"cert_expires"`
	JoinHash    string   `json:"-"`
	JoinExpires int64    `json:"join_expires"`
	Joined      bool     `json:"joined"`
	Info        NodeInfo `json:"info"`
	Created     int64    `json:"created"`
}

// Client is a whitelisted user (used only when the whitelist is on).
type Client struct {
	ID          int64    `json:"id"`
	Name        string   `json:"name"`
	Enabled     bool     `json:"enabled"`
	IPs         []string `json:"ips"`
	AllGroups   bool     `json:"all_groups"`
	Groups      []int64  `json:"groups"`
	LimitGB     float64  `json:"limit_gb"`
	SpeedMbps   float64  `json:"speed_mbps"`
	Reset       string   `json:"reset"` // never, month, week, day
	Expires     string   `json:"expires"`
	UsedBytes   int64    `json:"used_bytes"`
	UpBytes     int64    `json:"up_bytes"`
	DownBytes   int64    `json:"down_bytes"`
	PeriodStart int64    `json:"period_start"`
	DailyReq    int64    `json:"daily_req"`
	UsedReq     int64    `json:"used_req"`
	ReqDay      string   `json:"-"`
	// DDNS is the secret of this client's IP update link (/ddns/<token>) and portal page
	// (/my/<token>); DDNSIP is the address it last announced.
	DDNS    string `json:"ddns"`
	DDNSIP  string `json:"ddns_ip"`
	Created int64  `json:"created"`
}

// ---- nodes ----

const nodeCols = `id,name,local,enabled,addr,addr6,api_port,l7,l4,pool,l7_port,egress,out_mode,out_uri,out_port,out_fallback,cert_serial,cert_expires,join_hash,join_expires,joined,info,created`

func scanNode(sc interface{ Scan(...any) error }) (*Node, error) {
	var n Node
	var local, en, l7, l4, joined, fb int
	var pool, info string
	if err := sc.Scan(&n.ID, &n.Name, &local, &en, &n.Addr, &n.Addr6, &n.APIPort, &l7, &l4, &pool, &n.L7Port, &n.Egress,
		&n.OutMode, &n.OutURI, &n.OutPort, &fb, &n.CertSerial, &n.CertExpires, &n.JoinHash, &n.JoinExpires, &joined, &info, &n.Created); err != nil {
		return nil, err
	}
	n.Local, n.Enabled, n.L7, n.L4, n.Joined, n.OutFallback = local == 1, en == 1, l7 == 1, l4 == 1, joined == 1, fb == 1
	if n.L7Port == 0 {
		n.L7Port = 443
	}
	unjs(pool, &n.Pool)
	unjs(info, &n.Info)
	if n.Pool == nil {
		n.Pool = []string{}
	}
	return &n, nil
}

func (d *DB) Nodes() ([]*Node, error) {
	rows, err := d.R.Query(`SELECT ` + nodeCols + ` FROM nodes ORDER BY local DESC, id`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []*Node
	for rows.Next() {
		n, err := scanNode(rows)
		if err != nil {
			return nil, err
		}
		out = append(out, n)
	}
	return out, rows.Err()
}

func (d *DB) Node(id int64) (*Node, error) {
	n, err := scanNode(d.R.QueryRow(`SELECT `+nodeCols+` FROM nodes WHERE id=?`, id))
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	return n, err
}

func (d *DB) LocalNode() (*Node, error) {
	n, err := scanNode(d.R.QueryRow(`SELECT ` + nodeCols + ` FROM nodes WHERE local=1`))
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	return n, err
}

func (d *DB) SaveNode(n *Node) error {
	if n.Pool == nil {
		n.Pool = []string{}
	}
	if n.ID == 0 {
		n.Created = now()
		if n.L7Port == 0 {
			n.L7Port = 443
		}
		res, err := d.W.Exec(`INSERT INTO nodes(name,local,enabled,addr,addr6,api_port,l7,l4,pool,l7_port,egress,out_mode,out_uri,out_port,out_fallback,cert_serial,cert_expires,join_hash,join_expires,joined,info,created)
			VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)`, n.Name, b2i(n.Local), b2i(n.Enabled), n.Addr, n.Addr6, n.APIPort, b2i(n.L7), b2i(n.L4), js(n.Pool), n.L7Port, n.Egress,
			n.OutMode, n.OutURI, n.OutPort, b2i(n.OutFallback), n.CertSerial, n.CertExpires, n.JoinHash, n.JoinExpires, b2i(n.Joined), js(n.Info), n.Created)
		if err != nil {
			return uniq(err, "a node with this name exists")
		}
		n.ID, _ = res.LastInsertId()
		return nil
	}
	if n.L7Port == 0 {
		n.L7Port = 443
	}
	_, err := d.W.Exec(`UPDATE nodes SET name=?,enabled=?,addr=?,addr6=?,api_port=?,l7=?,l4=?,pool=?,l7_port=?,egress=?,out_mode=?,out_uri=?,out_port=?,out_fallback=?,join_hash=?,join_expires=?,joined=?,info=? WHERE id=?`,
		n.Name, b2i(n.Enabled), n.Addr, n.Addr6, n.APIPort, b2i(n.L7), b2i(n.L4), js(n.Pool), n.L7Port, n.Egress,
		n.OutMode, n.OutURI, n.OutPort, b2i(n.OutFallback), n.JoinHash, n.JoinExpires, b2i(n.Joined), js(n.Info), n.ID)
	return uniq(err, "a node with this name exists")
}

// SetNodeCert records a node's new certificate. SaveNode leaves these columns alone, so a
// renewal is never undone by a save of an older copy of the node.
func (d *DB) SetNodeCert(id int64, serial string, expires int64) error {
	_, err := d.W.Exec(`UPDATE nodes SET cert_serial=?, cert_expires=? WHERE id=?`, serial, expires, id)
	return err
}

// SetNodeInfo stores what a node reported without touching its settings.
func (d *DB) SetNodeInfo(id int64, info NodeInfo) error {
	_, err := d.W.Exec(`UPDATE nodes SET info=? WHERE id=?`, js(info), id)
	return err
}

func (d *DB) DeleteNode(id int64) error {
	var n int
	d.R.QueryRow(`SELECT COUNT(*) FROM groups WHERE node_id=?`, id).Scan(&n)
	if n > 0 {
		return errors.New("move or delete the DNS groups that forward to this node first")
	}
	_, err := d.W.Exec(`DELETE FROM nodes WHERE id=? AND local=0`, id)
	return err
}

// ---- groups ----

const groupCols = `id,name,enabled,position,domains,geosite,layer,node_id,exit_node_ids,exit_mode,pool_ip,pool_auto,ports,created,updated`

func scanGroup(sc interface{ Scan(...any) error }) (*Group, error) {
	var g Group
	var en, auto int
	var doms, geo, exits, ports string
	if err := sc.Scan(&g.ID, &g.Name, &en, &g.Position, &doms, &geo, &g.Layer, &g.NodeID, &exits, &g.ExitMode, &g.PoolIP, &auto, &ports, &g.Created, &g.Updated); err != nil {
		return nil, err
	}
	g.Enabled, g.PoolAuto = en == 1, auto == 1
	unjs(doms, &g.Domains)
	unjs(geo, &g.Geosite)
	unjs(exits, &g.ExitIDs)
	unjs(ports, &g.Ports)
	if g.Domains == nil {
		g.Domains = []string{}
	}
	if g.Geosite == nil {
		g.Geosite = []string{}
	}
	if g.ExitIDs == nil {
		g.ExitIDs = []int64{}
	}
	if g.ExitMode == "" {
		g.ExitMode = "rr"
	}
	if g.Ports == nil {
		g.Ports = []Port{}
	}
	return &g, nil
}

func (d *DB) Groups() ([]*Group, error) {
	rows, err := d.R.Query(`SELECT ` + groupCols + ` FROM groups ORDER BY position, id`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []*Group
	for rows.Next() {
		g, err := scanGroup(rows)
		if err != nil {
			return nil, err
		}
		out = append(out, g)
	}
	return out, rows.Err()
}

func (d *DB) Group(id int64) (*Group, error) {
	g, err := scanGroup(d.R.QueryRow(`SELECT `+groupCols+` FROM groups WHERE id=?`, id))
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	return g, err
}

func (d *DB) SaveGroup(g *Group) error {
	g.Updated = now()
	if g.ExitMode == "" {
		g.ExitMode = "rr"
	}
	if g.ExitIDs == nil {
		g.ExitIDs = []int64{}
	}
	if g.ID == 0 {
		g.Created = g.Updated
		if g.Position == 0 {
			d.R.QueryRow(`SELECT COALESCE(MAX(position),0)+1 FROM groups`).Scan(&g.Position)
		}
		res, err := d.W.Exec(`INSERT INTO groups(name,enabled,position,domains,geosite,layer,node_id,exit_node_ids,exit_mode,pool_ip,pool_auto,ports,created,updated) VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?)`,
			g.Name, b2i(g.Enabled), g.Position, js(g.Domains), js(g.Geosite), g.Layer, g.NodeID, js(g.ExitIDs), g.ExitMode, g.PoolIP, b2i(g.PoolAuto), js(g.Ports), g.Created, g.Updated)
		if err != nil {
			return err
		}
		g.ID, _ = res.LastInsertId()
		return nil
	}
	_, err := d.W.Exec(`UPDATE groups SET name=?,enabled=?,position=?,domains=?,geosite=?,layer=?,node_id=?,exit_node_ids=?,exit_mode=?,pool_ip=?,pool_auto=?,ports=?,updated=? WHERE id=?`,
		g.Name, b2i(g.Enabled), g.Position, js(g.Domains), js(g.Geosite), g.Layer, g.NodeID, js(g.ExitIDs), g.ExitMode, g.PoolIP, b2i(g.PoolAuto), js(g.Ports), g.Updated, g.ID)
	return err
}

func (d *DB) DeleteGroup(id int64) error {
	_, err := d.W.Exec(`DELETE FROM groups WHERE id=?`, id)
	return err
}

// ---- clients ----

const clientCols = `id,name,enabled,ips,all_groups,group_ids,limit_gb,speed_mbps,reset,expires,used_bytes,period_start,ddns_token,ddns_ip,created,daily_req,used_req,req_day,up_bytes,down_bytes`

func scanClient(sc interface{ Scan(...any) error }) (*Client, error) {
	var c Client
	var en, all int
	var ips, grp string
	if err := sc.Scan(&c.ID, &c.Name, &en, &ips, &all, &grp, &c.LimitGB, &c.SpeedMbps, &c.Reset, &c.Expires, &c.UsedBytes, &c.PeriodStart, &c.DDNS, &c.DDNSIP, &c.Created, &c.DailyReq, &c.UsedReq, &c.ReqDay, &c.UpBytes, &c.DownBytes); err != nil {
		return nil, err
	}
	c.Enabled, c.AllGroups = en == 1, all == 1
	unjs(ips, &c.IPs)
	unjs(grp, &c.Groups)
	if c.IPs == nil {
		c.IPs = []string{}
	}
	if c.Groups == nil {
		c.Groups = []int64{}
	}
	return &c, nil
}

func (d *DB) Clients() ([]*Client, error) {
	rows, err := d.R.Query(`SELECT ` + clientCols + ` FROM clients ORDER BY id`)
	if err != nil {
		return nil, err
	}
	defer rows.Close()
	var out []*Client
	for rows.Next() {
		c, err := scanClient(rows)
		if err != nil {
			return nil, err
		}
		out = append(out, c)
	}
	return out, rows.Err()
}

func (d *DB) Client(id int64) (*Client, error) {
	c, err := scanClient(d.R.QueryRow(`SELECT `+clientCols+` FROM clients WHERE id=?`, id))
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	return c, err
}

func (d *DB) SaveClient(c *Client) error {
	if c.ID == 0 {
		c.Created = now()
		if c.PeriodStart == 0 {
			c.PeriodStart = c.Created
		}
		res, err := d.W.Exec(`INSERT INTO clients(name,enabled,ips,all_groups,group_ids,limit_gb,speed_mbps,reset,expires,used_bytes,period_start,ddns_token,ddns_ip,created,daily_req) VALUES(?,?,?,?,?,?,?,?,?,?,?,?,?,?,?)`,
			c.Name, b2i(c.Enabled), js(c.IPs), b2i(c.AllGroups), js(c.Groups), c.LimitGB, c.SpeedMbps, c.Reset, c.Expires, c.UsedBytes, c.PeriodStart, c.DDNS, c.DDNSIP, c.Created, c.DailyReq)
		if err != nil {
			return err
		}
		c.ID, _ = res.LastInsertId()
		return nil
	}
	_, err := d.W.Exec(`UPDATE clients SET name=?,enabled=?,ips=?,all_groups=?,group_ids=?,limit_gb=?,speed_mbps=?,reset=?,expires=?,ddns_token=?,ddns_ip=?,daily_req=? WHERE id=?`,
		c.Name, b2i(c.Enabled), js(c.IPs), b2i(c.AllGroups), js(c.Groups), c.LimitGB, c.SpeedMbps, c.Reset, c.Expires, c.DDNS, c.DDNSIP, c.DailyReq, c.ID)
	return err
}

// ClientByDDNS finds a client by its DDNS/portal token.
func (d *DB) ClientByDDNS(token string) (*Client, error) {
	c, err := scanClient(d.R.QueryRow(`SELECT `+clientCols+` FROM clients WHERE ddns_token=?`, token))
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	return c, err
}

// ClientIPHolder returns the first client other than notID that claims ip: a
// static entry in ips wins over a dynamic ddns_ip claim. The ips column holds a
// JSON array, so the quoted exact-match LIKE only hits whole entries; an IPv4
// address has no like wildcards, the escape is just insurance.
func (d *DB) ClientIPHolder(ip string, notID int64) (*Client, error) {
	c, err := scanClient(d.R.QueryRow(`SELECT `+clientCols+` FROM clients WHERE id<>? AND (ips LIKE ? ESCAPE '\' OR ddns_ip=?) ORDER BY CASE WHEN ips LIKE ? ESCAPE '\' THEN 0 ELSE 1 END, id LIMIT 1`,
		notID, `%"`+ip+`"%`, ip, `%"`+ip+`"%`))
	if errors.Is(err, sql.ErrNoRows) {
		return nil, ErrNotFound
	}
	return c, err
}

// ClearDDNSIP drops a client's dynamic address, keeping its static data intact.
func (d *DB) ClearDDNSIP(id int64) error {
	_, err := d.W.Exec(`UPDATE clients SET ddns_ip='' WHERE id=?`, id)
	return err
}

// ClientBytes is the traffic of one client: bytes it sent (Up) and received (Down).
type ClientBytes struct{ Up, Down int64 }

// AddClientUsage adds traffic to clients' usage counters.
func (d *DB) AddClientUsage(add map[int64]ClientBytes) error {
	if len(add) == 0 {
		return nil
	}
	tx, err := d.W.Begin()
	if err != nil {
		return err
	}
	for id, b := range add {
		if _, err := tx.Exec(`UPDATE clients SET used_bytes=used_bytes+?, up_bytes=up_bytes+?, down_bytes=down_bytes+? WHERE id=?`, b.Up+b.Down, b.Up, b.Down, id); err != nil {
			tx.Rollback()
			return err
		}
	}
	return tx.Commit()
}

// AddClientRequests adds DNS queries to each client's count for the given day, starting the
// day's count again when the day changes.
func (d *DB) AddClientRequests(day string, add map[int64]int64) error {
	if len(add) == 0 {
		return nil
	}
	tx, err := d.W.Begin()
	if err != nil {
		return err
	}
	for id, n := range add {
		if _, err := tx.Exec(`UPDATE clients SET used_req=CASE WHEN req_day=? THEN used_req+? ELSE ? END, req_day=? WHERE id=?`, day, n, n, day, id); err != nil {
			tx.Rollback()
			return err
		}
	}
	return tx.Commit()
}

// ResetClientUsage zeroes a client's traffic and daily request counters and starts a new period.
func (d *DB) ResetClientUsage(id int64) error {
	_, err := d.W.Exec(`UPDATE clients SET used_bytes=0, up_bytes=0, down_bytes=0, used_req=0, req_day=date('now','localtime'), period_start=? WHERE id=?`, now(), id)
	return err
}

func (d *DB) DeleteClient(id int64) error {
	_, err := d.W.Exec(`DELETE FROM clients WHERE id=?`, id)
	return err
}

func uniq(err error, msg string) error {
	if err != nil && strings.Contains(err.Error(), "UNIQUE") {
		return errors.New(msg)
	}
	return err
}
