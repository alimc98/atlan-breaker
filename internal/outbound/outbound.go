// Package outbound runs the local proxy a node uses for its outgoing Layer 7 connections,
// managed from the panel: usque (Cloudflare WARP over MASQUE) or an xray client for a VLESS
// link. The panel sends the spec in the node config; the node keeps the process running and
// reports its state back in every poll.
package outbound

import (
	"context"
	"crypto/sha256"
	"crypto/tls"
	"encoding/hex"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"strconv"
	"strings"
	"sync"
	"time"

	"golang.org/x/net/proxy"

	"github.com/Sir-MmD/dns-ui/internal/engine"
)

// Status is what a node reports about its managed outbound.
type Status struct {
	Mode    string `json:"mode,omitempty"`
	Port    int    `json:"port,omitempty"`
	Running bool   `json:"running"`
	Since   int64  `json:"since,omitempty"`
	Binary  string `json:"binary,omitempty"`
	Error   string `json:"error,omitempty"`
}

// Trace is the exit shown by Cloudflare's trace page when asked through the outbound.
type Trace struct {
	IP   string `json:"ip"`
	Loc  string `json:"loc"`
	Colo string `json:"colo"`
	Warp string `json:"warp"`
}

// Manager supervises one outbound process.
type Manager struct {
	dir string
	log *slog.Logger

	mu      sync.Mutex
	key     string // mode|port|payload hash: applying the same spec twice keeps the process
	spec    engine.OutboundConf
	cmd     *exec.Cmd
	running bool
	since   int64
	bin     string
	err     string
}

// New prepares a manager for a node (dir is the node's state directory).
func New(dir string, log *slog.Logger) *Manager {
	return &Manager{dir: dir, log: log}
}

// Apply starts, restarts or stops the outbound to match spec. nil or an empty mode turns it off.
func (m *Manager) Apply(spec *engine.OutboundConf) {
	m.mu.Lock()
	defer m.mu.Unlock()
	var s engine.OutboundConf
	if spec != nil {
		s = *spec
	}
	if s.Mode != "warp" && s.Mode != "vless" {
		if m.key != "" {
			m.stopLocked()
			m.key = ""
			m.spec = engine.OutboundConf{}
			m.err = ""
			if m.log != nil {
				m.log.Info("outbound stopped")
			}
		}
		return
	}
	if s.Port == 0 {
		s.Port = 40001
		if s.Mode == "vless" {
			s.Port = 1080
		}
	}
	key := s.Mode + "|" + strconv.Itoa(s.Port) + "|" + strconv.Itoa(len(s.Xray)) + "|" + s.Xray
	if key == m.key && m.running {
		return
	}
	m.stopLocked()
	m.key, m.spec, m.err = key, s, ""
	if err := m.startLocked(&s); err != nil {
		m.err = err.Error()
		if m.log != nil {
			m.log.Warn("outbound did not start", "mode", s.Mode, "err", err)
		}
		return
	}
	if m.log != nil {
		m.log.Info("outbound running", "mode", s.Mode, "port", s.Port, "bin", m.bin)
	}
}

func (m *Manager) stopLocked() {
	if m.cmd != nil && m.cmd.Process != nil {
		m.cmd.Process.Kill()
	}
	m.cmd, m.running = nil, false
}

func (m *Manager) startLocked(s *engine.OutboundConf) error {
	name := "usque"
	if s.Mode == "vless" {
		name = "xray"
	}
	bin := findBin(name)
	if bin == "" {
		return fmt.Errorf("%s is not installed on this node: put it in PATH or /usr/local/bin", name)
	}
	var args []string
	switch s.Mode {
	case "warp":
		args = warpArgs(s.Port)
	default:
		if strings.TrimSpace(s.Xray) == "" {
			return errors.New("the panel sent no xray config for this VLESS link")
		}
		if err := os.MkdirAll(m.dir, 0o700); err != nil {
			return err
		}
		p := filepath.Join(m.dir, "xray-client.json")
		if err := os.WriteFile(p, []byte(s.Xray), 0o600); err != nil {
			return err
		}
		args = []string{"-c", p}
	}
	// the local SOCKS port must be ours: 3x-ui, the system usque or a stray xray may hold it
	if s.Port > 0 {
		ln, err := net.Listen("tcp", net.JoinHostPort("127.0.0.1", strconv.Itoa(s.Port)))
		if err != nil {
			return fmt.Errorf("127.0.0.1:%d is already in use on this node (3x-ui, the old usque service?): choose another local SOCKS port", s.Port)
		}
		ln.Close()
	}
	cmd := exec.Command(bin, args...)
	tb := &tailBuf{}
	cmd.Stdout, cmd.Stderr = tb, tb
	if err := cmd.Start(); err != nil {
		return fmt.Errorf("%s did not start: %w", filepath.Base(bin), err)
	}
	m.cmd, m.bin, m.running, m.since = cmd, bin, true, time.Now().Unix()
	go func() {
		werr := cmd.Wait()
		m.mu.Lock()
		if m.cmd != cmd {
			m.mu.Unlock()
			return // stopped or replaced on purpose
		}
		m.cmd, m.running = nil, false
		msg := strings.TrimSpace(tb.String())
		if len(msg) > 300 {
			msg = msg[len(msg)-300:]
		}
		if msg == "" {
			if werr != nil {
				msg = werr.Error()
			} else {
				msg = "exited"
			}
		}
		m.err = "exited: " + msg
		m.mu.Unlock()
		if m.log != nil {
			m.log.Warn("outbound exited, restarting it", "err", msg)
		}
		m.restartAfterCrash()
	}()
	return nil
}

// restartAfterCrash brings the helper back after it died on its own: without it a killed xray
// would leave the entry without its tunnel for good, and a killed usque an exit without WARP.
// The spec applied by the panel stays in force until a new one arrives or the outbound is off.
func (m *Manager) restartAfterCrash() {
	delay := 3 * time.Second
	for {
		time.Sleep(delay)
		m.mu.Lock()
		if m.key == "" || m.cmd != nil {
			m.mu.Unlock()
			return // turned off, or replaced by a fresh Apply
		}
		spec := m.spec
		err := m.startLocked(&spec)
		if err == nil {
			m.err = ""
			m.mu.Unlock()
			if m.log != nil {
				m.log.Info("outbound restarted", "mode", spec.Mode, "port", spec.Port)
			}
			return
		}
		m.err = err.Error()
		msg := m.err
		m.mu.Unlock()
		if m.log != nil {
			m.log.Warn("outbound restart failed", "err", msg)
		}
		if delay < 30*time.Second {
			delay *= 2
			if delay > 30*time.Second {
				delay = 30 * time.Second
			}
		}
	}
}

// warpArgs builds the usque command line. DNS_UI_USQUE_ARGS overrides it; {port} is replaced.
// It reuses the node's registered WARP identity (/opt/usque/config.json unless
// DNS_UI_USQUE_CONFIG says otherwise) so a panel-managed usque joins the same device.
func warpArgs(port int) []string {
	if tpl := os.Getenv("DNS_UI_USQUE_ARGS"); tpl != "" {
		p := strconv.Itoa(port)
		var out []string
		for _, f := range strings.Fields(tpl) {
			out = append(out, strings.ReplaceAll(f, "{port}", p))
		}
		return out
	}
	args := []string{"socks", "--http2", "-b", "127.0.0.1", "-p", strconv.Itoa(port)}
	cfg := ConfigPath()
	if fi, err := os.Stat(cfg); err == nil && !fi.IsDir() {
		args = append(args, "-c", cfg)
	}
	return args
}

// findBin locates a helper binary: its env override first, then PATH, /usr/local/bin, and
// for xray also the xray 3x-ui installs. Two programs can use one binary safely: each runs
// with its own config, so the node never touches x-ui's xray or its files.
func findBin(name string) string {
	if v := strings.TrimSpace(os.Getenv("DNS_UI_" + strings.ToUpper(name) + "_BIN")); v != "" {
		return v
	}
	if p, err := exec.LookPath(name); err == nil {
		return p
	}
	cands := []string{filepath.Join("/usr/local/bin", name)}
	if name == "xray" {
		cands = append(cands, "/usr/local/x-ui/bin/xray-linux-amd64", "/usr/local/x-ui/bin/xray")
	}
	for _, p := range cands {
		if fi, err := os.Stat(p); err == nil && !fi.IsDir() {
			return p
		}
	}
	return ""
}

// Status returns the current state.
func (m *Manager) Status() Status {
	m.mu.Lock()
	defer m.mu.Unlock()
	st := Status{Running: m.running, Error: m.err, Binary: m.bin}
	if m.spec.Mode != "" {
		st.Mode, st.Port, st.Since = m.spec.Mode, m.spec.Port, m.since
	}
	return st
}

// Check asks Cloudflare's trace page through the outbound: the exit IP proves the tunnel works.
func (m *Manager) Check(ctx context.Context) (Trace, error) {
	m.mu.Lock()
	mode, port, running, runErr := m.spec.Mode, m.spec.Port, m.running, m.err
	m.mu.Unlock()
	if mode == "" {
		return Trace{}, errors.New("this node has no managed outbound")
	}
	if !running {
		if runErr != "" {
			return Trace{}, errors.New("the outbound is not running: " + runErr)
		}
		return Trace{}, errors.New("the outbound is not running")
	}
	d, err := proxy.SOCKS5("tcp", net.JoinHostPort("127.0.0.1", strconv.Itoa(port)), nil, &net.Dialer{Timeout: 8 * time.Second})
	if err != nil {
		return Trace{}, err
	}
	hc := &http.Client{
		Timeout: 20 * time.Second,
		Transport: &http.Transport{
			DisableKeepAlives: true,
			TLSClientConfig:   &tls.Config{},
			DialContext:       func(_ context.Context, network, addr string) (net.Conn, error) { return d.Dial(network, addr) },
		},
	}
	req, err := http.NewRequestWithContext(ctx, "GET", "https://www.cloudflare.com/cdn-cgi/trace", nil)
	if err != nil {
		return Trace{}, err
	}
	resp, err := hc.Do(req)
	if err != nil {
		return Trace{}, err
	}
	defer resp.Body.Close()
	b, _ := io.ReadAll(io.LimitReader(resp.Body, 8<<10))
	if resp.StatusCode != 200 {
		return Trace{}, fmt.Errorf("the trace page answered %s", resp.Status)
	}
	var tr Trace
	for _, line := range strings.Split(string(b), "\n") {
		k, v, ok := strings.Cut(strings.TrimSpace(line), "=")
		if !ok {
			continue
		}
		switch k {
		case "ip":
			tr.IP = v
		case "loc":
			tr.Loc = v
		case "colo":
			tr.Colo = v
		case "warp":
			tr.Warp = v
		}
	}
	if tr.IP == "" {
		return Trace{}, errors.New("the trace page gave no address")
	}
	return tr, nil
}

// Close stops the process and keeps it stopped.
func (m *Manager) Close() {
	m.mu.Lock()
	defer m.mu.Unlock()
	m.key = ""
	m.stopLocked()
}

// UsqueBinPath is where the panel installs usque on a node.
const UsqueBinPath = "/usr/local/bin/usque"

// ConfigPath is the registered WARP identity usque writes on register and reads on socks.
func ConfigPath() string {
	if v := strings.TrimSpace(os.Getenv("DNS_UI_USQUE_CONFIG")); v != "" {
		return v
	}
	return "/opt/usque/config.json"
}

// InstallFile installs usque from a local file (the panel server itself) and registers a
// WARP device when the node has no identity yet. It reports whether a device was registered.
func InstallFile(ctx context.Context, log *slog.Logger, src string) (bool, error) {
	in, err := os.Open(src)
	if err != nil {
		return false, err
	}
	defer in.Close()
	return installFrom(ctx, log, in)
}

// InstallURL downloads usque from the panel (checked against sum) and installs it. dial, when
// not nil, carries the request through the node's own outbound, which is how a node that cannot
// reach the panel directly still installs it.
func InstallURL(ctx context.Context, log *slog.Logger, url, sum string, insecure bool, dial func(ctx context.Context, network, addr string) (net.Conn, error)) (bool, error) {
	want, err := hex.DecodeString(sum)
	if err != nil || len(want) != sha256.Size {
		return false, errors.New("a sha256 of the file is needed")
	}
	tr := &http.Transport{TLSClientConfig: &tls.Config{InsecureSkipVerify: insecure}}
	if dial != nil {
		tr.DialContext = dial
	}
	hc := &http.Client{Timeout: 3 * time.Minute, Transport: tr}
	req, err := http.NewRequestWithContext(ctx, "GET", url, nil)
	if err != nil {
		return false, err
	}
	resp, err := hc.Do(req)
	if err != nil {
		return false, err
	}
	defer resp.Body.Close()
	if resp.StatusCode != 200 {
		return false, fmt.Errorf("the panel answered %s for usque", resp.Status)
	}
	body, err := io.ReadAll(io.LimitReader(resp.Body, 64<<20))
	if err != nil {
		return false, err
	}
	got := sha256.Sum256(body)
	if !hmacEqual(got[:], want) {
		return false, errors.New("the downloaded usque does not match the sha256 the panel sent")
	}
	return installFrom(ctx, log, strings.NewReader(string(body)))
}

func hmacEqual(a, b []byte) bool {
	if len(a) != len(b) {
		return false
	}
	var v byte
	for i := range a {
		v |= a[i] ^ b[i]
	}
	return v == 0
}

func installFrom(ctx context.Context, log *slog.Logger, r io.Reader) (bool, error) {
	tmp := UsqueBinPath + ".new"
	f, err := os.OpenFile(tmp, os.O_CREATE|os.O_TRUNC|os.O_WRONLY, 0o755)
	if err != nil {
		return false, err
	}
	if _, err := io.Copy(f, r); err != nil {
		f.Close()
		os.Remove(tmp)
		return false, err
	}
	if err := f.Sync(); err != nil {
		f.Close()
		os.Remove(tmp)
		return false, err
	}
	f.Close()
	if out, err := exec.CommandContext(ctx, tmp, "--help").CombinedOutput(); err != nil {
		os.Remove(tmp)
		return false, fmt.Errorf("the usque binary does not run: %s", strings.TrimSpace(string(out)))
	}
	if err := os.Rename(tmp, UsqueBinPath); err != nil {
		return false, err
	}
	return registerIfNeeded(ctx, log)
}

// registerIfNeeded creates the WARP identity (usque register) when the node has none: the
// config of an earlier usque install is reused as it is.
func registerIfNeeded(ctx context.Context, log *slog.Logger) (bool, error) {
	cfg := ConfigPath()
	if fi, err := os.Stat(cfg); err == nil && !fi.IsDir() && fi.Size() > 0 {
		return false, nil
	}
	if err := os.MkdirAll(filepath.Dir(cfg), 0o700); err != nil {
		return false, err
	}
	bin := findBin("usque")
	if bin == "" {
		bin = UsqueBinPath
	}
	cctx, cancel := context.WithTimeout(ctx, 90*time.Second)
	defer cancel()
	cmd := exec.CommandContext(cctx, bin, "register", "-a", "-c", cfg)
	tb := &tailBuf{}
	cmd.Stdout, cmd.Stderr = tb, tb
	if err := cmd.Run(); err != nil {
		msg := strings.TrimSpace(tb.String())
		if len(msg) > 300 {
			msg = msg[len(msg)-300:]
		}
		return false, fmt.Errorf("usque register failed: %v: %s", err, msg)
	}
	if log != nil {
		log.Info("warp device registered", "config", cfg)
	}
	return true, nil
}

// tailBuf keeps the last stderr lines of the helper for error reports.
type tailBuf struct {
	mu sync.Mutex
	b  []byte
}

func (t *tailBuf) Write(p []byte) (int, error) {
	t.mu.Lock()
	t.b = append(t.b, p...)
	if len(t.b) > 2048 {
		t.b = t.b[len(t.b)-2048:]
	}
	t.mu.Unlock()
	return len(p), nil
}

func (t *tailBuf) String() string {
	t.mu.Lock()
	defer t.mu.Unlock()
	return string(t.b)
}
