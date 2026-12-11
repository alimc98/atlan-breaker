package panel

import (
	"crypto/tls"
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

	reg := registeredIPs(c)
	ip := "هنوز ثبت نشده"
	if len(reg) > 0 {
		ip = html.EscapeString(strings.Join(reg, " · "))
	}
	// The page knows the address this visit comes from. When it is not one of the addresses
	// the panel has for the client, the client can see that and announce the new one.
	visitor := clientIP(r)
	// A loopback or private address is the proxy or the server itself, not the client.
	if visitor.IsValid() && (!visitor.IsGlobalUnicast() || visitor.IsPrivate()) {
		visitor = netip.Addr{}
	}
	visitorTxt := "نامعلوم"
	if visitor.IsValid() {
		visitorTxt = visitor.String()
	}
	ipNote := ""
	if visitor.IsValid() && !ipKnown(c, visitor) {
		if len(reg) == 0 {
			ipNote = fmt.Sprintf(`<div class="note-warn">هنوز آی‌پی‌ای برای شما در پنل ثبت نشده است. آی‌پی فعلی شما <span class="mono">%s</span> است. اگر DNS کار نمی‌کند، دکمه زیر را بزنید تا ثبت شود.</div>`, visitor)
		} else {
			ipNote = fmt.Sprintf(`<div class="note-warn">آی‌پی شما عوض شده است. آی‌پی فعلی <span class="mono">%s</span> با آی‌پی ثبت‌شده در پنل (<span class="mono">%s</span>) یکی نیست. اگر DNS کار نمی‌کند، دکمه زیر را بزنید.</div>`, visitor, html.EscapeString(strings.Join(reg, " · ")))
		}
	}
	dns := ""
	if n, err := w.p.DB.LocalNode(); err == nil && n.Addr != "" {
		dns = n.Addr
	}
	saved := ""
	if r.URL.Query().Get("saved") == "1" {
		saved = "آدرس فعلی شما ثبت شد."
	}

	nav := `<a href="#sub">وضعیت اشتراک</a><a href="#use">مصرف</a><a href="#req">سهمیه درخواست</a><a href="#ip">آدرس و DNS</a><a href="#guide">راهنمای اتصال</a><a href="#act">فعالیت‌ها</a>`
	quota := "بدون محدودیت"
	if c.LimitGB > 0 {
		quota = humanBytes(int64(c.LimitGB * 1024 * 1024 * 1024))
	}
	var b strings.Builder
	b.WriteString(`<div class="cover"><div class="cover-glow"></div></div>`)
	fmt.Fprintf(&b, `<div class="hero">
  <div class="avatar">%s</div>
  <div class="who">
    <h1>%s</h1>
    <div class="meta">
      <span class="chip mono">%s</span>
      <span class="badge %s"><i></i>%s</span>
    </div>
    <p class="muted">عضو از %s</p>
  </div>
</div>`, html.EscapeString(initial(c.Name)), name, html.EscapeString(c.Name), stateCls, state, started)
	if saved != "" {
		b.WriteString(`<div class="note-ok">` + html.EscapeString(saved) + `</div>`)
	}
	fmt.Fprintf(&b, `<div class="stats">
  <div class="stat">
    <span>مصرف این دوره</span><b>%d%%</b>
    <div class="bar"><span style="width:%d%%"></span></div>
    <i>از %s</i>
  </div>
  <div class="stat"><span>ترافیک باقی‌مانده</span><b class="ok-t">%s</b><i>دانلود %s · آپلود %s</i></div>
  <div class="stat"><span>درخواست DNS امروز</span><b>%d%%</b><div class="bar"><span style="width:%d%%"></span></div><i>%s</i></div>
</div>`, usedPct, usedPct, quota, left, humanBytes(c.DownBytes), humanBytes(c.UpBytes), reqPct, reqPct, html.EscapeString(reqLine))
	fmt.Fprintf(&b, `<div class="grid">
  <section class="panel" id="sub">
    <h2><span class="ico"></span>وضعیت اشتراک</h2>
    <p class="status %s">%s</p>
    <table>
      <tr><td>تاریخ انقضا</td><td class="mono">%s</td></tr>
      <tr><td>سهمیه کل</td><td class="mono">%s</td></tr>
    </table>
  </section>
  <section class="panel" id="use">
    <h2><span class="ico"></span>آمار مصرف</h2>
    <div class="bar"><span style="width:%d%%"></span></div>
    <p class="muted">%d٪ از سهمیه مصرف شده است.</p>
    <table>
      <tr><td>دانلود</td><td class="mono">%s</td></tr>
      <tr><td>آپلود</td><td class="mono">%s</td></tr>
      <tr><td>باقی‌مانده</td><td class="mono ok-t">%s</td></tr>
    </table>
  </section>
  <section class="panel" id="req">
    <h2><span class="ico"></span>سهمیه درخواست DNS</h2>
    <div class="bar"><span style="width:%d%%"></span></div>
    <p class="muted">%s</p>
    <p class="muted">%s</p>
  </section>
  <section class="panel" id="ip">
    <h2><span class="ico"></span>آدرس فعلی و DNS</h2>
    %s
    <table>
      <tr><td>IP ثبت‌شده در پنل</td><td class="mono">%s</td></tr>
      <tr><td>IP فعلی شما</td><td class="mono">%s</td></tr>
      <tr><td>DNS پیشنهادی</td><td class="mono">%s</td></tr>
    </table>
    <form method="post" action="/my/%s/ip">
      <button type="submit">اعلام IP فعلی من</button>
    </form>
    <p class="muted">لینک مستقیم به‌روزرسانی:</p>
    <p class="mono link-line">%s/ddns/%s</p>
  </section>
  <section class="panel wide" id="guide">
    <h2><span class="ico"></span>راهنمای اتصال</h2>
    <div class="guide">%s</div>
  </section>
  <section class="panel wide" id="act">
    <h2><span class="ico"></span>آخرین فعالیت‌ها</h2>
    %s
  </section>
</div>`, stateCls, state, expires, html.EscapeString(quota),
		usedPct, usedPct, humanBytes(c.DownBytes), humanBytes(c.UpBytes), left,
		reqPct, html.EscapeString(reqLine), html.EscapeString(reqLeft),
		ipNote, ip, visitorTxt, html.EscapeString(dns), html.EscapeString(token),
		html.EscapeString(strings.TrimSuffix(gen.PortalBase, "/")), html.EscapeString(token),
		connectionGuide(w.p.DB, dns, w.p.Cert(), token),
		recentActivity(w.p.DB, c))
	page(rw, "حساب کاربری", "", b.String(), nav)
}

// registeredIPs lists the addresses the panel has for a client: its static addresses or ranges,
// then the address it announced.
func registeredIPs(c *store.Client) []string {
	out := append([]string(nil), c.IPs...)
	if c.DDNSIP != "" {
		out = append(out, c.DDNSIP)
	}
	return out
}

// ipKnown reports whether ip is one of the client's registered addresses, or inside one of its
// registered ranges.
func ipKnown(c *store.Client, ip netip.Addr) bool {
	for _, s := range registeredIPs(c) {
		if p, err := netip.ParsePrefix(s); err == nil {
			if p.Contains(ip) {
				return true
			}
			continue
		}
		if a, err := netip.ParseAddr(s); err == nil && a.Unmap() == ip {
			return true
		}
	}
	return false
}

// guideHost picks the host the connection guide shows. Android Private DNS and the DoH URL need
// a certificate for that name, so the panel's own domain is used only when its certificate
// covers it; otherwise the certificate's first name is used.
func guideHost(host string, cert *tls.Certificate) string {
	x := leaf(cert)
	if x == nil || host == "" {
		return host
	}
	if x.VerifyHostname(host) == nil {
		return host
	}
	var fallback string
	suffix := ""
	if parts := strings.Split(host, "."); len(parts) >= 2 {
		suffix = strings.Join(parts[len(parts)-2:], ".")
	}
	for _, n := range x.DNSNames {
		if strings.Contains(n, "*") {
			continue
		}
		if fallback == "" {
			fallback = n
		}
		if suffix != "" && strings.HasSuffix(n, "."+suffix) {
			return n
		}
	}
	if fallback != "" {
		return fallback
	}
	if len(x.IPAddresses) > 0 {
		return x.IPAddresses[0].String()
	}
	return host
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
func connectionGuide(db *store.DB, dns string, cert *tls.Certificate, token string) string {
	var b strings.Builder
	if dns == "" {
		b.WriteString(`<p class="muted">آدرس DNS هنوز تنظیم نشده است. با پشتیبانی تماس بگیرید.</p>`)
		return b.String()
	}
	gen := config.LoadGeneral(db)
	host := strings.TrimSpace(gen.Domain)
	if host == "" {
		host = dns
	}
	host = guideHost(host, cert)

	copyBtn := func(label, value string) string {
		return fmt.Sprintf(`<button type="button" class="copy-btn" data-copy="%s">%s</button>`, html.EscapeString(value), html.EscapeString(label))
	}
	copyVal := func(tag, value string) string {
		v := html.EscapeString(value)
		return `<div class="copy-row"><span class="` + tag + ` mono">` + v + `</span>` + copyBtn("کپی", value) + `</div>`
	}

	b.WriteString(`<h3>۱) آدرس DNS سرور</h3>`)
	b.WriteString(copyVal("mono", dns))
	b.WriteString(`<p class="muted">اگر دستگاه شما فقط یک آدرس DNS ساده می‌خواهد، همین را بگذارید.</p>`)
	b.WriteString(`<div class="note-ok">قبل از تنظیم، دکمه زیر را بزنید. اگر تست موفق بود، IP شما در پنل شناخته می‌شود.</div><form method="post" action="/my/` + html.EscapeString(token) + `/ip"><button type="submit" class="test-btn">تست و ثبت IP فعلی</button></form>`)

	https := cert != nil
	dnsCfg := config.LoadDNS(db)
	var dot, doh *config.Listener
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
		b.WriteString(`<h4>اندروید — DNS خصوصی</h4>`)
		b.WriteString(`<ol class="steps"><li>تنظیمات را باز کنید.</li><li>«شبکه و اینترنت» ← «DNS خصوصی».</li><li>«نام میزبان ارائه‌دهنده DNS خصوصی» را انتخاب کنید.</li><li>نام زیر را دقیقاً بنویسید و ذخیره کنید.</li></ol>`)
		b.WriteString(copyVal("mono", host))
		if gen.Domain != "" && host != gen.Domain {
			b.WriteString(`<p class="muted">این نام از گواهی پنل گرفته شده است، چون گواهی نام ` + html.EscapeString(gen.Domain) + ` را پوشش نمی‌دهد. اندروید گواهی را با همین نام بررسی می‌کند.</p>`)
		}
		b.WriteString(`<p class="muted">اگر هشدار «DNS کار نمی‌کند» آمد، اول مطمئن شوید نام دقیقاً همین است و یک فاصله یا نقطه اضافه ندارد.</p>`)
	}

	b.WriteString(`<h4>آیفون</h4>`)
	b.WriteString(`<ol class="steps"><li>تنظیمات ← Wi-Fi ← شبکه فعلی ← پیکربندی DNS.</li><li>«دستی» را بزنید و آدرس DNS بالا را اضافه کنید.</li><li>شبکه‌های دیگر را با همان روش تنظیم کنید.</li></ol>`)
	b.WriteString(`<h4>ویندوز — روش ساده</h4>`)
	b.WriteString(`<ol class="steps"><li>تنظیمات ← شبکه و اینترنت ← ویرایش DNS.</li><li>آدرس بالا را بگذارید و ذخیره کنید.</li></ol>`)

	dohURL := ""
	if doh != nil && https {
		port := doh.Port
		if port == 0 {
			port = gen.Port
			if gen.PublicPort > 0 {
				port = gen.PublicPort
			}
		}
		dohURL = "https://" + host
		if port != 443 {
			dohURL += fmt.Sprintf(":%d", port)
		}
		dohURL += dohPath(doh)
		b.WriteString(`<h4>مرورگر یا برنامه سازگار با DoH</h4>`)
		b.WriteString(`<ol class="steps"><li>آدرس زیر را در بخش DNS امن همان مرورگر یا برنامه بگذارید.</li></ol>`)
		b.WriteString(copyVal("mono", dohURL))
	}
	if dohURL != "" {
		b.WriteString(`<h4>ویندوز — روش پیشرفته با YogaDNS</h4>`)
		b.WriteString(`<p class="muted">YogaDNS یک برنامه آماده ویندوز است. در تنظیمات آن یک سرور جدید با نوع «DNS over HTTPS» بسازید و نشانی زیر را بدهید:</p>`)
		b.WriteString(copyVal("mono", dohURL))
		b.WriteString(`<p class="muted">نسخه رایگان YogaDNS برای یک سرور کافی است. نیازی به تغییر تنظیمات ویندوز نیست. <a href="https://yogadns.com/download" target="_blank" rel="noreferrer">دانلود YogaDNS</a></p>`)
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
	rw.Header().Set("Content-Security-Policy", "default-src 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; font-src 'self'; form-action 'self'; frame-ancestors 'none'")
	rw.Header().Set("X-Content-Type-Options", "nosniff")
	const css = `@font-face{font-family:'Vazirmatn';src:url(/assets/fonts/Vazirmatn.woff2) format('woff2');font-weight:100 900;font-style:normal;font-display:swap}
:root{--bg:#070b10;--card:#0f161d;--card2:#131c25;--line:#1d2b38;--line2:#2a4152;--txt:#e8eef4;--dim:#95a5b6;--accent:#2dd4ee;--ok:#34d399;--bad:#f87171;--warn:#fbbf24}
*{box-sizing:border-box}
html{-webkit-text-size-adjust:100%}
body{font-family:'Vazirmatn',system-ui,Tahoma,sans-serif;background:radial-gradient(1200px 600px at 80% -10%,#14324a 0%,#0b0e13 45%,#07090c 100%);color:var(--txt);margin:0;min-height:100vh;line-height:1.6}
.wrap{max-width:1100px;margin:0 auto;padding:22px 18px 54px}
.brand{display:flex;align-items:center;gap:10px;margin-bottom:16px}
.brand b{font-size:16px;letter-spacing:2.5px;color:#cfe7f4}
.brand .ring{width:22px;height:22px;border-radius:50%;border:2px solid var(--accent);box-shadow:0 0 12px #2dd4ee88}
.side{display:flex;gap:8px;margin:0 0 16px;overflow-x:auto;padding-bottom:4px;scrollbar-width:none}
.side::-webkit-scrollbar{display:none}
.side a{flex:none;background:var(--card);border:1px solid var(--line);border-radius:999px;padding:6px 13px;font-size:12.5px;color:var(--dim);white-space:nowrap;transition:color .15s,border-color .15s}
.side a:hover{color:var(--accent);border-color:#2dd4ee55}
.cover{position:relative;height:158px;border-radius:18px;overflow:hidden;border:1px solid #17394d;background:linear-gradient(110deg,#08222f,#0f3b4f 48%,#0a1a26),radial-gradient(420px 170px at 72% 26%,#2dd4ee3d,transparent 70%);box-shadow:inset 0 -50px 90px #0009,0 12px 44px #0006;margin-bottom:-46px}
.cover-glow{position:absolute;inset:auto 0 0 0;height:70%;background:linear-gradient(0deg,#000000aa,transparent)}
.hero{position:relative;display:flex;gap:16px;align-items:flex-end;padding:0 10px;margin-bottom:20px;flex-wrap:wrap}
.avatar{width:78px;height:78px;border-radius:50%;background:#0d2434;color:var(--accent);display:flex;align-items:center;justify-content:center;font-size:30px;font-weight:700;border:2px solid var(--accent);box-shadow:0 0 22px #2dd4ee55;flex:none}
.who{min-width:0;flex:1 1 220px}
.who h1{font-size:22px;font-weight:700;margin:0 0 6px;overflow-wrap:anywhere}
.meta{display:flex;gap:8px;flex-wrap:wrap;align-items:center}
.chip{background:#0b1a24;border:1px solid var(--line2);border-radius:8px;padding:2px 9px;font-size:11.5px;color:var(--dim)}
.badge{display:inline-flex;align-items:center;gap:6px;font-size:12px;font-weight:600;padding:3px 10px;border-radius:999px;background:#0a2a20;color:var(--ok);border:1px solid #15603f}
.badge i{width:7px;height:7px;border-radius:50%;background:var(--ok)}
.badge.off{background:#2a1013;color:var(--bad);border-color:#5c2027}
.badge.off i{background:var(--bad)}
.muted{color:var(--dim);font-size:12.5px;margin:5px 0}
.note-ok{background:#0c2a22;border:1px solid #1a6b4d;color:#8ff0c8;border-radius:12px;padding:10px 14px;font-size:13px;margin:0 0 14px}
.note-warn{background:#2a1d07;border:1px solid #7a5514;color:#ffd58a;border-radius:12px;padding:10px 14px;font-size:13px;margin:0 0 14px}
.stats{display:grid;grid-template-columns:repeat(3,minmax(0,1fr));gap:12px;margin:0 0 14px}
.stat{background:var(--card);border:1px solid var(--line);border-radius:14px;padding:13px 15px;min-width:0}
.stat span{display:block;font-size:11px;letter-spacing:.04em;text-transform:uppercase;color:var(--dim);margin-bottom:4px}
.stat b{font-size:19px;font-weight:700;font-variant-numeric:tabular-nums;overflow-wrap:anywhere}
.stat i{display:block;font-style:normal;font-size:11.5px;color:var(--dim);margin-top:5px;overflow-wrap:anywhere}
.ok-t{color:var(--ok)}
.grid{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:14px}
.panel{background:var(--card);border:1px solid var(--line);border-radius:16px;padding:18px;min-width:0;scroll-margin-top:14px}
.panel.wide{grid-column:1/-1}
.panel h2{display:flex;align-items:center;gap:8px;font-size:14px;margin:0 0 12px;color:#cfe7f4;font-weight:600}
.panel h2 .ico{width:7px;height:7px;border-radius:2px;background:var(--accent);box-shadow:0 0 10px #2dd4ee99;flex:none}
table{width:100%;border-collapse:collapse;margin:8px 0}td{padding:9px 0;border-bottom:1px solid #16222c;font-size:13.5px;vertical-align:top}
tr:last-child td{border-bottom:0}
td:first-child{color:var(--dim);width:40%}
td:last-child{text-align:left;overflow-wrap:anywhere}
.mono{font-family:ui-monospace,SFMono-Regular,Menlo,monospace;direction:ltr;unicode-bidi:embed;overflow-wrap:anywhere}
.link-line{background:#0a121a;border:1px solid var(--line);border-radius:9px;padding:8px 10px;font-size:11.5px;margin:4px 0 0}
button{width:100%;padding:11px;border:0;border-radius:10px;background:#13a3bd;color:#04141a;font-size:14.5px;font-weight:700;cursor:pointer;font-family:inherit;transition:background .15s}
button:hover{background:var(--accent)}
a{color:var(--accent);text-decoration:none}
.status{font-size:19px;font-weight:700;color:var(--ok);margin:0 0 4px}
.status.off{color:var(--bad)}
.bar{height:7px;background:#16222c;border-radius:6px;overflow:hidden;margin:10px 0 6px}
.bar span{display:block;height:100%;border-radius:6px;background:linear-gradient(90deg,var(--accent),#13a3bd)}
.guide p{margin:8px 0;font-size:13.5px}
.guide h3{font-size:14px;margin:14px 0 6px;color:#cfe7f4}
.guide h4{font-size:13px;margin:14px 0 4px;color:#cfe7f4}
.guide .steps{margin:4px 0 8px;padding-right:20px;font-size:13px;color:var(--dim)}
.guide .steps li{margin:2px 0}
.guide .mono{display:inline-block;background:#0a121a;border:1px solid var(--line2);border-radius:9px;padding:7px 11px;font-size:13px;color:#bfeaf5;max-width:100%}
.copy-row{display:flex;gap:8px;align-items:center;margin:6px 0 10px;flex-wrap:wrap}
.copy-btn{width:auto;padding:7px 14px;font-size:12px;border-radius:999px}
.test-btn{width:auto;padding:9px 18px;font-size:13px}
.acts{list-style:none;padding:0;margin:0}
.acts li{display:flex;gap:10px;align-items:flex-start;padding:9px 0;border-bottom:1px solid #16222c;font-size:13.5px}
.acts li:last-child{border-bottom:0}
.acts .dot{width:7px;height:7px;border-radius:50%;background:var(--accent);flex:none;margin-top:7px}
@media (max-width:820px){
  .stats{grid-template-columns:1fr 1fr}
  .stat:first-child{grid-column:1/-1}
}
@media (max-width:700px){
  .wrap{padding:16px 12px 44px}
  .cover{height:116px;margin-bottom:-40px;border-radius:14px}
  .hero{gap:12px;padding:0 4px;margin-bottom:16px}
  .avatar{width:62px;height:62px;font-size:24px}
  .who h1{font-size:19px}
  .stats{grid-template-columns:1fr;gap:10px}
  .grid{grid-template-columns:1fr;gap:12px}
  .panel{padding:15px;border-radius:14px}
  td:first-child{width:44%}
  td{font-size:13px}
}`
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
	b.WriteString(`</div></body></html><script>document.querySelectorAll('[data-copy]').forEach(function(b){b.addEventListener('click',function(){var t=b.getAttribute('data-copy');if(navigator.clipboard&&navigator.clipboard.writeText){navigator.clipboard.writeText(t).then(function(){b.textContent='کپی شد';setTimeout(function(){b.textContent='کپی'},1800);});}else{var ta=document.createElement('textarea');ta.value=t;document.body.appendChild(ta);ta.select();try{document.execCommand('copy');b.textContent='کپی شد';}catch(e){}document.body.removeChild(ta);}});});</script>`)
	rw.Write([]byte(b.String()))
}

func link(text, href string) string {
	return `<p><a href="` + html.EscapeString(href) + `">` + html.EscapeString(text) + `</a></p>`
}
