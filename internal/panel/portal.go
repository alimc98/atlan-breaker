package panel

import (
	"fmt"
	"html"
	"net/http"
	"net/netip"
	"strings"
	"time"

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
		page(rw, "به‌روزرسانی نشد", err.Error(), "", "")
		return
	}
	page(rw, "IP ثبت شد", fmt.Sprintf("آدرس فعلی شما %s برای %s ثبت شد.", ip, c.Name), "", "")
}

// portalIP handles the "announce my IP" button of the portal page.
func (w *webServer) portalIP(rw http.ResponseWriter, r *http.Request, token string) {
	_, _, err := w.announce(r, token)
	if err != nil {
		rw.Header().Set("Content-Type", "text/html; charset=utf-8")
		rw.WriteHeader(errCode(err))
		page(rw, "به‌روزرسانی نشد", err.Error(), link("بازگشت", "/my/"+token), "")
		return
	}
	http.Redirect(rw, r, "/my/"+token+"?saved=1", http.StatusFound)
}

// portal is the client account page: a profile header, the subscription state, usage, the DNS
// request quota, the connection guide and the last activity of this client.
func (w *webServer) portal(rw http.ResponseWriter, r *http.Request, token string) {
	c, err := w.p.DB.ClientByDDNS(token)
	if err != nil {
		rw.Header().Set("Content-Type", "text/html; charset=utf-8")
		rw.WriteHeader(404)
		page(rw, "پیدا نشد", "این لینک معتبر نیست.", "", "")
		return
	}
	gen := config.LoadGeneral(w.p.DB)
	name := html.EscapeString(c.Name)
	state := "اشتراک فعال"
	stateCls := "on"
	if clientBlocked(c) {
		state = "غیرفعال یا تمام‌شده"
		stateCls = "off"
	}
	expires := "بدون پایان"
	if c.Expires != "" {
		expires = html.EscapeString(c.Expires)
	}
	started := "ثبت‌نشده"
	if c.Created > 0 {
		started = time.Unix(c.Created, 0).Format("2006/01/02")
	}

	usedPct := 0
	left := "بدون محدودیت"
	if c.LimitGB > 0 {
		usedPct = int(float64(c.UsedBytes) / (c.LimitGB * 1024 * 1024 * 1024) * 100)
		if usedPct > 100 {
			usedPct = 100
		}
		rem := c.LimitGB*1024*1024*1024 - float64(c.UsedBytes)
		if rem < 0 {
			rem = 0
		}
		left = humanBytes(int64(rem))
	}

	reqPct := 0
	reqLine := "بدون محدودیت"
	reqLeft := ""
	if c.DailyReq > 0 {
		reqLine = fmt.Sprintf("%d درخواست در روز", c.DailyReq)
		if c.ReqDay == today() {
			reqPct = int(float64(c.UsedReq) / float64(c.DailyReq) * 100)
			if reqPct > 100 {
				reqPct = 100
			}
			reqLeft = fmt.Sprintf("%d درخواست امروز، %d باقی‌مانده", c.UsedReq, max64(c.DailyReq-c.UsedReq, 0))
		} else {
			reqLeft = fmt.Sprintf("امروز هنوز درخواستی ثبت نشده (%d مجاز)", c.DailyReq)
		}
	} else if c.UsedReq > 0 && c.ReqDay == today() {
		reqLeft = fmt.Sprintf("%d درخواست امروز", c.UsedReq)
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

	nav := `<a href="#sub">وضعیت اشتراک</a><a href="#use">آمار مصرف</a><a href="#req">سهمیه درخواست</a><a href="#guide">راهنمای اتصال</a><a href="#act">آخرین فعالیت‌ها</a>`
	body := fmt.Sprintf(`
<div class="banner"></div>
<div class="hero">
  <div class="avatar">%s</div>
  <div>
    <div class="name">%s</div>
    <p class="muted mono">%s</p>
    <p class="muted">کاربر از %s</p>
  </div>
</div>
%s
<div class="grid">
  <section class="panel" id="sub">
    <h2>وضعیت اشتراک</h2>
    <p class="status %s">%s</p>
    <p class="muted">انقضا: %s</p>
  </section>
  <section class="panel" id="use">
    <h2>آمار مصرف</h2>
    <div class="bar"><span style="width:%d%%"></span></div>
    <p class="muted">%d٪ از سهمیه ماهانه</p>
    <table>
      <tr><td>دانلود</td><td class="mono">%s</td></tr>
      <tr><td>آپلود</td><td class="mono">%s</td></tr>
      <tr><td>باقی‌مانده</td><td class="mono">%s</td></tr>
    </table>
  </section>
  <section class="panel" id="req">
    <h2>سهمیه درخواست DNS</h2>
    <div class="bar"><span style="width:%d%%"></span></div>
    <p class="muted">%s</p>
    <p class="muted">%s</p>
  </section>
  <section class="panel" id="ip">
    <h2>آدرس فعلی و DNS</h2>
    <table>
      <tr><td>IP ثبت‌شده</td><td class="mono">%s</td></tr>
      <tr><td>DNS پیشنهادی</td><td class="mono">%s</td></tr>
    </table>
    <form method="post" action="/my/%s/ip">
      <button type="submit">اعلام IP فعلی من</button>
    </form>
    <p class="muted">لینک مستقیم به‌روزرسانی: <span class="mono">%s/ddns/%s</span></p>
  </section>
  <section class="panel wide" id="guide">
    <h2>راهنمای اتصال</h2>
    %s
  </section>
  <section class="panel wide" id="act">
    <h2>آخرین فعالیت‌ها</h2>
    %s
  </section>
</div>`, html.EscapeString(initial(c.Name)), name, html.EscapeString(c.Name), started, saved,
		stateCls, state, expires, usedPct, usedPct,
		humanBytes(c.DownBytes), humanBytes(c.UpBytes), left,
		reqPct, reqLine, reqLeft,
		ip, html.EscapeString(dns), html.EscapeString(token),
		html.EscapeString(strings.TrimSuffix(gen.PortalBase, "/")), html.EscapeString(token),
		connectionGuide(w.p.DB, dns, w.p.Cert() != nil),
		recentActivity(w.p.DB, c))
	page(rw, "حساب کاربری", "", body, nav)
}

func max64(a, b int64) int64 {
	if a > b {
		return a
	}
	return b
}

// recentActivity lists the audit lines that concern this client by name. It is the client's own
// name only: other clients' events never appear here.
func recentActivity(db *store.DB, c *store.Client) string {
	rows, err := db.R.Query(`SELECT ts,event,details,result FROM audit WHERE details LIKE ? ORDER BY id DESC LIMIT 10`, "%"+c.Name+"%")
	if err != nil {
		return `<p class="muted">فعالیتی ثبت نشده است.</p>`
	}
	defer rows.Close()
	var b strings.Builder
	b.WriteString(`<ul class="acts">`)
	n := 0
	for rows.Next() {
		var ts int64
		var event, details, result string
		if rows.Scan(&ts, &event, &details, &result) != nil {
			continue
		}
		n++
		when := time.Unix(ts, 0).Format("2006/01/02 15:04")
		b.WriteString(fmt.Sprintf(`<li><span class="dot"></span><div><div>%s</div><div class="muted mono">%s</div></div></li>`,
			html.EscapeString(event), html.EscapeString(when)))
	}
	rows.Close()
	if n == 0 {
		return `<p class="muted">فعالیتی ثبت نشده است.</p>`
	}
	b.WriteString(`</ul>`)
	return b.String()
}

// connectionGuide tells the client what to put in its device. dns is the panel's public IP. The
// Android Private DNS host and the DoH URL are shown only when the listener is on and can work:
// Private DNS needs DoT on port 853 with a host name (not an IP) and a valid certificate, and DoH
// needs https.
func connectionGuide(db *store.DB, dns string, https bool) string {
	var b strings.Builder
	if dns == "" {
		b.WriteString(`<p class="muted">آدرس DNS هنوز تنظیم نشده است. با پشتیبانی تماس بگیرید.</p>`)
		return b.String()
	}
	b.WriteString(`<p>روی دستگاه، سرور DNS را این آدرس قرار دهید:</p>`)
	b.WriteString(`<p class="mono">` + html.EscapeString(dns) + `</p>`)
	b.WriteString(`<p class="muted">ویندوز: تنظیمات شبکه ← ویرایش DNS ← دستی ← آدرس بالا.</p>`)

	gen := config.LoadGeneral(db)
	host := strings.TrimSpace(gen.Domain)
	if host == "" {
		host = dns
	}
	var dot, doh *config.Listener
	dnsCfg := config.LoadDNS(db)
	for i := range dnsCfg.Listeners {
		l := &dnsCfg.Listeners[i]
		if !l.Enabled {
			continue
		}
		switch l.Proto {
		case "dot":
			dot = l
		case "doh":
			doh = l
		}
	}

	if dot != nil && https && dot.Port == 853 && isHostName(host) {
		b.WriteString(`<p class="muted">اندروید: تنظیمات ← شبکه ← DNS خصوصی ← نام میزبان زیر را وارد کنید.</p>`)
		b.WriteString(`<p class="mono">` + html.EscapeString(host) + `</p>`)
	}
	if doh != nil && https {
		port := doh.Port
		if port == 0 {
			port = gen.Port
			if gen.PublicPort > 0 {
				port = gen.PublicPort
			}
		}
		u := "https://" + host
		if port != 443 {
			u += fmt.Sprintf(":%d", port)
		}
		u += dohPath(doh)
		b.WriteString(`<p class="muted">مرورگرها و برنامه‌های سازگار با DoH: آدرس زیر را وارد کنید.</p>`)
		b.WriteString(`<p class="mono">` + html.EscapeString(u) + `</p>`)
	}
	return b.String()
}

// isHostName reports whether s is a DNS name rather than an IP address.
func isHostName(s string) bool {
	if s == "" || !strings.Contains(s, ".") {
		return false
	}
	_, err := netip.ParseAddr(s)
	return err != nil
}

// initial returns the first letter of a name for the avatar, or "?" when it is empty.
func initial(name string) string {
	for _, r := range name {
		return strings.ToUpper(string(r))
	}
	return "?"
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
	w.p.DB.Audit(store.AuditEntry{Kind: "change", Event: "اعلام IP", Details: "کاربر " + c.Name + " آدرس " + ip.String() + " را ثبت کرد"})
	return nil
}

// page renders a standalone page. body is trusted markup built above; every value inside it is
// escaped where it is put in. nav, when not empty, is the account page's sidebar.
func page(rw http.ResponseWriter, title, msg, body, nav string) {
	rw.Header().Set("Content-Security-Policy", "default-src 'none'; style-src 'unsafe-inline'; form-action 'self'; frame-ancestors 'none'")
	rw.Header().Set("X-Content-Type-Options", "nosniff")
	const css = `*{box-sizing:border-box}
body{font-family:system-ui,Tahoma,sans-serif;background:radial-gradient(1200px 600px at 80% -10%,#14324a 0%,#0b0e13 45%,#07090c 100%);color:#e7e9ee;margin:0;min-height:100vh}
.wrap{max-width:1080px;margin:0 auto;padding:28px 20px 48px}
.brand{display:flex;align-items:center;gap:10px;margin-bottom:22px}
.brand b{font-size:18px;letter-spacing:1px}
.brand .ring{width:26px;height:26px;border-radius:50%;border:2px solid #2dd4ee;box-shadow:0 0 14px #2dd4ee88}
.banner{height:150px;border-radius:18px;background:linear-gradient(120deg,#0b2a3d,#123d57 45%,#0a1a26),radial-gradient(400px 160px at 70% 30%,#2dd4ee44,transparent 70%);box-shadow:inset 0 -40px 80px #0008,0 10px 40px #0006;margin-bottom:-46px;border:1px solid #17394d}
.hero{display:flex;gap:16px;align-items:flex-end;padding:0 8px;margin-bottom:18px}
.avatar{width:76px;height:76px;border-radius:50%;background:#0d2434;color:#2dd4ee;display:flex;align-items:center;justify-content:center;font-size:30px;font-weight:700;border:2px solid #2dd4ee;box-shadow:0 0 20px #2dd4ee55;flex:none}
.name{font-size:22px;font-weight:700;margin:0 0 4px}
.muted{color:#9aa3b2;font-size:13px;margin:4px 0}
.ok{color:#4ade80;font-size:13px}
.grid{display:grid;grid-template-columns:1fr 1fr;gap:16px}
.panel{background:#0f151c;border:1px solid #1c2b38;border-radius:16px;padding:20px}
.panel.wide{grid-column:1/-1}
.panel h2{font-size:15px;margin:0 0 12px;color:#cfe7f4;font-weight:600}
table{width:100%;border-collapse:collapse;margin:10px 0}td{padding:9px 0;border-bottom:1px solid #16222c;font-size:14px}
td:first-child{color:#9aa3b2;width:42%}
.mono{font-family:ui-monospace,monospace;direction:ltr;unicode-bidi:embed}
button{width:100%;padding:12px;border:0;border-radius:10px;background:#13a3bd;color:#04141a;font-size:15px;font-weight:700;cursor:pointer}
button:hover{background:#2dd4ee}
a{color:#2dd4ee;text-decoration:none}
.status{font-size:20px;font-weight:700;color:#4ade80;margin:0 0 6px}
.status.off{color:#f87171}
.bar{height:8px;background:#16222c;border-radius:6px;overflow:hidden;margin:10px 0 6px}
.bar span{display:block;height:100%;background:linear-gradient(90deg,#2dd4ee,#13a3bd)}
.side{display:flex;gap:8px;flex-wrap:wrap;margin:0 0 16px}
.side a{background:#0f151c;border:1px solid #1c2b38;border-radius:999px;padding:7px 14px;font-size:13px;color:#9aa3b2}
.side a:hover{color:#2dd4ee;border-color:#2dd4ee55}
.acts{list-style:none;padding:0;margin:0}
.acts li{display:flex;gap:10px;align-items:center;padding:9px 0;border-bottom:1px solid #16222c;font-size:14px}
.acts .dot{width:8px;height:8px;border-radius:50%;background:#2dd4ee;flex:none}
@media (max-width:640px){.grid{grid-template-columns:1fr}.banner{height:110px;margin-bottom:-38px}}`
	var b strings.Builder
	b.WriteString(`<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>`)
	b.WriteString(html.EscapeString(title))
	b.WriteString(`</title><style>` + css + `</style></head><body><div class="wrap"><div class="brand"><span class="ring"></span><b>ATLAN</b></div>`)
	if nav != "" {
		b.WriteString(`<div class="side">` + nav + `</div>`)
	}
	if msg != "" {
		b.WriteString(`<p class="muted">` + html.EscapeString(msg) + `</p>`)
	}
	b.WriteString(body)
	b.WriteString(`</div></body></html>`)
	rw.Write([]byte(b.String()))
}

func link(text, href string) string {
	return `<p><a href="` + html.EscapeString(href) + `">` + html.EscapeString(text) + `</a></p>`
}
