package engine

import (
	"strings"
	"testing"

	"github.com/Sir-MmD/dns-ui/internal/store"
)

func TestRulesetOneL4Group(t *testing.T) {
	cfg := Config{Groups: []GroupConf{{
		ID: 7, Name: "games", Layer: "L4", Pool: "198.51.100.1",
		Ports: []store.Port{{Proto: "tcp", From: 80}, {Proto: "udp", From: 27000, To: 27100}},
	}}}
	script, groups := ruleset(cfg)
	if !groups[7] || len(groups) != 1 {
		t.Fatalf("groups %v, want only 7", groups)
	}
	for _, want := range []string{
		"map g7 { type ipv4_addr : ipv4_addr; size 262144; flags timeout; timeout 30m; }",
		"ip daddr 198.51.100.1 tcp dport { 80 } ct mark set 0x0d5e0007 dnat ip to ip saddr map @g7",
		"ip daddr 198.51.100.1 udp dport { 27000-27100 } ct mark set 0x0d5e0007 dnat ip to ip saddr map @g7",
	} {
		if !strings.Contains(script, want) {
			t.Errorf("script is missing %q", want)
		}
	}
}

func TestRulesetExcludesGroups(t *testing.T) {
	cfg := Config{Groups: []GroupConf{
		{ID: 1, Name: "no pool", Layer: "L4", Ports: []store.Port{{Proto: "both", From: 80}}},
		{ID: 2, Name: "no ports", Layer: "L4", Pool: "198.51.100.2"},
		{ID: 3, Name: "ipv6 pool", Layer: "L4", Pool: "2001:db8::1", Ports: []store.Port{{Proto: "both", From: 80}}},
		{ID: 4, Name: "l7", Layer: "L7"},
	}}
	script, groups := ruleset(cfg)
	if len(groups) != 0 {
		t.Fatalf("groups %v, want none", groups)
	}
	if strings.Contains(script, "map g") {
		t.Errorf("script has a group map: %q", script)
	}
}

func TestRulesetManyGroups(t *testing.T) {
	cfg := Config{Groups: []GroupConf{
		{ID: 2, Layer: "L4", Pool: "198.51.100.2", Ports: []store.Port{{Proto: "both", From: 80}}},
		{ID: 1, Layer: "L4", Pool: "198.51.100.1", Ports: []store.Port{{Proto: "both", From: 443}}},
		{ID: 9, Layer: "L4", Pool: "198.51.100.9", Ports: []store.Port{{Proto: "both", From: 53}}},
	}}
	script, groups := ruleset(cfg)
	if len(groups) != 3 || !groups[1] || !groups[2] || !groups[9] {
		t.Fatalf("groups %v, want 1, 2 and 9", groups)
	}
	for _, id := range []string{"g1", "g2", "g9"} {
		if !strings.Contains(script, "map "+id+" ") {
			t.Errorf("script is missing map %s", id)
		}
	}
	// the rules appear in config order, each group with its own mark
	if strings.Index(script, "daddr 198.51.100.2") > strings.Index(script, "daddr 198.51.100.1") {
		t.Error("rules are not in config order")
	}
	// one distinct mark per group id (the mark carries the group's id in its low bits)
	for _, mark := range []string{"0x0d5e0001", "0x0d5e0002", "0x0d5e0009"} {
		if !strings.Contains(script, mark) {
			t.Errorf("script is missing mark %s", mark)
		}
	}
}

func TestRulesetThrottle(t *testing.T) {
	cfg := Config{
		Groups: []GroupConf{{ID: 1, Layer: "L4", Pool: "198.51.100.1", Ports: []store.Port{{Proto: "both", From: 80}}}},
		Throttle: []Throttle{
			{CIDR: "198.51.100.0/24", Bps: 1000},
			{CIDR: "2001:db8::/32", Bps: 1000}, // v6 throttles have no nft rule here
			{CIDR: "198.51.100.5", Bps: 0},     // no limit: no rule
		},
	}
	script, _ := ruleset(cfg)
	for _, want := range []string{
		"ct direction original ip saddr 198.51.100.0/24 limit rate over 1000 bytes/second burst 1000 bytes drop",
		"ct direction reply ip daddr 198.51.100.0/24 limit rate over 1000 bytes/second burst 1000 bytes drop",
	} {
		if !strings.Contains(script, want) {
			t.Errorf("script is missing %q", want)
		}
	}
	if strings.Contains(script, "2001:db8") {
		t.Error("a v6 throttle got an nft rule in the ip table")
	}
}

func TestRulesetTableHead(t *testing.T) {
	// delete before create, so an apply never fails on a leftover table
	script, _ := ruleset(Config{})
	head := "table ip dns-ui\ndelete table ip dns-ui\ntable ip dns-ui {\n"
	if !strings.HasPrefix(script, head) {
		t.Errorf("script starts with %q, want the idempotent table head", script[:60])
	}
	if !strings.HasSuffix(script, "\t}\n}\n") {
		t.Errorf("script does not close its chains: %q", script[len(script)-40:])
	}
}
