// Package config holds the settings sections stored in the database and their defaults.
package config

import (
	"net/netip"
	"regexp"
	"strings"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

// General is Settings > General.
type General struct {
	ListenIP        string  `json:"listen_ip"`
	Port            int     `json:"port"`
	Path            string  `json:"path"`   // starts and ends with /
	Domain          string  `json:"domain"` // a host name or an IP address
	Whitelist       bool    `json:"whitelist"`
	PublicLimitGB   float64 `json:"public_limit_gb"`
	PublicSpeedMbps float64 `json:"public_speed_mbps"`
	Retention       bool    `json:"retention"` // delete logs older than 1 month
	// The panel may sit behind a TLS terminator (Caddy, nginx): these make links use the
	// address clients really reach instead of the local listener.
	PublicScheme string `json:"public_scheme"` // https or http; empty follows the panel's TLS
	PublicPort   int    `json:"public_port"`   // empty: the panel port
	PortalBase   string `json:"portal_base"`   // like https://my.example.com, for client links
	// When the panel is the entry server behind an SNI router, it writes the proxied
	// domains to this nginx map fragment and reloads nginx after every change.
	NginxMap       bool   `json:"nginx_map"`
	NginxMapPath   string `json:"nginx_map_path"`
	NginxMapTarget string `json:"nginx_map_target"`
	// NodeProxy is a socks5 URL the panel may use to reach node APIs when the direct
	// connection fails (an xray client on the entry server).
	NodeProxy string `json:"node_proxy"`
}

// SSL is Settings > SSL.
type SSL struct {
	Method    string `json:"method"` // none, http, cf, custom
	Email     string `json:"email"`
	HTTPPort  int    `json:"http_port"`
	CFToken   string `json:"cf_token"`
	CertPath  string `json:"cert_path"`
	KeyPath   string `json:"key_path"`
	AutoRenew bool   `json:"auto_renew"`
}

// Listener is one DNS listener.
type Listener struct {
	Proto   string `json:"proto"` // udp, tcp, dot, doh, doq
	IP      string `json:"ip"`
	Port    int    `json:"port"`
	Path    string `json:"path,omitempty"`
	Enabled bool   `json:"enabled"`
}

// DNS is Settings > DNS Server.
type DNS struct {
	Listeners []Listener `json:"listeners"`
	Upstreams []string   `json:"upstreams"`
	Cache     bool       `json:"cache"`
	Stopped   bool       `json:"stopped"` // stopped from the panel, stays stopped across restarts
	TTL       int        `json:"ttl"`     // TTL of proxied answers, seconds
	// LearnOff turns off the passive learner, which finds names a group client needs next to a
	// group domain. It is on by default, so existing installs get it without a change.
	LearnOff bool `json:"learn_off"`
	// AutoOff stops the probe from filing a name into its learned group on its own: a name a
	// sanction refuses (451, or 403 with a sanction notice) is then only listed, and the admin
	// accepts it by hand. False by default, so an install without the key keeps the automatic
	// filing.
	AutoOff bool `json:"auto_off"`
	// SanctionHosts is the list of services that refuse this country for legal reasons, one
	// domain per line. Empty keeps the list built into the panel.
	SanctionHosts []string `json:"sanction_hosts,omitempty"`
	// LearnL4Group is the Layer 4 group a repeated name with no group is learned into: the
	// probe uses its ports, and the learned group copies them. 0 keeps the Layer 7 fallback,
	// which cannot carry a game that does not use HTTPS.
	LearnL4Group int64 `json:"learn_l4_group,omitempty"`
}

// Health is the panel's own check of the relay: it reaches a group's domains through the
// outbound now and then, and warns on Telegram when one stops answering.
type Health struct {
	IntervalM int  `json:"interval_m"` // minutes between checks, 0 turns them off
	Alerts    bool `json:"alerts"`
	QuotaPct  int  `json:"quota_pct"` // warn when a client uses this share of its quota
}

// Geo is Settings > Geo files.
type Geo struct {
	IntervalH int   `json:"interval_h"` // 0 = never
	LastCheck int64 `json:"last_check"`
}

// Notify switches for Telegram.
type Notify struct {
	Login       bool `json:"login"`
	FailedLogin bool `json:"failed_login"`
	NodeDown    bool `json:"node_down"`
	CertExpiry  bool `json:"cert_expiry"`
	// ServiceDown alerts when the panel's own DoT/DoH answers stop or the certificate
	// does not cover the panel host, so the admin hears it before users report it.
	ServiceDown bool `json:"service_down,omitempty"`
	// Learn alerts when the auto-learner adds or removes a domain.
	Learn bool `json:"learn,omitempty"`
}

// Telegram is Settings > Telegram.
type Telegram struct {
	Enabled         bool   `json:"enabled"`
	Token           string `json:"token"`
	ChatID          string `json:"chat_id"`
	Via             int64  `json:"via"` // 0 direct, else a node id whose L7 proxy is used
	Notify          Notify `json:"notify"`
	Backup          bool   `json:"backup"`
	BackupIntervalH int    `json:"backup_interval_h"`
	BackupPassword  string `json:"backup_password"`
	LastBackup      int64  `json:"last_backup"`
}

// API is Settings > API.
type API struct {
	Enabled bool `json:"enabled"`
}

// Update is Settings > Update.
type Update struct {
	NodesToo   bool     `json:"nodes_too"`
	CheckDaily bool     `json:"check_daily"`
	LastCheck  int64    `json:"last_check"`
	Latest     string   `json:"latest"`
	LatestDate string   `json:"latest_date"`
	Notes      []string `json:"notes"`
}

func DefaultGeneral() General {
	return General{Port: 2053, Path: "/", PublicLimitGB: 0, PublicSpeedMbps: 1, Retention: true,
		NginxMapPath: "/etc/nginx/stream.d/dns-ui-map.inc", NginxMapTarget: "127.0.0.1:9443"}
}

func DefaultSSL() SSL {
	return SSL{Method: "none", HTTPPort: 80, CertPath: "/etc/dns-ui/ssl/fullchain.pem", KeyPath: "/etc/dns-ui/ssl/privkey.pem", AutoRenew: true}
}

func DefaultDNS() DNS {
	return DNS{
		Listeners: []Listener{
			{Proto: "udp", IP: "0.0.0.0", Port: 53, Enabled: true},
			{Proto: "tcp", IP: "0.0.0.0", Port: 53, Enabled: true},
			{Proto: "dot", IP: "0.0.0.0", Port: 853, Enabled: false},
			{Proto: "doh", IP: "0.0.0.0", Port: 0, Path: "/dns-query", Enabled: false},
			{Proto: "doq", IP: "0.0.0.0", Port: 853, Enabled: false},
		},
		Upstreams: []string{"https://1.1.1.1/dns-query", "tls://8.8.8.8", "9.9.9.9"},
		Cache:     true,
		TTL:       60,
	}
}

func DefaultGeo() Geo { return Geo{IntervalH: 24} }

func DefaultTelegram() Telegram {
	return Telegram{Notify: Notify{Login: true, FailedLogin: true, NodeDown: true, CertExpiry: true, ServiceDown: true}, Backup: true, BackupIntervalH: 24}
}

func DefaultAPI() API { return API{Enabled: true} }

func DefaultHealth() Health { return Health{IntervalM: 10, Alerts: true, QuotaPct: 80} }

func DefaultUpdate() Update { return Update{NodesToo: true, CheckDaily: true} }

// Keys of the sections in the settings table.
const (
	KeyGeneral  = "general"
	KeySSL      = "ssl"
	KeyDNS      = "dns"
	KeyGeo      = "geo"
	KeyTelegram = "telegram"
	KeyAPI      = "api"
	KeyUpdate   = "update"
	KeyHealth   = "health"
)

// Load reads a section with its defaults filled in.
func LoadGeneral(db *store.DB) General {
	v := DefaultGeneral()
	db.GetJSON(KeyGeneral, &v)
	if v.Path == "" {
		v.Path = "/"
	}
	return v
}

func LoadSSL(db *store.DB) SSL {
	v := DefaultSSL()
	db.GetJSON(KeySSL, &v)
	return v
}

func LoadDNS(db *store.DB) DNS {
	v := DefaultDNS()
	db.GetJSON(KeyDNS, &v)
	return v
}

func LoadGeo(db *store.DB) Geo {
	v := DefaultGeo()
	db.GetJSON(KeyGeo, &v)
	return v
}

func LoadTelegram(db *store.DB) Telegram {
	v := DefaultTelegram()
	db.GetJSON(KeyTelegram, &v)
	return v
}

func LoadAPI(db *store.DB) API {
	v := DefaultAPI()
	db.GetJSON(KeyAPI, &v)
	return v
}

func LoadUpdate(db *store.DB) Update {
	v := DefaultUpdate()
	db.GetJSON(KeyUpdate, &v)
	return v
}

func LoadHealth(db *store.DB) Health {
	v := DefaultHealth()
	db.GetJSON(KeyHealth, &v)
	return v
}

var pathRe = regexp.MustCompile(`^/[A-Za-z0-9._~/-]*$`)

// ValidPath reports whether a web path (the panel path, the DoH path) is safe to serve: it
// starts with / and has only letters, digits and . _ ~ - /.
func ValidPath(p string) bool { return pathRe.MatchString(p) }

var hostRe = regexp.MustCompile(`^([a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$`)

// ValidHost reports whether h can be the panel's address: a host name with at least one dot,
// like panel.example.com, or an IP address.
func ValidHost(h string) bool {
	if _, err := netip.ParseAddr(h); err == nil {
		return !strings.Contains(h, "%") // no IPv6 zone
	}
	return len(h) <= 253 && hostRe.MatchString(h)
}

// IsIP reports whether the panel address h is an IP address rather than a host name.
func IsIP(h string) bool {
	_, err := netip.ParseAddr(h)
	return err == nil
}
