package panel

import (
	"fmt"
	"html"
	"net/http"
	"net/netip"
	"strings"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

// ddnsUpdate is the link a client opens to announce its current address. It answers a small
// page, so it works from any browser without a session.
func (w *webServer) ddnsUpdate(rw http.ResponseWriter, r *http.Request, token string) {
	c, ip, err := w.announce(r, token)
	rw.Header().Set("Content-Type", "text/html; charset=utf-8")
	rw.Header().Set("Cache-Control", "no-store")
	if err != nil {
		rw.WriteHeader(errCode(err))
		page(rw, "به‌روزرسانی نشد", err.Error(), "")
		return
	}
	page(rw, "IP ثبت شد", fmt.Sprintf("آدرس فعلی شما %s برای %s ثبت شد.", ip, c.Name), "")
}

// portalIP handles the "announce my IP" button of the portal page.
func (w *webServer) portalIP(rw http.ResponseWriter, r *http.Request, token string) {
	_, _, err := w.announce(r, token)
	if err != nil {
		rw.Header().Set("Content-Type", "text/html; charset=utf-8")
		rw.WriteHeader(errCode(err))
		page(rw, "به‌روزرسانی نشد", err.Error(), link("بازگشت", "/my/"+token))
		return
	}
	http.Redirect(rw, r, "/my/"+token+"?saved=1", http.StatusFound)
}

// portal is the client account page: usage, expiry, the address it announced, and a button
// that sets it to the address the request comes from.
func (w *webServer) portal(rw http.ResponseWriter, r *http.Request, token string) {
	c, err := w.p.DB.ClientByDDNS(token)
	if err != nil {
		rw.Header().Set("Content-Type", "text/html; charset=utf-8")
		rw.WriteHeader(404)
		page(rw, "پیدا نشد", "این لینک معتبر نیست.", "")
		return
	}
	gen := config.LoadGeneral(w.p.DB)
	name := html.EscapeString(c.Name)
	state := "فعال"
	if clientBlocked(c) {
		state = "غیرفعال یا تمام‌شده"
	}
	used := humanBytes(c.UsedBytes)
	limit := "بدون محدودیت"
	if c.LimitGB > 0 {
		limit = fmt.Sprintf("%s از %.0f گیگابایت", used, c.LimitGB)
	} else {
		limit = used
	}
	expires := "بدون پایان"
	if c.Expires != "" {
		expires = html.EscapeString(c.Expires)
	}
	ip := "هنوز ثبت نشده"
	if c.DDNSIP != "" {
		ip = html.EscapeString(c.DDNSIP)
	}
	dns := ""
	if n, err := w.p.DB.LocalNode(); err == nil && n.Addr != "" {
		dns = n.Addr
	}
	saved := ""
	if r.URL.Query().Get("saved") == "1" {
		saved = `<p class="ok">آدرس فعلی شما ثبت شد.</p>`
	}
	body := fmt.Sprintf(`
<div class="card">
  <h1>%s</h1>
  <p class="muted">وضعیت: %s</p>
  %s
  <table>
    <tr><td>مصرف</td><td>%s</td></tr>
    <tr><td>انقضا</td><td>%s</td></tr>
    <tr><td>IP ثبت‌شده</td><td class="mono">%s</td></tr>
    <tr><td>DNS پیشنهادی</td><td class="mono">%s</td></tr>
  </table>
  <form method="post" action="/my/%s/ip">
    <button type="submit">اعلام IP فعلی من</button>
  </form>
  <p class="muted">لینک مستقیم به‌روزرسانی: <span class="mono">%s/ddns/%s</span></p>
  <p class="muted">این صفحه را در مرورگر خود باز کنید: آدرس IP شما از همین اتصال خوانده می‌شود.</p>
</div>`, name, state, saved, limit, expires, ip, html.EscapeString(dns), html.EscapeString(token),
		html.EscapeString(strings.TrimSuffix(gen.PortalBase, "/")), html.EscapeString(token))
	page(rw, name+" · حساب کاربری", "", body)
}

type announceError struct {
	msg  string
	code int
}

func (e announceError) Error() string { return e.msg }

func errCode(err error) int {
	if e, ok := err.(announceError); ok {
		return e.code
	}
	return 400
}

// announce stores the request's address as the client's dynamic IP.
func (w *webServer) announce(r *http.Request, token string) (*store.Client, netip.Addr, error) {
	token = strings.TrimSpace(token)
	if len(token) < 8 || len(token) > 64 || strings.ContainsAny(token, "/?#") {
		return nil, netip.Addr{}, announceError{"این لینک معتبر نیست.", 404}
	}
	c, err := w.p.DB.ClientByDDNS(token)
	if err != nil {
		return nil, netip.Addr{}, announceError{"این لینک معتبر نیست.", 404}
	}
	ip := clientIP(r)
	if err := w.announceIP(c, ip); err != nil {
		return nil, netip.Addr{}, err
	}
	return c, ip, nil
}

// announceIP is the real update, kept separate so the client address is always explicit.
func (w *webServer) announceIP(c *store.Client, ip netip.Addr) error {
	ip = ip.Unmap()
	if !ip.IsValid() || !ip.Is4() || !ip.IsGlobalUnicast() || ip.IsPrivate() {
		return announceError{"آدرس شما قابل استفاده نیست.", 400}
	}
	if c.DDNSIP == ip.String() {
		return nil
	}
	others, _ := w.p.DB.Clients()
	for _, o := range others {
		if o.ID == c.ID {
			continue
		}
		for _, s := range o.IPs {
			if s == ip.String() {
				return announceError{"این آدرس برای کاربر دیگری ثبت شده است.", 409}
			}
		}
		if o.DDNSIP == ip.String() {
			// dynamic addresses move between customers; the latest claim wins
			o.DDNSIP = ""
			w.p.DB.SaveClient(o)
		}
	}
	c.DDNSIP = ip.String()
	if err := w.p.DB.SaveClient(c); err != nil {
		return announceError{"ذخیره نشد، دوباره تلاش کنید.", 500}
	}
	w.p.Rebuild()
	w.p.Log.Info("client IP announced", "comp", "panel", "client", c.Name, "ip", ip.String())
	return nil
}

func page(rw http.ResponseWriter, title, msg, body string) {
	rw.Header().Set("Content-Security-Policy", "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; frame-ancestors 'none'")
	rw.Header().Set("X-Content-Type-Options", "nosniff")
	const css = `body{font-family:system-ui,Tahoma,sans-serif;background:#0f1115;color:#e7e9ee;margin:0;display:flex;justify-content:center;padding:32px}
.card{max-width:520px;width:100%;background:#171a21;border:1px solid #262b36;border-radius:14px;padding:24px}
h1{font-size:20px;margin:0 0 8px}.muted{color:#9aa3b2;font-size:13px}.ok{color:#4ade80}
table{width:100%;border-collapse:collapse;margin:16px 0}td{padding:8px 0;border-bottom:1px solid #242a35;font-size:14px}
td:first-child{color:#9aa3b2;width:38%}.mono{font-family:ui-monospace,monospace;direction:ltr;unicode-bidi:embed}
button{width:100%;padding:12px;border:0;border-radius:10px;background:#2f6fe4;color:#fff;font-size:15px;cursor:pointer}
a{color:#7aa7ff}`
	var b strings.Builder
	b.WriteString(`<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>`)
	b.WriteString(html.EscapeString(title))
	b.WriteString(`</title><style>` + css + `</style></head><body><div class="card"><h1>`)
	b.WriteString(html.EscapeString(title))
	b.WriteString(`</h1><p class="muted">`)
	b.WriteString(html.EscapeString(msg))
	b.WriteString(`</p>`)
	b.WriteString(body)
	b.WriteString(`</div></body></html>`)
	rw.Write([]byte(b.String()))
}

func link(text, href string) string {
	return `<p><a href="` + html.EscapeString(href) + `">` + html.EscapeString(text) + `</a></p>`
}
