package panel

import (
	"context"
	"crypto/tls"
	"encoding/base64"
	"fmt"
	"io"
	"net"
	"net/http"
	"net/url"
	"strconv"
	"strings"
	"time"

	"github.com/miekg/dns"

	"github.com/Sir-MmD/dns-ui/internal/config"
)

// healthService checks the answers clients actually use: the DNS server process, changed
// state of each enabled DoT/DoH listener, and the panel certificate. It uses the existing
// one-alert-per-change map, so a repeated failure does not flood Telegram.
func (p *Panel) healthService(ctx context.Context) {
	gen := config.LoadGeneral(p.DB)
	dnsCfg := config.LoadDNS(p.DB)
	problems := map[string]string{}
	if running, _, statuses := p.DNS.Running(); !running {
		firstErr := ""
		for _, st := range statuses {
			if st.Error != "" {
				firstErr = st.Error
				break
			}
		}
		if firstErr == "" {
			firstErr = "DNS server is stopped"
		}
		problems["dns"] = firstErr
	} else {
		for _, st := range statuses {
			if !st.Up {
				problems["listener:"+st.Proto] = st.Proto + " listener is down: " + st.Error
			}
		}
	}
	hosts := probeHosts(gen.Domain, p.Cert())
	if len(hosts) == 0 && gen.Domain != "" {
		hosts = []string{gen.Domain}
	}
	for i := range dnsCfg.Listeners {
		l := &dnsCfg.Listeners[i]
		if !l.Enabled || (l.Proto != "dot" && l.Proto != "doh") {
			continue
		}
		for _, host := range hosts {
			if err := probeListener(ctx, l, host, gen); err != nil {
				key := "service:" + l.Proto + ":" + host
				problems[key] = fmt.Sprintf("%s on %s failed: %v", strings.ToUpper(l.Proto), host, err)
			}
		}
	}
	if x := leaf(p.Cert()); x != nil && gen.Domain != "" && x.VerifyHostname(gen.Domain) != nil {
		problems["cert-host"] = fmt.Sprintf("panel certificate does not cover %s; Android Private DNS will fail", gen.Domain)
	}
	if info := p.certInfo(); info.Domain != "" {
		if !info.Valid {
			problems["cert-expired"] = fmt.Sprintf("panel certificate for %s expired on %s", info.Domain, time.Unix(info.Expires, 0).Format("2006-01-02"))
		} else if info.Short && info.Days <= 2 {
			problems["cert-expiry"] = fmt.Sprintf("panel certificate for %s expires in %d days", info.Domain, info.Days)
		}
	}
	for key, text := range problems {
		healthMu.Lock()
		was := healthDown[key]
		healthDown[key] = true
		healthMu.Unlock()
		if !was {
			p.Log.Warn("service check failed", "comp", "health", "key", key, "note", text)
			p.healthNote(ctx, key, "DNS-UI: "+text)
		}
	}
	healthMu.Lock()
	for key := range healthDown {
		if strings.HasPrefix(key, "service:") || key == "dns" || strings.HasPrefix(key, "listener:") || strings.HasPrefix(key, "cert-") {
			if _, ok := problems[key]; !ok {
				delete(healthDown, key)
			}
		}
	}
	healthMu.Unlock()
	if len(problems) == 0 {
		p.Log.Info("service check", "comp", "health", "status", "ok")
	}
}

// probeHosts returns the name(s) to probe. The guide host is the certificate name clients use,
// and the panel domain is checked when it differs, so a certificate mismatch still alerts.
func probeHosts(panelDomain string, cert *tls.Certificate) []string {
	out := []string{}
	seen := map[string]bool{}
	for _, h := range []string{guideHost(panelDomain, cert), panelDomain} {
		h = strings.TrimSpace(h)
		if h == "" || seen[h] {
			continue
		}
		seen[h] = true
		out = append(out, h)
	}
	return out
}

func publicPort(gen config.General, l *config.Listener) int {
	if l.Proto == "dot" {
		if l.Port != 0 {
			return l.Port
		}
		return 853
	}
	if gen.PublicPort > 0 {
		return gen.PublicPort
	}
	return l.Port
}

// probeListener checks that a DoT or DoH listener answers a real query. host can be a name or an
// IP address (a panel on an IP with its short-lived certificate): Go checks an IP against the
// certificate's IP addresses, the same way it checks a name.
func probeListener(ctx context.Context, l *config.Listener, host string, gen config.General) error {
	pctx, cancel := context.WithTimeout(ctx, 15*time.Second)
	defer cancel()
	switch l.Proto {
	case "dot":
		port := publicPort(gen, l)
		if port == 0 {
			port = 853
		}
		d := net.Dialer{Timeout: 5 * time.Second}
		conn, err := tls.DialWithDialer(&d, "tcp", net.JoinHostPort(host, strconv.Itoa(port)), &tls.Config{ServerName: host, MinVersion: tls.VersionTLS12})
		if err != nil {
			return err
		}
		defer conn.Close()
		conn.SetDeadline(time.Now().Add(5 * time.Second))
		c := &dns.Conn{Conn: conn}
		defer c.Close()
		m := new(dns.Msg)
		m.SetQuestion(dns.Fqdn("example.com"), dns.TypeA)
		m.Id = dns.Id()
		if err := c.WriteMsg(m); err != nil {
			return err
		}
		resp, err := c.ReadMsg()
		if err != nil {
			return err
		}
		if resp == nil {
			return fmt.Errorf("no answer")
		}
		return nil
	case "doh":
		port := publicPort(gen, l)
		if port == 0 {
			port = gen.Port
		}
		if port == 0 {
			port = 443
		}
		q := new(dns.Msg)
		q.SetQuestion(dns.Fqdn("example.com"), dns.TypeA)
		q.Id = dns.Id()
		raw, err := q.Pack()
		if err != nil {
			return err
		}
		u := "https://" + net.JoinHostPort(host, strconv.Itoa(port)) + dohPath(l) + "?dns=" + url.QueryEscape(base64.RawURLEncoding.EncodeToString(raw))
		req, err := http.NewRequestWithContext(pctx, http.MethodGet, u, nil)
		if err != nil {
			return err
		}
		req.Header.Set("Accept", "application/dns-message")
		cli := &http.Client{Timeout: 10 * time.Second, Transport: &http.Transport{TLSClientConfig: &tls.Config{ServerName: host, MinVersion: tls.VersionTLS12}}}
		resp, err := cli.Do(req)
		if err != nil {
			return err
		}
		defer resp.Body.Close()
		body, err := io.ReadAll(io.LimitReader(resp.Body, 65535))
		if err != nil {
			return err
		}
		if resp.StatusCode != http.StatusOK {
			return fmt.Errorf("HTTP %s", resp.Status)
		}
		ans := new(dns.Msg)
		if err := ans.Unpack(body); err != nil {
			return err
		}
		return nil
	}
	return nil
}
