package panel

import (
	"testing"
	"time"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

func TestClientBlockedByDailyRequests(t *testing.T) {
	today := time.Now().Format("2006-01-02")
	yesterday := time.Now().AddDate(0, 0, -1).Format("2006-01-02")
	cases := []struct {
		name string
		c    store.Client
		want bool
	}{
		{"no cap", store.Client{Enabled: true}, false},
		{"under cap", store.Client{Enabled: true, DailyReq: 1000, UsedReq: 999, ReqDay: today}, false},
		{"at cap", store.Client{Enabled: true, DailyReq: 1000, UsedReq: 1000, ReqDay: today}, true},
		{"over cap yesterday count", store.Client{Enabled: true, DailyReq: 1000, UsedReq: 1000, ReqDay: yesterday}, false},
	}
	for _, tc := range cases {
		if got := clientBlocked(&tc.c); got != tc.want {
			t.Errorf("%s: blocked=%v, want %v", tc.name, got, tc.want)
		}
	}
}
