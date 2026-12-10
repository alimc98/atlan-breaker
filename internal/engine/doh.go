package engine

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
	"time"
)

// dohServer is a DNS over HTTPS endpoint. Its answer is reached through this node's own
// outbound, which is the only path that sees the real address of a name the national filter
// cuts: the plain upstreams answer such a name with a 10.10.34.x address.
type dohServer struct {
	host, sni, path string
}

var dohServers = []dohServer{
	{"1.1.1.1", "cloudflare-dns.com", "/dns-query"},
	{"8.8.8.8", "dns.google", "/resolve"},
}

type dohHit struct {
	ip  netip.Addr
	exp time.Time
}

// resolveName returns a public address of name, from the configured upstreams first and through
// the outbound when they give only a filter address or nothing at all.
func (e *Engine) resolveName(ctx context.Context, cfg *compiled, name string) (netip.Addr, error) {
	if a, ok := e.dohCached(name); ok {
		return a, nil
	}
	ips, lookupErr := e.res.Load().LookupIP(ctx, name, false)
	for _, ip := range ips {
		if e.allowedDest(ip) {
			return ip, nil
		}
	}
	ip, err := e.dohLookup(ctx, cfg, name)
	if err != nil {
		if lookupErr != nil {
			return netip.Addr{}, lookupErr
		}
		if len(ips) == 0 {
			return netip.Addr{}, fmt.Errorf("%s: no address", name)
		}
		// every answer was a filter address and the outbound could not do better: say so
		return netip.Addr{}, fmt.Errorf("%s: only a filter address (%s)", name, err)
	}
	e.dohStore(name, ip)
	return ip, nil
}

func (e *Engine) dohCached(name string) (netip.Addr, bool) {
	e.mu.Lock()
	defer e.mu.Unlock()
	h, ok := e.doh[name]
	if !ok || time.Now().After(h.exp) {
		return netip.Addr{}, false
	}
	return h.ip, true
}

func (e *Engine) dohStore(name string, ip netip.Addr) {
	e.mu.Lock()
	defer e.mu.Unlock()
	if e.doh == nil || len(e.doh) > 5000 {
		e.doh = map[string]dohHit{}
	}
	e.doh[name] = dohHit{ip: ip, exp: time.Now().Add(5 * time.Minute)}
}

// dohLookup asks a public DNS over HTTPS server through the node's outbound and returns the
// first public A record.
func (e *Engine) dohLookup(ctx context.Context, cfg *compiled, name string) (netip.Addr, error) {
	dial := cfg.dial
	if dial == nil {
		dial = directDial
	}
	dialCtx := func(ctx context.Context, network, addr string) (net.Conn, error) { return dial(network, addr) }
	ctx, cancel := context.WithTimeout(ctx, 8*time.Second)
	defer cancel()
	var firstErr error
	for _, s := range dohServers {
		tr := &http.Transport{
			DialContext:       dialCtx,
			TLSClientConfig:   &tls.Config{ServerName: s.sni},
			DisableKeepAlives: true,
		}
		hc := &http.Client{Transport: tr, Timeout: 6 * time.Second}
		u := "https://" + s.host + s.path + "?name=" + url.QueryEscape(name) + "&type=A"
		req, err := http.NewRequestWithContext(ctx, http.MethodGet, u, nil)
		if err != nil {
			tr.CloseIdleConnections()
			return netip.Addr{}, err
		}
		req.Header.Set("Accept", "application/dns-json")
		resp, err := hc.Do(req)
		if err != nil {
			tr.CloseIdleConnections()
			if firstErr == nil {
				firstErr = err
			}
			continue
		}
		body, err := io.ReadAll(io.LimitReader(resp.Body, 64<<10))
		resp.Body.Close()
		tr.CloseIdleConnections()
		if err != nil {
			if firstErr == nil {
				firstErr = err
			}
			continue
		}
		var out struct {
			Status int `json:"Status"`
			Answer []struct {
				Type int    `json:"type"`
				Data string `json:"data"`
			} `json:"Answer"`
		}
		if err := json.Unmarshal(body, &out); err != nil {
			if firstErr == nil {
				firstErr = err
			}
			continue
		}
		for _, a := range out.Answer {
			if a.Type != 1 {
				continue
			}
			ip, err := netip.ParseAddr(a.Data)
			if err == nil && ip.Is4() && e.allowedDest(ip) {
				return ip, nil
			}
		}
		if firstErr == nil {
			firstErr = fmt.Errorf("%s: no public answer", s.host)
		}
	}
	if firstErr == nil {
		firstErr = fmt.Errorf("%s: no DNS over HTTPS server answered", name)
	}
	return netip.Addr{}, firstErr
}
