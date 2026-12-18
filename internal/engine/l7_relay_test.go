package engine

import (
	"errors"
	"io"
	"log/slog"
	"net"
	"net/netip"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/logs"
	"github.com/Sir-MmD/dns-ui/internal/match"
)

// echoUp is a loopback echo server standing in for the relay's upstream.
type echoUp struct {
	ln   net.Listener
	seen chan []byte
	addr string
}

func newEchoUp(t *testing.T) *echoUp {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { ln.Close() })
	up := &echoUp{ln: ln, seen: make(chan []byte, 8), addr: ln.Addr().String()}
	go func() {
		for {
			c, err := ln.Accept()
			if err != nil {
				return
			}
			go func(c net.Conn) {
				defer c.Close()
				b, _ := io.ReadAll(c)
				up.seen <- b
				c.Write(b)
			}(c)
		}
	}()
	return up
}

// recorder collects the addresses the dialer was asked for.
type recorder struct {
	mu     sync.Mutex
	dialed []string
}

func (r *recorder) dial(fail string, up *echoUp) func(network, addr string) (net.Conn, error) {
	return func(network, addr string) (net.Conn, error) {
		r.mu.Lock()
		r.dialed = append(r.dialed, addr)
		r.mu.Unlock()
		if addr == fail {
			return nil, errors.New("dial tcp 127.0.0.1:1: connection refused")
		}
		return net.Dial("tcp", up.addr)
	}
}

func (r *recorder) list() []string {
	r.mu.Lock()
	defer r.mu.Unlock()
	return append([]string{}, r.dialed...)
}

// tlsHello builds a minimal TLS ClientHello record carrying one SNI name.
func tlsHello(name string) []byte {
	list := append([]byte{0, byte(len(name) >> 8), byte(len(name))}, name...)
	data := append([]byte{byte(len(list) >> 8), byte(len(list))}, list...)
	ext := append([]byte{0x00, 0x00, byte(len(data) >> 8), byte(len(data))}, data...)
	body := []byte{0x03, 0x03}
	body = append(body, make([]byte, 32)...)    // random
	body = append(body, 0x00)                   // no session id
	body = append(body, 0x00, 0x02, 0x13, 0x01) // one cipher suite
	body = append(body, 0x01, 0x00)             // no compression
	body = append(body, byte(len(ext)>>8), byte(len(ext)))
	body = append(body, ext...)
	hs := append([]byte{0x01, byte(len(body) >> 16), byte(len(body) >> 8), byte(len(body))}, body...)
	return append([]byte{0x16, 0x03, 0x01, byte(len(hs) >> 8), byte(len(hs))}, hs...)
}

// relayConn hands one accepted connection to handle and answers from the client side:
// it writes send, half-closes and returns what came back until close.
func relayConn(t *testing.T, e *Engine, tlsPort bool, send []byte) (echo []byte) {
	t.Helper()
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	defer ln.Close()
	done := make(chan struct{})
	go func() {
		c, err := ln.Accept()
		if err != nil {
			close(done)
			return
		}
		go e.handle(c, tlsPort)
		close(done)
	}()
	client, err := net.Dial("tcp", ln.Addr().String())
	if err != nil {
		t.Fatal(err)
	}
	defer client.Close()
	select {
	case <-done:
	case <-time.After(3 * time.Second):
		t.Fatal("the relay test listener did not accept")
	}
	if _, err := client.Write(send); err != nil {
		t.Fatal(err)
	}
	if err := client.(*net.TCPConn).CloseWrite(); err != nil {
		t.Fatal(err)
	}
	client.SetReadDeadline(time.Now().Add(5 * time.Second))
	echo, _ = io.ReadAll(client)
	return echo
}

// relayEngine builds an engine with a compiled config by hand (no Apply: it must not touch
// nftables) and seeds the DoH cache so name resolution never leaves loopback.
func relayEngine(t *testing.T, up *echoUp, rec *recorder, evs func(logs.Conn)) (*Engine, *compiled) {
	t.Helper()
	e := New(Options{Log: slog.New(slog.NewTextHandler(io.Discard, nil)), Events: evs, TLSAddr: "off", HTTPAddr: "off"})
	c := &compiled{
		cfg: Config{NodeID: 3, Version: 1, Whitelist: true, Egress: "socks5://127.0.0.1:9"},
		matcher: match.Build([]match.Group{
			{ID: 5, Domains: []string{"a.relay.example"}},
		}, nil),
		groups:  map[int64]*GroupConf{5: {ID: 5, Name: "relay", Layer: "L7", Domains: []string{"a.relay.example"}}},
		clients: map[netip.Addr]*ClientConf{},
		trusted: map[netip.Addr]bool{},
		dial:    rec.dial("127.0.0.1:1", up),
	}
	e.cfg.Store(c)
	e.doh = map[string]dohHit{"a.relay.example": {ip: netip.MustParseAddr("127.0.0.1"), exp: time.Now().Add(time.Minute)}}
	return e, c
}

// waitEvent takes one connection event, failing the test when none arrives in time.
func waitEvent(t *testing.T, evs <-chan logs.Conn) logs.Conn {
	t.Helper()
	select {
	case ev := <-evs:
		return ev
	case <-time.After(3 * time.Second):
		t.Fatal("no connection event")
		return logs.Conn{}
	}
}

func waitNoEvent(t *testing.T, evs <-chan logs.Conn) {
	t.Helper()
	select {
	case ev := <-evs:
		t.Fatalf("unexpected connection event %+v", ev)
	case <-time.After(300 * time.Millisecond):
	}
}

func TestRelayTLS(t *testing.T) {
	up := newEchoUp(t)
	rec := &recorder{}
	evs := make(chan logs.Conn, 8)
	e, _ := relayEngine(t, up, rec, func(c logs.Conn) { evs <- c })
	// the test conn comes from loopback, not the whitelist: open it up
	e.cfg.Load().cfg.Whitelist = false

	echo := relayConn(t, e, true, tlsHello("a.relay.example"))
	if got := up.next(t); string(got) != string(tlsHello("a.relay.example")) {
		t.Fatalf("upstream got %d bytes, want the ClientHello replayed", len(got))
	}
	if string(echo) != string(tlsHello("a.relay.example")) {
		t.Fatalf("client got %d bytes, want the echo", len(echo))
	}
	if dialed := rec.list(); len(dialed) != 1 || dialed[0] != "127.0.0.1:443" {
		t.Fatalf("dialled %v, want the resolved upstream 127.0.0.1:443", dialed)
	}
	if ev := waitEvent(t, evs); ev.Result != "closed" || ev.Dest != "a.relay.example" || ev.GroupID != 5 {
		t.Fatalf("event %+v, want closed for a.relay.example in group 5", ev)
	}
}

func (u *echoUp) next(t *testing.T) []byte {
	t.Helper()
	select {
	case b := <-u.seen:
		return b
	case <-time.After(3 * time.Second):
		t.Fatal("the upstream saw no connection")
		return nil
	}
}

func TestRelayRefused(t *testing.T) {
	up := newEchoUp(t)
	rec := &recorder{}
	evs := make(chan logs.Conn, 8)
	e, _ := relayEngine(t, up, rec, func(c logs.Conn) { evs <- c })

	echo := relayConn(t, e, true, tlsHello("a.relay.example"))
	if len(echo) != 0 {
		t.Fatalf("client got %d bytes, want a closed connection", len(echo))
	}
	if dialed := rec.list(); len(dialed) != 0 {
		t.Fatalf("dialled %v, want nothing: the client is not on the whitelist", dialed)
	}
	if ev := waitEvent(t, evs); ev.Result != "refused" || ev.Dest != "a.relay.example" || ev.Client != "127.0.0.1" {
		t.Fatalf("event %+v, want refused for 127.0.0.1", ev)
	}
	waitNoEvent(t, evs)
}

func TestRelayTrustedBypass(t *testing.T) {
	up := newEchoUp(t)
	rec := &recorder{}
	evs := make(chan logs.Conn, 8)
	e, c := relayEngine(t, up, rec, func(c logs.Conn) { evs <- c })
	c.trusted[netip.MustParseAddr("127.0.0.1")] = true

	relayConn(t, e, true, tlsHello("a.relay.example"))
	if got := up.next(t); len(got) == 0 {
		t.Fatal("a trusted client was not relayed without a client rule")
	}
	if ev := waitEvent(t, evs); ev.Result != "closed" {
		t.Fatalf("event %+v, want closed", ev)
	}
}

func TestRelayACME(t *testing.T) {
	up := newEchoUp(t)
	rec := &recorder{}
	evs := make(chan logs.Conn, 8)
	e, _ := relayEngine(t, up, rec, func(c logs.Conn) { evs <- c })
	e.acme = func(host, path string) ([]byte, bool) {
		if path == "/.well-known/acme-challenge/token" {
			return []byte("challenge-body"), true
		}
		return nil, false
	}

	req := []byte("GET /.well-known/acme-challenge/token HTTP/1.1\r\nHost: a.relay.example\r\n\r\n")
	echo := relayConn(t, e, false, req)
	if !strings.HasPrefix(string(echo), "HTTP/1.1 200 OK") || !strings.Contains(string(echo), "challenge-body") {
		t.Fatalf("answer %q, want the challenge body over 200 OK", echo)
	}
	if dialed := rec.list(); len(dialed) != 0 {
		t.Fatalf("dialled %v, want nothing: the challenge is answered locally", dialed)
	}
	waitNoEvent(t, evs) // the challenge is answered without a connection event
}

func TestRelayHTTP(t *testing.T) {
	up := newEchoUp(t)
	rec := &recorder{}
	evs := make(chan logs.Conn, 8)
	e, _ := relayEngine(t, up, rec, func(c logs.Conn) { evs <- c })
	e.cfg.Load().cfg.Whitelist = false

	req := []byte("GET / HTTP/1.1\r\nHost: a.relay.example\r\n\r\n")
	echo := relayConn(t, e, false, req)
	if got := up.next(t); string(got) != string(req) {
		t.Fatalf("upstream got %q, want the request head replayed", got)
	}
	if string(echo) != string(req) {
		t.Fatalf("client got %q, want the echo", echo)
	}
	if dialed := rec.list(); len(dialed) != 1 || dialed[0] != "127.0.0.1:80" {
		t.Fatalf("dialled %v, want 127.0.0.1:80", dialed)
	}
	if ev := waitEvent(t, evs); ev.Result != "closed" || ev.Port != 80 {
		t.Fatalf("event %+v, want closed on port 80", ev)
	}
}

func TestRelayGarbage(t *testing.T) {
	up := newEchoUp(t)
	rec := &recorder{}
	evs := make(chan logs.Conn, 8)
	e, _ := relayEngine(t, up, rec, func(c logs.Conn) { evs <- c })

	// not a TLS record at all
	echo := relayConn(t, e, true, []byte("GET / HTTP/1.1\r\n\r\n"))
	if len(echo) != 0 {
		t.Fatalf("client got %q, want a closed connection", echo)
	}
	if dialed := rec.list(); len(dialed) != 0 {
		t.Fatalf("dialled %v, want nothing", dialed)
	}
	waitNoEvent(t, evs)

	// a valid handshake record whose hello carries no server name
	hello := tlsHello("a.relay.example")
	hello = hello[:len(hello)-len("a.relay.example")] // cut the SNI name, lengths stay consistent enough to break parseSNI
	echo = relayConn(t, e, true, hello)
	if len(echo) != 0 {
		t.Fatalf("client got %q, want a closed connection", echo)
	}
	waitNoEvent(t, evs)
}

func TestRelayEgressFallback(t *testing.T) {
	up := newEchoUp(t)
	rec := &recorder{}
	evs := make(chan logs.Conn, 8)
	e, c := relayEngine(t, up, rec, func(c logs.Conn) { evs <- c })
	e.cfg.Load().cfg.Whitelist = false
	// the group's only exit refuses: the config's own egress dial is what is left
	c.groups[5].Exits = []ExitConf{{ID: 1, Addr: "127.0.0.1", Port: 1}}

	relayConn(t, e, true, tlsHello("a.relay.example"))
	if got := up.next(t); len(got) == 0 {
		t.Fatal("the egress fallback did not reach the test upstream")
	}
	dialed := rec.list()
	if len(dialed) != 2 || dialed[0] != "127.0.0.1:1" || dialed[1] != "127.0.0.1:443" {
		t.Fatalf("dialled %v, want the refused exit and then the egress target", dialed)
	}
	if ev := waitEvent(t, evs); ev.Result != "closed" {
		t.Fatalf("event %+v, want closed", ev)
	}
}
