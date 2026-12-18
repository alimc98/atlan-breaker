package engine

import (
	"bufio"
	"context"
	"errors"
	"fmt"
	"io"
	"net"
	"net/netip"
	"strconv"
	"strings"
	"sync"
	"syscall"
	"time"

	"golang.org/x/sys/unix"

	"github.com/Sir-MmD/dns-ui/internal/logs"
)

// setL7 starts or stops the Layer 7 listeners (TLS and HTTP, on the configured addresses).
func (e *Engine) setL7(on bool) error {
	e.mu.Lock()
	defer e.mu.Unlock()
	if on && len(e.l7ln) > 0 {
		return nil
	}
	if !on {
		for _, ln := range e.l7ln {
			ln.Close()
		}
		e.l7ln = nil
		return nil
	}
	lc := net.ListenConfig{Control: func(network, address string, c syscall.RawConn) error {
		var err error
		c.Control(func(fd uintptr) { err = unix.SetsockoptInt(int(fd), unix.SOL_SOCKET, unix.SO_REUSEADDR, 1) })
		return err
	}}
	var errs []error
	for _, la := range e.l7addrs {
		ln, err := lc.Listen(context.Background(), "tcp", la.addr)
		if err != nil {
			errs = append(errs, fmt.Errorf("layer 7 %s: %w", la.addr, err))
			continue
		}
		e.l7ln = append(e.l7ln, ln)
		go e.accept(ln, la.tls)
	}
	return errors.Join(errs...)
}

func (e *Engine) accept(ln net.Listener, tlsPort bool) {
	wait := 5 * time.Millisecond
	for {
		c, err := ln.Accept()
		if err != nil {
			if errors.Is(err, net.ErrClosed) {
				return
			}
			// out of file descriptors or memory: wait and try again rather than stop for good
			time.Sleep(wait)
			if wait < time.Second {
				wait *= 2
			}
			continue
		}
		wait = 5 * time.Millisecond
		go e.handle(c, tlsPort)
	}
}

func addrOf(a net.Addr) netip.Addr {
	if t, ok := a.(*net.TCPAddr); ok {
		ip, _ := netip.AddrFromSlice(t.IP)
		return ip.Unmap()
	}
	return netip.Addr{}
}

// bufferedConn keeps the bytes a bufio.Reader already pulled for the PROXY line.
type bufferedConn struct {
	net.Conn
	r *bufio.Reader
}

func (b *bufferedConn) Read(p []byte) (int, error) { return b.r.Read(p) }

// readProxyLine reads one PROXY protocol version 1 line and returns the source address.
func readProxyLine(br *bufio.Reader) (netip.Addr, error) {
	line, err := br.ReadString('\n')
	if err != nil || len(line) > 108 || !strings.HasPrefix(line, "PROXY ") {
		return netip.Addr{}, errors.New("no PROXY protocol line")
	}
	f := strings.Fields(line)
	if len(f) < 6 {
		return netip.Addr{}, errors.New("short PROXY line")
	}
	if f[1] != "TCP4" && f[1] != "TCP6" {
		return netip.Addr{}, errors.New("unknown PROXY family")
	}
	a, err := netip.ParseAddr(f[2])
	if err != nil {
		return netip.Addr{}, err
	}
	return a.Unmap(), nil
}

// parseProxyAllow reads DNS_UI_PROXY_TRUST: a comma-separated prefix list of peers
// whose PROXY line is trusted. Empty means loopback only; "any" trusts everyone —
// the old, unsafe behavior, kept as an explicit operator opt-in.
func parseProxyAllow(s string) []netip.Prefix {
	s = strings.TrimSpace(s)
	if s == "" {
		return []netip.Prefix{netip.MustParsePrefix("127.0.0.0/8"), netip.MustParsePrefix("::1/128")}
	}
	if s == "any" {
		return nil
	}
	var ps []netip.Prefix
	for _, p := range strings.Split(s, ",") {
		p = strings.TrimSpace(p)
		if p == "" {
			continue
		}
		if prefix, err := netip.ParsePrefix(p); err == nil {
			ps = append(ps, prefix)
		}
	}
	if len(ps) == 0 {
		// nothing parseable: stay on the safe default instead of trusting no one silently
		return parseProxyAllow("")
	}
	return ps
}

// proxyPeerAllowed says whether a connection's own address may hand us a PROXY line.
// A peer outside the list is an ordinary relay client: its own connection address is
// the client, and any PROXY bytes it sends are just payload.
func proxyPeerAllowed(peer netip.Addr, allow []netip.Prefix) bool {
	if len(allow) == 0 {
		return true
	}
	peer = peer.Unmap()
	for _, p := range allow {
		if p.Contains(peer) {
			return true
		}
	}
	return false
}

func (e *Engine) handle(c net.Conn, tlsPort bool) {
	defer c.Close()
	start := time.Now()
	client := addrOf(c.RemoteAddr())
	if e.proxy && proxyPeerAllowed(client, e.proxyAllow) {
		// nginx runs in front: its PROXY line carries the real client address
		c.SetReadDeadline(time.Now().Add(5 * time.Second))
		br := bufio.NewReader(c)
		a, err := readProxyLine(br)
		c.SetReadDeadline(time.Time{})
		if err != nil {
			return
		}
		c = &bufferedConn{Conn: c, r: br}
		client = a
	}
	port := 443
	if !tlsPort {
		port = 80
	}
	ev := logs.Conn{TS: start.UnixMilli(), Layer: logs.L7, Client: client.String(), Port: port, Proto: "tcp", NodeID: e.Config().NodeID}
	finish := func(result string) {
		ev.End = time.Now().UnixMilli()
		ev.Result = result
		if e.events != nil {
			e.events(ev)
		}
	}

	c.SetReadDeadline(time.Now().Add(10 * time.Second))
	var head []byte
	var name, path string
	var err error
	if tlsPort {
		head, name, err = readClientHello(c)
	} else {
		head, name, path, err = readHTTPHost(c)
	}
	c.SetReadDeadline(time.Time{})
	if err != nil || name == "" {
		// scanners and broken clients: not worth a log line each
		return
	}
	ev.Dest = name

	// HTTP-01 challenges for the panel's own certificate
	if !tlsPort && e.acme != nil {
		if body, ok := e.acme(name, path); ok {
			fmt.Fprintf(c, "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\nContent-Length: %d\r\nConnection: close\r\n\r\n", len(body))
			c.Write(body)
			return
		}
	}

	cfg := e.cfg.Load()
	gid := cfg.matcher.Match(name)
	ev.GroupID = gid
	cl, ok := cfg.client(client)
	allowed := gid != 0 && ok && cl.allows(gid)
	if cfg.trusted[client] {
		allowed = true // the panel itself, for example Telegram through this node
	}
	if !allowed {
		finish("refused")
		return
	}

	g := cfg.groups[gid]
	var up net.Conn
	if g != nil && len(g.Exits) > 0 && tlsPort {
		up, err = e.dialExit(cfg, g)
		if err != nil && cfg.cfg.Egress != "" {
			// every exit refused: this server's own outbound is the way left
			ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
			dest, derr := e.resolveName(ctx, cfg, name)
			cancel()
			if derr == nil {
				up, err = cfg.dial("tcp", netip.AddrPortFrom(dest, uint16(port)).String())
			}
		}
	} else {
		ctx, cancel := context.WithTimeout(context.Background(), 8*time.Second)
		dest, lerr := e.resolveName(ctx, cfg, name)
		cancel()
		if lerr != nil {
			finish("failed")
			return
		}
		up, err = cfg.dial("tcp", netip.AddrPortFrom(dest, uint16(port)).String())
	}
	if err != nil {
		finish("failed")
		return
	}
	defer up.Close()
	if _, err := up.Write(head); err != nil {
		finish("failed")
		return
	}
	e.counters.l7conns.Add(1)
	e.counters.open.Add(1)
	defer e.counters.open.Add(-1)

	var b *bucket
	if bps := cfg.rate(client); bps > 0 {
		v, _ := e.buckets.LoadOrStore(client, newBucket(bps))
		b = v.(*bucket)
	}
	ev.Up = int64(len(head))
	var wg sync.WaitGroup
	wg.Add(1)
	go func() {
		defer wg.Done()
		n := e.pipe(up, c, b, client, true)
		ev.Up += n
		if t, ok := up.(*net.TCPConn); ok {
			t.CloseWrite()
		}
	}()
	ev.Down = e.pipe(c, up, b, client, false)
	if t, ok := c.(*net.TCPConn); ok {
		t.CloseWrite()
	}
	// give the other direction a moment to finish after one side closed
	done := make(chan struct{})
	go func() { wg.Wait(); close(done) }()
	select {
	case <-done:
	case <-time.After(30 * time.Second):
		c.Close()
		up.Close()
		<-done
	}
	e.addUsage(ev.Client, int64(len(head)), true)
	finish("closed")
}

// dialExit hands a connection to one of the group's exit servers. The order follows the
// group's mode: round robin, the first exit only, or the first that answers.
func (e *Engine) dialExit(cfg *compiled, g *GroupConf) (net.Conn, error) {
	order := g.Exits
	if len(order) == 0 {
		return nil, errors.New("no exit servers")
	}
	switch g.Mode {
	case "single":
		order = order[:1]
	case "failover":
		// as given
	default:
		e.rrMu.Lock()
		n := e.rr[g.ID]
		e.rr[g.ID] = n + 1
		e.rrMu.Unlock()
		i := int(n % int64(len(order)))
		if i != 0 {
			rot := append([]ExitConf{}, order[i:]...)
			order = append(rot, order[:i]...)
		}
	}
	var lastErr error
	for _, x := range order {
		if x.Addr == "" {
			continue
		}
		port := x.Port
		if port == 0 {
			port = 443
		}
		c, err := cfg.dial("tcp", net.JoinHostPort(x.Addr, strconv.Itoa(port)))
		if err == nil {
			return c, nil
		}
		lastErr = err
	}
	if lastErr == nil {
		lastErr = errors.New("no usable exit server")
	}
	return nil, lastErr
}

// pipe copies src to dst, counting bytes (and slowing down when the client is throttled).
func (e *Engine) pipe(dst, src net.Conn, b *bucket, client netip.Addr, upstream bool) int64 {
	buf := make([]byte, 32*1024)
	var total int64
	ip := client.String()
	for {
		src.SetReadDeadline(time.Now().Add(10 * time.Minute))
		n, err := src.Read(buf)
		if n > 0 {
			if b != nil {
				b.wait(n)
			}
			if _, werr := dst.Write(buf[:n]); werr != nil {
				return total + int64(n)
			}
			total += int64(n)
			if upstream {
				e.counters.l7up.Add(int64(n))
			} else {
				e.counters.l7down.Add(int64(n))
			}
			e.addUsage(ip, int64(n), upstream)
		}
		if err != nil {
			if !errors.Is(err, io.EOF) {
				return total
			}
			return total
		}
	}
}

// bucket is a token bucket shared by every connection of one throttled client.
type bucket struct {
	mu     sync.Mutex
	rate   float64 // bytes per second
	tokens float64
	last   time.Time
}

func newBucket(bps int64) *bucket {
	return &bucket{rate: float64(bps), tokens: float64(bps), last: time.Now()}
}

func (b *bucket) wait(n int) {
	b.mu.Lock()
	now := time.Now()
	b.tokens += now.Sub(b.last).Seconds() * b.rate
	if b.tokens > b.rate {
		b.tokens = b.rate
	}
	b.last = now
	b.tokens -= float64(n)
	var sleep time.Duration
	if b.tokens < 0 {
		sleep = time.Duration(-b.tokens / b.rate * float64(time.Second))
	}
	b.mu.Unlock()
	if sleep > 0 {
		time.Sleep(sleep)
	}
}
