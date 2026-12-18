package engine

import (
	"context"
	"encoding/binary"
	"io"
	"log/slog"
	"net"
	"strconv"
	"sync"
	"testing"
	"time"
)

// fakeSocks is a minimal SOCKS5 server on loopback: no auth, connect only. It relays every
// connect request to the real target and records the targets it was asked for.
type fakeSocks struct {
	ln      net.Listener
	mu      sync.Mutex
	targets []string
}

func newFakeSocks(t *testing.T) *fakeSocks {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { ln.Close() })
	f := &fakeSocks{ln: ln}
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			go f.serve(c)
		}
	}()
	return f
}

func (f *fakeSocks) addr() string { return f.ln.Addr().String() }

func (f *fakeSocks) asked() []string {
	f.mu.Lock()
	defer f.mu.Unlock()
	return append([]string{}, f.targets...)
}

func (f *fakeSocks) serve(c net.Conn) {
	defer c.Close()
	c.SetDeadline(time.Now().Add(10 * time.Second))
	// greeting: VER, NMETHODS, METHODS
	g := make([]byte, 2)
	if _, err := io.ReadFull(c, g); err != nil || g[0] != 5 {
		return
	}
	if g[1] > 0 {
		m := make([]byte, g[1])
		if _, err := io.ReadFull(c, m); err != nil {
			return
		}
	}
	if _, err := c.Write([]byte{5, 0}); err != nil {
		return
	}
	// request: VER CMD RSV ATYP ADDR PORT
	h := make([]byte, 4)
	if _, err := io.ReadFull(c, h); err != nil || h[1] != 1 {
		return
	}
	var host string
	switch h[3] {
	case 1:
		b := make([]byte, 4)
		if _, err := io.ReadFull(c, b); err != nil {
			return
		}
		host = net.IP(b).String()
	case 3:
		n := make([]byte, 1)
		if _, err := io.ReadFull(c, n); err != nil {
			return
		}
		b := make([]byte, n[0])
		if _, err := io.ReadFull(c, b); err != nil {
			return
		}
		host = string(b)
	case 4:
		b := make([]byte, 16)
		if _, err := io.ReadFull(c, b); err != nil {
			return
		}
		host = net.IP(b).String()
	default:
		return
	}
	port := make([]byte, 2)
	if _, err := io.ReadFull(c, port); err != nil {
		return
	}
	target := net.JoinHostPort(host, strconv.FormatUint(uint64(binary.BigEndian.Uint16(port)), 10))
	f.mu.Lock()
	f.targets = append(f.targets, target)
	f.mu.Unlock()
	up, err := net.Dial("tcp", target)
	if err != nil {
		// reply: general SOCKS server failure
		c.Write([]byte{5, 1, 0, 1, 0, 0, 0, 0, 0, 0})
		return
	}
	defer up.Close()
	c.Write([]byte{5, 0, 0, 1, 0, 0, 0, 0, 0, 0})
	go io.Copy(up, c)
	io.Copy(c, up)
}

// warnLogger records warnings the egress config checks emit.
type warnLogger struct {
	mu   sync.Mutex
	msgs []string
}

func (w *warnLogger) Enabled(context.Context, slog.Level) bool { return true }
func (w *warnLogger) Handle(_ context.Context, r slog.Record) error {
	w.mu.Lock()
	w.msgs = append(w.msgs, r.Message)
	w.mu.Unlock()
	return nil
}
func (w *warnLogger) WithAttrs([]slog.Attr) slog.Handler { return w }
func (w *warnLogger) WithGroup(string) slog.Handler      { return w }

// probe exchanges one round trip over a dialer: it pings up and reads the pong.
func probe(dial func(network, addr string) (net.Conn, error), up string) error {
	c, err := dial("tcp", up)
	if err != nil {
		return err
	}
	defer c.Close()
	c.SetDeadline(time.Now().Add(5 * time.Second))
	if _, err := c.Write([]byte("ping")); err != nil {
		return err
	}
	b := make([]byte, 4)
	_, err = io.ReadFull(c, b)
	return err
}

// replyUp is a loopback service that answers "pong" to a 4-byte "ping" without waiting for
// the connection to close (an echo would never answer through a SOCKS relay: the relay has
// no way to half-close).
type replyUp struct{ addr string }

func newReplyUp(t *testing.T) replyUp {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { ln.Close() })
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			go func(c net.Conn) {
				defer c.Close()
				b := make([]byte, 4)
				if _, err := io.ReadFull(c, b); err != nil {
					return
				}
				c.Write([]byte("pong"))
			}(c)
		}
	}()
	return replyUp{addr: ln.Addr().String()}
}

func TestEgressDirect(t *testing.T) {
	up := newReplyUp(t)
	if err := probe(egressDial("", false, nil), up.addr); err != nil {
		t.Fatalf("no egress configured: %v", err)
	}
}

func TestEgressBadURLFallsBackToDirect(t *testing.T) {
	var w warnLogger
	up := newReplyUp(t)
	d := egressDial("::::not-a-url", false, slog.New(&w))
	if err := probe(d, up.addr); err != nil {
		t.Fatal("a bad egress URL must still dial directly")
	}
	if len(w.msgs) == 0 {
		t.Fatal("a bad egress URL was accepted silently")
	}
}

func TestEgressSocksRelay(t *testing.T) {
	up := newReplyUp(t)
	f := newFakeSocks(t)
	d := egressDial("socks5://"+f.addr(), false, nil)
	if err := probe(d, up.addr); err != nil {
		t.Fatalf("through the proxy: %v (proxy asked for %v)", err, f.asked())
	}
	if asked := f.asked(); len(asked) != 1 || asked[0] != up.addr {
		t.Fatalf("proxy asked for %v, want %s", asked, up.addr)
	}
}

func TestEgressFallbackDirectFirst(t *testing.T) {
	up := newReplyUp(t)
	second := newReplyUp(t)
	f := newFakeSocks(t)
	d := egressDial("socks5h://"+f.addr(), true, nil)

	// a target that answers is dialled directly: the proxy is never touched
	if err := probe(d, up.addr); err != nil {
		t.Fatalf("direct: %v", err)
	}
	if asked := f.asked(); len(asked) != 0 {
		t.Fatalf("proxy was used for a reachable target: %v", asked)
	}
	// a refused target goes through the proxy, which can reach the same service
	if err := probe(d, "127.0.0.1:1"); err == nil {
		t.Fatal("dialling a dead address must fail (and fall back)")
	}
	if err := probe(d, second.addr); err != nil {
		t.Fatalf("second reachable target: %v", err)
	}
}
