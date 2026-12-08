package engine

import (
	"log/slog"
	"net"
	"net/url"
	"time"

	"golang.org/x/net/proxy"
)

// directDial is the normal outbound connection.
func directDial(network, addr string) (net.Conn, error) {
	d := &net.Dialer{Timeout: 10 * time.Second, KeepAlive: 30 * time.Second}
	return d.Dial(network, addr)
}

// egressDial returns a dial function that sends this node's outgoing Layer 7 connections
// through a SOCKS5 proxy: the WARP proxy of an exit, or the local xray SOCKS of a node that
// reaches its peers over a VLESS tunnel. With fallback, a direct connection is tried first
// (an entry that can reach its exits directly prefers the shorter path, and uses the tunnel
// when the direct connection fails).
func egressDial(raw string, fallback bool, log *slog.Logger) func(network, addr string) (net.Conn, error) {
	if raw == "" {
		return directDial
	}
	u, err := url.Parse(raw)
	if err != nil || u.Host == "" || (u.Scheme != "socks5" && u.Scheme != "socks5h") {
		if log != nil {
			log.Warn("egress: not a socks5 URL, connecting directly", "value", raw)
		}
		return directDial
	}
	var auth *proxy.Auth
	if u.User != nil {
		pass, _ := u.User.Password()
		auth = &proxy.Auth{User: u.User.Username(), Password: pass}
	}
	d, err := proxy.SOCKS5("tcp", u.Host, auth, &net.Dialer{Timeout: 10 * time.Second, KeepAlive: 30 * time.Second})
	if err != nil {
		if log != nil {
			log.Warn("egress: bad socks5 proxy, connecting directly", "value", raw, "err", err)
		}
		return directDial
	}
	if !fallback {
		return d.Dial
	}
	quick := &net.Dialer{Timeout: 4 * time.Second, KeepAlive: 30 * time.Second}
	return func(network, addr string) (net.Conn, error) {
		c, err := quick.Dial(network, addr)
		if err == nil {
			return c, nil
		}
		return d.Dial(network, addr)
	}
}
