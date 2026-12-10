package outbound

import (
	"context"
	"net"
	"strconv"
	"time"

	"golang.org/x/net/proxy"
)

// Dialer returns a dialer that sends connections through this node's managed outbound (the
// local SOCKS port of its usque or xray process), or nil when no outbound runs.
//
// The node is often the side that is blocked from reaching the panel (a foreign server whose
// route back to Iran is cut), while the outbound's exits are reachable. The node update and
// the outbound install both reach the panel's URL, so they go through this dialer first and
// fall back to a direct connection.
func (m *Manager) Dialer() func(ctx context.Context, network, addr string) (net.Conn, error) {
	m.mu.Lock()
	mode, port, running := m.spec.Mode, m.spec.Port, m.running
	m.mu.Unlock()
	if mode == "" || !running || port == 0 {
		return nil
	}
	d, err := proxy.SOCKS5("tcp", net.JoinHostPort("127.0.0.1", strconv.Itoa(port)), nil, &net.Dialer{Timeout: 8 * time.Second})
	if err != nil {
		return nil
	}
	return func(_ context.Context, network, addr string) (net.Conn, error) {
		if c, err := d.Dial(network, addr); err == nil {
			return c, nil
		}
		return (&net.Dialer{Timeout: 8 * time.Second, KeepAlive: 30 * time.Second}).Dial(network, addr)
	}
}
