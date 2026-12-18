package panel

import (
	"context"
	"crypto/tls"
	"encoding/json"
	"io"
	"log/slog"
	"net"
	"net/http"
	"path/filepath"
	"strconv"
	"strings"
	"sync"
	"testing"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/engine"
	"github.com/Sir-MmD/dns-ui/internal/node"
	"github.com/Sir-MmD/dns-ui/internal/pki"
	"github.com/Sir-MmD/dns-ui/internal/store"
	"github.com/Sir-MmD/dns-ui/internal/version"
)

// recHandler collects the messages the panel logs.
type recHandler struct {
	mu   sync.Mutex
	msgs []string
}

func (h *recHandler) Enabled(context.Context, slog.Level) bool { return true }
func (h *recHandler) Handle(_ context.Context, r slog.Record) error {
	h.mu.Lock()
	h.msgs = append(h.msgs, r.Message)
	h.mu.Unlock()
	return nil
}
func (h *recHandler) WithAttrs([]slog.Attr) slog.Handler { return h }
func (h *recHandler) WithGroup(string) slog.Handler      { return h }
func (h *recHandler) count(contains string) int {
	h.mu.Lock()
	defer h.mu.Unlock()
	n := 0
	for _, m := range h.msgs {
		if strings.Contains(m, contains) {
			n++
		}
	}
	return n
}

// fakeNode is a loopback TLS server that speaks enough of the node API for tick:
// a config endpoint that fails on demand and a poll endpoint that answers.
type fakeNode struct {
	srv     *http.Server
	addr    string
	mu      sync.Mutex
	cfgBody string // non-empty: PUT /v1/config answers this status body
	cfgOK   bool   // PUT /v1/config answers ok
}

func newFakeNode(t *testing.T, id int64) (*fakeNode, *pki.CA, *node.Client) {
	t.Helper()
	ca, err := pki.LoadOrCreateCA(t.TempDir())
	if err != nil {
		t.Fatal(err)
	}
	keyPEM, csrPEM, err := pki.NewNodeKey()
	if err != nil {
		t.Fatal(err)
	}
	certPEM, _, _, err := ca.SignNode(csrPEM, id, nil)
	if err != nil {
		t.Fatal(err)
	}
	cert, err := tls.X509KeyPair(certPEM, keyPEM)
	if err != nil {
		t.Fatal(err)
	}
	ln, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	f := &fakeNode{}
	mux := http.NewServeMux()
	mux.HandleFunc("PUT /v1/config", func(w http.ResponseWriter, r *http.Request) {
		f.mu.Lock()
		body, ok := f.cfgBody, f.cfgOK
		f.mu.Unlock()
		if body != "" {
			http.Error(w, body, 500)
			return
		}
		if ok {
			w.Header().Set("Content-Type", "application/json")
			io.WriteString(w, `{"ok":true}`)
			return
		}
		http.Error(w, "no fake config behaviour set", 500)
	})
	mux.HandleFunc("GET /v1/poll", func(w http.ResponseWriter, r *http.Request) {
		w.Header().Set("Content-Type", "application/json")
		json.NewEncoder(w).Encode(node.Poll{Seq: 1, Hello: node.Hello{Version: version.Version}})
	})
	f.srv = &http.Server{Handler: mux}
	f.addr = ln.Addr().String()
	go f.srv.Serve(tls.NewListener(ln, &tls.Config{
		Certificates: []tls.Certificate{cert},
		ClientCAs:    ca.Pool(),
		ClientAuth:   tls.RequireAndVerifyClientCert,
		MinVersion:   tls.VersionTLS13,
	}))
	t.Cleanup(func() { f.srv.Close() })
	host, portS, _ := net.SplitHostPort(f.addr)
	port, _ := strconv.Atoi(portS)
	c := node.NewClient(id, host, port, ca, func(string) bool { return true }, nil)
	return f, ca, c
}

// pushHarness builds the manager, one remote node and the log recorder tick runs against.
func pushHarness(t *testing.T, id int64) (*nodeManager, *remoteNode, *recHandler, *fakeNode) {
	t.Helper()
	f, _, c := newFakeNode(t, id)
	db, err := store.Open(filepath.Join(t.TempDir(), "push.db"))
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { db.Close() })
	rec := &recHandler{}
	p := &Panel{DB: db, Log: slog.New(rec), m: newMetrics()}
	m := &nodeManager{p: p}
	r := &remoteNode{id: id, name: "edge", since: time.Now(), client: c}
	return m, r, rec, f
}

func TestNodePushFailBeforeDown(t *testing.T) {
	m, r, rec, f := pushHarness(t, 7)
	f.mu.Lock()
	f.cfgBody = `{"error":"kaputt"}` // not a connection error: the node took the call
	f.mu.Unlock()
	r.cfg = engine.Config{Version: 3}

	m.tick(context.Background(), r)

	if r.wasDown {
		t.Fatal("a failure inside the 60 s window must not mark the node down")
	}
	if n := rec.count("node down"); n != 0 {
		t.Fatalf("%d down notices before the window, want none", n)
	}
	r.mu.Lock()
	pushed := r.pushed
	r.mu.Unlock()
	if pushed != 3 {
		// the node answered: the config counts as taken even though it complained
		t.Fatalf("pushed = %d, want 3 after a non-connection error", pushed)
	}
}

func TestNodePushFailNotifiesOnce(t *testing.T) {
	m, r, rec, f := pushHarness(t, 7)
	f.mu.Lock()
	f.cfgBody = `{"error":"kaputt"}`
	f.mu.Unlock()
	r.cfg = engine.Config{Version: 3}
	r.mu.Lock()
	r.lastSeen = time.Now().Add(-90 * time.Second)
	r.mu.Unlock()

	m.tick(context.Background(), r)
	if !r.wasDown {
		t.Fatal("a failure 90 s after the last sighting must mark the node down")
	}
	if n := rec.count("node down"); n != 1 {
		t.Fatalf("%d down notices, want exactly one", n)
	}

	// the next failure stays quiet while the node is already marked down
	r.mu.Lock()
	r.pushed = 0 // push the same config again so tick takes the failing path
	r.mu.Unlock()
	m.tick(context.Background(), r)
	if n := rec.count("node down"); n != 1 {
		t.Fatalf("%d down notices after the second failure, want one", n)
	}
	if !r.wasDown {
		t.Fatal("wasDown was reset by a failure")
	}
}

func TestNodePushRecovers(t *testing.T) {
	m, r, rec, f := pushHarness(t, 7)
	f.mu.Lock()
	f.cfgOK = true // the push succeeds and the poll answers
	f.mu.Unlock()
	r.cfg = engine.Config{Version: 3}
	r.mu.Lock()
	r.wasDown = true
	r.mu.Unlock()

	m.tick(context.Background(), r)

	if r.wasDown {
		t.Fatal("a successful poll did not clear wasDown")
	}
	if n := rec.count("node back online"); n != 1 {
		t.Fatalf("%d back-online notices, want one", n)
	}
	r.mu.Lock()
	pushed, errTxt := r.pushed, r.err
	r.mu.Unlock()
	if pushed != 3 {
		t.Fatalf("pushed = %d, want 3 after a successful push", pushed)
	}
	if errTxt != "" {
		t.Fatalf("err = %q after a good poll", errTxt)
	}
}

func TestNodePushConnErrorKeepsPushed(t *testing.T) {
	// the node is gone: dialing its port is refused
	db, err := store.Open(filepath.Join(t.TempDir(), "push2.db"))
	if err != nil {
		t.Fatal(err)
	}
	defer db.Close()
	rec := &recHandler{}
	p := &Panel{DB: db, Log: slog.New(rec), m: newMetrics()}
	m := &nodeManager{p: p}
	ca, err := pki.LoadOrCreateCA(t.TempDir())
	if err != nil {
		t.Fatal(err)
	}
	c := node.NewClient(9, "127.0.0.1", 1, ca, nil, nil)
	r := &remoteNode{id: 9, name: "lost", since: time.Now(), client: c, cfg: engine.Config{Version: 4}}

	m.tick(context.Background(), r)

	r.mu.Lock()
	pushed, errTxt := r.pushed, r.err
	r.mu.Unlock()
	if pushed != 0 {
		t.Fatalf("pushed = %d, want 0: a dead node cannot be marked as having the config", pushed)
	}
	if errTxt == "" {
		t.Fatal("the failure did not surface as the node's error")
	}
	// refused inside the 60 s window: no down notice yet
	if n := rec.count("node down"); n != 0 {
		t.Fatalf("%d down notices inside the window, want none", n)
	}
}
