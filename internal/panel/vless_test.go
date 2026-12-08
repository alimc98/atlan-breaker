package panel

import (
	"encoding/json"
	"strings"
	"testing"
)

func TestXrayClientReality(t *testing.T) {
	link := "vless://11111111-2222-3333-4444-555555555555@198.51.100.9:8443?type=tcp&security=reality&pbk=PUBKEYabc&fp=chrome&sni=www.example.com&sid=ab12&spx=%2F&flow=xtls-rprx-vision#relay"
	out, err := xrayClient(link, 1080)
	if err != nil {
		t.Fatal(err)
	}
	var cfg struct {
		Inbounds  []map[string]any `json:"inbounds"`
		Outbounds []map[string]any `json:"outbounds"`
	}
	if err := json.Unmarshal([]byte(out), &cfg); err != nil {
		t.Fatal(err)
	}
	if len(cfg.Inbounds) != 1 || cfg.Inbounds[0]["port"].(float64) != 1080 {
		t.Fatalf("socks inbound: %v", cfg.Inbounds)
	}
	ob := cfg.Outbounds[0]
	ss := ob["streamSettings"].(map[string]any)
	if ss["security"] != "reality" || ss["network"] != "tcp" {
		t.Fatalf("stream: %v", ss)
	}
	rs := ss["realitySettings"].(map[string]any)
	if rs["publicKey"] != "PUBKEYabc" || rs["shortId"] != "ab12" || rs["serverName"] != "www.example.com" || rs["fingerprint"] != "chrome" {
		t.Fatalf("reality: %v", rs)
	}
	users := ob["settings"].(map[string]any)["vnext"].([]any)[0].(map[string]any)["users"].([]any)
	if u := users[0].(map[string]any); u["id"] == "" || u["flow"] != "xtls-rprx-vision" || u["encryption"] != "none" {
		t.Fatalf("user: %v", u)
	}
}

func TestXrayClientWS(t *testing.T) {
	link := "vless://u-1@203.0.113.7:443?type=ws&security=tls&path=%2Fws&host=cdn.example.com&sni=cdn.example.com&alpn=h2%2Chttp%2F1.1"
	out, err := xrayClient(link, 1081)
	if err != nil {
		t.Fatal(err)
	}
	var cfg struct {
		Outbounds []map[string]any `json:"outbounds"`
	}
	if err := json.Unmarshal([]byte(out), &cfg); err != nil {
		t.Fatal(err)
	}
	ss := cfg.Outbounds[0]["streamSettings"].(map[string]any)
	if ss["security"] != "tls" || ss["network"] != "ws" {
		t.Fatalf("stream: %v", ss)
	}
	ws := ss["wsSettings"].(map[string]any)
	if ws["path"] != "/ws" || ws["headers"].(map[string]any)["Host"] != "cdn.example.com" {
		t.Fatalf("ws: %v", ws)
	}
	ts := ss["tlsSettings"].(map[string]any)
	if alpn, ok := ts["alpn"].([]any); !ok || len(alpn) != 2 {
		t.Fatalf("alpn: %v", ts["alpn"])
	}
}

func TestXrayClientRejects(t *testing.T) {
	bad := []string{
		"https://example.com",
		"vless://host:443",
		"vless://id@host",
		"vless://id@host:443?security=reality",
	}
	for _, l := range bad {
		if _, err := xrayClient(l, 1080); err == nil {
			t.Errorf("%q was accepted", l)
		} else if !strings.Contains(err.Error(), "") {
			t.Fatal(err)
		}
	}
}
