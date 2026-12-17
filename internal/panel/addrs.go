package panel

import "github.com/Sir-MmD/dns-ui/internal/store"

// clientAddrs are the addresses a client's traffic can come from: the address it last announced
// at its portal or DDNS link, then its fixed addresses and ranges. The DNS policy, the usage
// limits and the overview all use this list, so an announced address is limited like a fixed one.
func clientAddrs(c *store.Client) []string {
	out := make([]string, 0, len(c.IPs)+1)
	if c.DDNSIP != "" {
		out = append(out, c.DDNSIP)
	}
	return append(out, c.IPs...)
}
