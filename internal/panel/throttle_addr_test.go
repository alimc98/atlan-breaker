package panel

import (
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

// TestThrottleCoversAnnouncedAddress: a whitelisted client over its data limit is slowed on the
// address it announced at its portal, not only on its fixed addresses.
func TestThrottleCoversAnnouncedAddress(t *testing.T) {
	gen := config.DefaultGeneral()
	gen.Whitelist = true
	s := &snapshot{gen: gen, clients: []*store.Client{
		{ID: 1, Name: "fixed", Enabled: true, IPs: []string{"198.51.100.7"}, LimitGB: 1, SpeedMbps: 5, UsedBytes: 2e9},
		{ID: 2, Name: "announced", Enabled: true, DDNSIP: "203.0.113.9", LimitGB: 1, SpeedMbps: 5, UsedBytes: 2e9},
		{ID: 3, Name: "under", Enabled: true, DDNSIP: "203.0.113.10", LimitGB: 1, SpeedMbps: 5, UsedBytes: 1e6},
	}}
	seen := map[string]bool{}
	for _, th := range (&usageTracker{}).compute(s) {
		seen[th.CIDR] = true
	}
	for _, want := range []string{"198.51.100.7", "203.0.113.9"} {
		if !seen[want] {
			t.Errorf("throttle missing %s: %v", want, seen)
		}
	}
	if seen["203.0.113.10"] {
		t.Errorf("client under its limit must not be throttled")
	}
}
