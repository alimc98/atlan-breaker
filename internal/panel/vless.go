package panel

import (
	"encoding/json"
	"errors"
	"net/url"
	"strconv"
	"strings"
)

// xrayClient builds an xray client config from a VLESS share link: a local SOCKS inbound on
// 127.0.0.1:socksPort and one VLESS outbound with the link's transport and TLS settings
// (tcp/ws/grpc/httpupgrade, plain/tls/reality).
func xrayClient(link string, socksPort int) (string, error) {
	u, err := url.Parse(strings.TrimSpace(link))
	if err != nil || u.Scheme != "vless" {
		return "", errors.New("it must be a vless:// link")
	}
	uuid := ""
	if u.User != nil {
		uuid = u.User.Username()
	}
	if uuid == "" {
		return "", errors.New("the link has no user id")
	}
	host := u.Hostname()
	port := u.Port()
	if host == "" || port == "" {
		return "", errors.New("the link has no server address")
	}
	if _, err := strconv.Atoi(port); err != nil {
		return "", errors.New("the link's port is not a number")
	}
	q := u.Query()
	network := q.Get("type")
	if network == "" {
		network = "tcp"
	}
	security := q.Get("security")
	if security == "" {
		security = "none"
	}
	flow := q.Get("flow")
	if network != "tcp" || security == "none" {
		flow = ""
	}
	sni := q.Get("sni")
	hostHdr := q.Get("host")
	if sni == "" {
		sni = hostHdr
	}
	fp := q.Get("fp")
	path := q.Get("path")
	if path == "" {
		path = "/"
	}
	user := map[string]any{"id": uuid, "encryption": "none"}
	if flow != "" {
		user["flow"] = flow
	}
	ss := map[string]any{"network": network, "security": security}
	switch security {
	case "reality":
		pbk := q.Get("pbk")
		if pbk == "" {
			return "", errors.New("a reality link needs pbk (its public key)")
		}
		rs := map[string]any{"serverName": sni, "publicKey": pbk}
		if fp != "" {
			rs["fingerprint"] = fp
		}
		if sid := q.Get("sid"); sid != "" {
			rs["shortId"] = sid
		}
		if spx := q.Get("spx"); spx != "" {
			rs["spiderX"] = spx
		}
		ss["realitySettings"] = rs
	case "tls":
		ts := map[string]any{}
		if sni != "" {
			ts["serverName"] = sni
		}
		if fp != "" {
			ts["fingerprint"] = fp
		}
		if alpn := q.Get("alpn"); alpn != "" {
			ts["alpn"] = strings.Split(alpn, ",")
		}
		if q.Get("allowInsecure") == "1" || strings.EqualFold(q.Get("allowInsecure"), "true") {
			ts["allowInsecure"] = true
		}
		ss["tlsSettings"] = ts
	}
	switch network {
	case "ws":
		ws := map[string]any{"path": path}
		if hostHdr != "" {
			ws["headers"] = map[string]string{"Host": hostHdr}
		}
		ss["wsSettings"] = ws
	case "grpc":
		sn := q.Get("serviceName")
		if sn == "" {
			sn = path
		}
		ss["grpcSettings"] = map[string]any{"serviceName": sn}
	case "httpupgrade":
		hu := map[string]any{"path": path}
		if hostHdr != "" {
			hu["host"] = hostHdr
		}
		ss["httpupgradeSettings"] = hu
	case "h2", "http":
		hs := map[string]any{"path": path}
		if hostHdr != "" {
			hs["host"] = []string{hostHdr}
		}
		ss["httpSettings"] = hs
	}
	cfg := map[string]any{
		"log": map[string]any{"loglevel": "warning"},
		"inbounds": []any{map[string]any{
			"tag": "socks-in", "listen": "127.0.0.1", "port": socksPort, "protocol": "socks",
			"settings": map[string]any{"auth": "noauth", "udp": true},
		}},
		"outbounds": []any{map[string]any{
			"tag": "proxy", "protocol": "vless",
			"settings":       map[string]any{"vnext": []any{map[string]any{"address": host, "port": atoiOr(port), "users": []any{user}}}},
			"streamSettings": ss,
		}},
	}
	b, err := json.MarshalIndent(cfg, "", " ")
	if err != nil {
		return "", err
	}
	return string(b), nil
}

func atoiOr(s string) int {
	n, _ := strconv.Atoi(s)
	return n
}
