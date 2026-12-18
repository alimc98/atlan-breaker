package store

import "testing"

func TestRandomAlnum(t *testing.T) {
	const draws = 10000
	seen := make(map[byte]bool)
	for i := 0; i < draws; i++ {
		s := RandomAlnum(24)
		if len(s) != 24 {
			t.Fatalf("length %d, want 24", len(s))
		}
		for j := 0; j < len(s); j++ {
			c := s[j]
			if !stringContains(set, c) {
				t.Fatalf("draw %d has %q outside the set", i, c)
			}
			seen[c] = true
		}
	}
	for i := 0; i < len(set); i++ {
		if !seen[set[i]] {
			t.Fatalf("character %q never appeared in %d draws", set[i], draws)
		}
	}
}

func stringContains(set string, c byte) bool {
	for i := 0; i < len(set); i++ {
		if set[i] == c {
			return true
		}
	}
	return false
}
