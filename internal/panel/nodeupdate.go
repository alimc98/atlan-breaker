package panel

import (
	"context"
	"errors"
	"fmt"
	"os"
	"runtime"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/node"
	"github.com/Sir-MmD/dns-ui/internal/store"
	"github.com/Sir-MmD/dns-ui/internal/version"
)

// Nodes follow the panel's version. With "Update nodes too" on, a node that answers with
// another version than the panel's is moved to the panel's version after a poll, however the
// panel itself was updated (from Settings, by install.sh, by hand). A node that was offline
// catches up when it is back. The panel's own binary serves nodes of its CPU type; other ones
// get the release from GitHub, checked against its sha256sums.txt.
const (
	updateSettle = 30 * time.Second // the panel runs this long first, so a broken release stays put
	updateGap    = 20 * time.Second // between two node updates: one node at a time
	updateRetry  = time.Hour        // after a failed attempt, or one the node did not take
)

// syncVersion starts an update of r when it runs another version than the panel. A node in
// Docker is left alone: its image is what gets updated (the node card says so).
func (m *nodeManager) syncVersion(r *remoteNode, ver, arch string, docker bool) {
	if ver == versionString() || docker {
		r.mu.Lock()
		r.updErr = ""
		r.mu.Unlock()
		return
	}
	if ver == "" || time.Since(m.p.Started) < updateSettle || !config.LoadUpdate(m.p.DB).NodesToo {
		return
	}
	r.mu.Lock()
	wait := r.updating || time.Since(r.updTry) < updateRetry
	r.mu.Unlock()
	if wait || !m.updateSlot(false) {
		return
	}
	go m.updateNode(r, arch, ver)
}

// updateSlot reserves the one node update that may run. A manual update (now) does not wait
// for the gap after the previous one.
func (m *nodeManager) updateSlot(now bool) bool {
	m.updMu.Lock()
	defer m.updMu.Unlock()
	if m.updRunning || (!now && time.Since(m.updLast) < updateGap) {
		return false
	}
	m.updRunning, m.updLast = true, time.Now()
	return true
}

// updateNode tells the node to fetch the panel's version, check its SHA-256 and restart. It
// holds the slot from updateSlot and frees it when done.
func (m *nodeManager) updateNode(r *remoteNode, arch, from string) error {
	r.mu.Lock()
	r.updating, r.updTry = true, time.Now()
	c, name := r.client, r.name
	r.mu.Unlock()
	defer func() {
		r.mu.Lock()
		r.updating = false
		r.mu.Unlock()
		m.updMu.Lock()
		m.updRunning, m.updLast = false, time.Now()
		m.updMu.Unlock()
	}()
	if arch == "" {
		arch = runtime.GOARCH
	}
	ctx, cancel := context.WithTimeout(context.Background(), 10*time.Minute)
	defer cancel()
	err := errors.New("node is not connected")
	if c != nil {
		var sum string
		if sum, err = binarySum(ctx, arch); err == nil {
			err = m.pushOrFetch(ctx, c, arch, sum)
		}
	}
	msg := ""
	if err != nil {
		msg = err.Error()
	}
	r.mu.Lock()
	r.updErr = msg
	r.mu.Unlock()
	details := name + ", " + from + " to " + versionString()
	if err != nil {
		m.p.Log.Warn("node update failed", "comp", "node:"+name, "err", err)
		m.p.DB.Audit(store.AuditEntry{Kind: "node", Event: "Node update failed", Details: details + ": " + msg, Result: "failed"})
		return err
	}
	m.p.Log.Info("node updated", "comp", "node:"+name, "version", versionString())
	m.p.DB.Audit(store.AuditEntry{Kind: "node", Event: "Node updated", Details: details})
	return nil
}

// pushOrFetch updates a node. When the node runs the panel's own CPU type, the control channel
// is the way to reach it: the panel sends the binary it already runs and the node takes it,
// so a node whose route back to the panel is cut (the USA server the Iran entry cannot reach
// directly) still updates. A node of another CPU type, or one that cannot take the push, gets
// the fetch path it has always used.
func (m *nodeManager) pushOrFetch(ctx context.Context, c *node.Client, arch, sum string) error {
	var pushErr error
	if arch == runtime.GOARCH {
		exe, err := os.Executable()
		if err == nil {
			f, err := os.Open(exe)
			if err == nil {
				err = c.PushBinary(ctx, f, sum)
				f.Close()
				if err == nil {
					return nil
				}
				pushErr = err
			}
		}
	}
	err := c.Update(ctx, m.p.web.baseURL(nil)+"dl/dns-ui-linux-"+arch, sum)
	if err != nil && pushErr != nil {
		return fmt.Errorf("push: %v; fetch: %w", pushErr, err)
	}
	return err
}

// dockerImage reports whether this panel runs in the Docker image.
func dockerImage() bool { return version.Docker() }
