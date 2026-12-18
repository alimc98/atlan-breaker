package panel

import (
	"crypto/rand"
	"crypto/sha256"
	"crypto/tls"
	"encoding/hex"
	"fmt"
	"html"
	"net/http"
	"net/netip"
	"strings"
	"time"

	"rsc.io/qr"

	"github.com/Sir-MmD/dns-ui/internal/config"
	"github.com/Sir-MmD/dns-ui/internal/store"
)

// Official app downloads shown on the portal page. The Windows build keeps the
// same asset name in every release, so the "latest" link always serves the
// newest file. The Android APK asset carries its version in the name: update
// appAndroidAPK whenever a new Android release is published.
const (
	appReleasesURL = "https://github.com/alimc98/atlan-breaker/releases/latest"
	appWindowsURL  = appReleasesURL + "/download/AtlanBreaker.exe"
	appAndroidAPK  = "atlan-breaker-0.3.0-release.apk"
	appAndroidURL  = appReleasesURL + "/download/" + appAndroidAPK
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
	visitor := visitorAddr(r)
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
	statusMsg := w.statusHTML(c, visitor)
	base := portalBase(r, gen)

	nav := `<a href="#apps">دانلود برنامه‌ها</a><a href="#sub">وضعیت اشتراک</a><a href="#use">مصرف</a><a href="#req">سهمیه درخواست</a><a href="#status">وضعیت اتصال</a><a href="#ip">آدرس و DNS</a><a href="#guide">راهنمای اتصال</a><a href="#act">فعالیت‌ها</a>`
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
	b.WriteString(`<div class="grid">`)
	b.WriteString(appsSection(base, token))
	fmt.Fprintf(&b, `  <section class="panel" id="sub">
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
  <section class="panel" id="status">
    <h2><span class="ico"></span>وضعیت اتصال</h2>
    <p class="muted">%s</p>
    <p><a href="?recheck=1">بررسی دوباره</a></p>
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
		reqPct, html.EscapeString(reqLine), html.EscapeString(reqLeft), statusMsg,
		ipNote, ip, visitorTxt, html.EscapeString(dns), html.EscapeString(token),
		html.EscapeString(base), html.EscapeString(token),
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

// visitorAddr is the address this visit comes from. A loopback or private address is the
// proxy or the server itself, not the client.
func visitorAddr(r *http.Request) netip.Addr {
	v := clientIP(r)
	if v.IsValid() && (!v.IsGlobalUnicast() || v.IsPrivate()) {
		return netip.Addr{}
	}
	return v
}

// statusHTML computes what the panel itself knows about one client's connection: no support
// tickets needed for the obvious cases. It reads only the panel's own state; it never probes
// the internet. The first problem in this order wins, so a real outage is never masked by a
// positive line.
func (w *webServer) statusHTML(c *store.Client, visitor netip.Addr) string {
	if !c.Enabled {
		return "اتصال حساب شما خاموش است"
	}
	if c.Expires != "" {
		if t, err := time.ParseInLocation("2006-01-02", c.Expires, time.Local); err == nil && time.Now().After(t.Add(24*time.Hour)) {
			return "حساب شما منقضی شده است"
		}
	}
	if c.LimitGB > 0 && c.SpeedMbps <= 0 && float64(c.UsedBytes) >= c.LimitGB*1e9 {
		return "سهمیه این دوره تمام شده است"
	}
	if c.DailyReq > 0 && c.ReqDay == today() && c.UsedReq >= c.DailyReq {
		return "سهمیه درخواست امروز تمام شده است"
	}
	reg := registeredIPs(c)
	if visitor.IsValid() && !ipKnown(c, visitor) {
		if len(reg) == 0 {
			return "هنوز IP اعلام نشده"
		}
		return "IP اعلام‌شده با IP فعلی شما یکی نیست — دکمه اعلام را بزنید"
	}
	if len(reg) == 0 {
		return "هنوز IP اعلام نشده"
	}
	if w.p.DNS == nil {
		return "سرور DNS موقتاً خاموش است"
	}
	if running, _, _ := w.p.DNS.Running(); !running {
		return "سرور DNS موقتاً خاموش است"
	}
	if visitor.IsValid() {
		return "IP شما به‌روز است"
	}
	return "همه‌چیز درست به نظر می‌رسد."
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

// portalLikePattern builds a details LIKE pattern that matches one client's
// name and nothing else: % _ and \ in the name cannot widen the match.
func portalLikePattern(name string) string {
	r := strings.NewReplacer(`\`, `\\`, `%`, `\%`, `_`, `\_`)
	return "%" + r.Replace(name) + "%"
}

// recentActivity lists the audit lines that concern this client by name. It is the client's own
// name only: other clients' events never appear here.
func recentActivity(db *store.DB, c *store.Client) string {
	rows, err := db.R.Query(`SELECT ts,event,details,result FROM audit WHERE details LIKE ? ESCAPE '\' ORDER BY id DESC LIMIT 10`, portalLikePattern(c.Name))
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

// portalBase is the address the portal links use: the configured portal base when set,
// otherwise the address this request came in on, so a copied link is always complete.
func portalBase(r *http.Request, gen config.General) string {
	if b := strings.TrimSuffix(strings.TrimSpace(gen.PortalBase), "/"); b != "" {
		return b
	}
	if r == nil || r.Host == "" {
		return ""
	}
	scheme := "http"
	if gen.PublicScheme == "http" || gen.PublicScheme == "https" {
		scheme = gen.PublicScheme
	}
	if r.TLS != nil {
		scheme = "https"
	}
	if p := strings.TrimSpace(r.Header.Get("X-Forwarded-Proto")); p == "http" || p == "https" {
		scheme = p
	}
	return scheme + "://" + r.Host
}

func copyBtn(label, value string) string {
	return fmt.Sprintf(`<button type="button" class="copy-btn" data-copy="%s">%s</button>`, html.EscapeString(value), html.EscapeString(label))
}

func copyVal(tag, value string) string {
	return `<div class="copy-row"><span class="` + tag + ` mono">` + html.EscapeString(value) + `</span>` + copyBtn("کپی", value) + `</div>`
}

// qrSVG returns text as inline SVG QR code markup, empty when the text cannot be encoded.
// The SVG sits in the page body as markup, so the portal pages' strict CSP does not block it.
func qrSVG(text string) string {
	code, err := qr.Encode(text, qr.M)
	if err != nil {
		return ""
	}
	n := code.Size
	var b strings.Builder
	fmt.Fprintf(&b, `<div class="qr"><svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 %d %d" shape-rendering="crispEdges"><rect width="%d" height="%d" fill="#fff"/>`, n, n, n, n)
	for y := 0; y < n; y++ {
		for x := 0; x < n; {
			if !code.Black(x, y) {
				x++
				continue
			}
			// merge horizontal runs of black modules to keep the markup small
			w := 1
			for x+w < n && code.Black(x+w, y) {
				w++
			}
			fmt.Fprintf(&b, `<rect x="%d" y="%d" width="%d" height="1"/>`, x, y, w)
			x += w
		}
	}
	b.WriteString(`</svg></div>`)
	return b.String()
}

// appsSection is the download panel: the official Windows and Android builds, how to connect
// with them, and the client's account link to paste into the app.
func appsSection(base, token string) string {
	account := strings.TrimSuffix(base, "/") + "/my/" + token
	var b strings.Builder
	b.WriteString(`<section class="panel wide" id="apps">
  <h2><span class="ico"></span>دانلود برنامه Atlan Breaker</h2>
  <p class="muted">برنامه رسمی Atlan Breaker را نصب کنید تا DNS دستگاه به‌صورت خودکار تنظیم شود. کافی است «لینک حساب» را در برنامه بچسبانید و اتصال را روشن کنید.</p>
  <div class="apps">
    <div class="app">
      <span class="os">Windows</span>
      <h3>Atlan Breaker برای ویندوز</h3>
      <p class="muted">تک‌فایل و بدون نیاز به نصب پیش‌نیاز؛ برای ویندوز ۱۰ و ۱۱ (۶۴ بیتی).</p>
      <a class="dl-btn" href="` + appWindowsURL + `" target="_blank" rel="noreferrer">دانلود AtlanBreaker.exe</a>
      <ol class="steps"><li>فایل را دانلود و اجرا کنید؛ اگر ویندوز اجازه خواست، دسترسی مدیر را تأیید کنید.</li><li>دکمه «افزودن حساب» را بزنید و «لینک حساب» زیر را بچسبانید.</li><li>دکمه «روشن کردن» را بزنید.</li></ol>
    </div>
    <div class="app">
      <span class="os">Android</span>
      <h3>Atlan Breaker برای اندروید</h3>
      <p class="muted">فایل APK امضاشده؛ برای اندروید ۸ به بالا.</p>
      <a class="dl-btn" href="` + appAndroidURL + `" target="_blank" rel="noreferrer">دانلود فایل APK</a>
      <ol class="steps"><li>فایل APK را دانلود و نصب کنید؛ اگر پیام «نصب برنامه‌های ناشناس» آمد، اجازه دهید.</li><li>برنامه را باز کنید، «افزودن حساب» را بزنید و «لینک حساب» زیر را بچسبانید.</li><li>در تب «اتصال»، اتصال را روشن کنید و درخواست VPN اندروید را بپذیرید.</li></ol>
    </div>
  </div>
  <div class="acct">
    <h3>لینک حساب شما</h3>`)
	b.WriteString(copyVal("mono", account))
	b.WriteString(`<h3>کد QR</h3>`)
	b.WriteString(qrSVG(account))
	b.WriteString(`<p class="muted">با دوربین گوشی بخوانید؛ لینک حساب مستقیم باز می‌شود.</p>`)
	b.WriteString(`<p class="muted">همین لینک را در برنامه بچسبانید؛ کد انتهای لینک هم به‌تنهایی پذیرفته می‌شود. این لینک را در اختیار دیگران نگذارید.</p>
  </div>
  <p class="muted">برنامه نصب نمی‌کنید؟ <a href="#guide">راهنمای تنظیم دستی DNS</a> برای ویندوز، اندروید، مودم و روتر را ببینید.</p>
</section>`)
	return b.String()
}

// guideEndpoints computes the numbers every manual setup needs: the guide's public host, the
// enabled DoT and DoH listeners and the DoH URL when one can work. The connection guide and
// the iOS profile show the same numbers.
func guideEndpoints(db *store.DB, dns string, cert *tls.Certificate) (gen config.General, host string, dot, doh *config.Listener, dohURL string) {
	gen = config.LoadGeneral(db)
	host = strings.TrimSpace(gen.Domain)
	if host == "" {
		host = dns
	}
	host = guideHost(host, cert)
	https := cert != nil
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
	}
	return gen, host, dot, doh, dohURL
}

// connectionGuide tells the client what to put in its device when the app is not used. dns is
// the panel's public IP. The Android Private DNS host and the DoH URL are shown only when the
// listener is on and can work: Private DNS needs DoT on port 853 with a host name (not an IP)
// and a valid certificate, and DoH needs https.
func connectionGuide(db *store.DB, dns string, cert *tls.Certificate, token string) string {
	var b strings.Builder
	if dns == "" {
		b.WriteString(`<p class="muted">آدرس DNS هنوز تنظیم نشده است. با پشتیبانی تماس بگیرید.</p>`)
		return b.String()
	}
	gen, host, dot, _, dohURL := guideEndpoints(db, dns, cert)
	https := cert != nil

	b.WriteString(`<p class="muted">اگر برنامه Atlan Breaker را نصب کرده‌اید، نیازی به این بخش نیست؛ برنامه DNS را خودکار تنظیم می‌کند. برای اتصال بدون برنامه، یکی از روش‌های زیر را انتخاب کنید.</p>`)
	b.WriteString(`<h3>۱) آدرس DNS سرور</h3>`)
	b.WriteString(copyVal("mono", dns))
	b.WriteString(`<p class="muted">اگر دستگاه شما فقط یک آدرس DNS ساده می‌خواهد، همین را بگذارید.</p>`)
	b.WriteString(`<div class="note-ok">قبل از تنظیم دستی، دکمه زیر را بزنید. اگر تست موفق بود، IP شما در پنل شناخته می‌شود و DNS برایتان پاسخ می‌دهد.</div><form method="post" action="/my/` + html.EscapeString(token) + `/ip"><button type="submit" class="test-btn">تست و ثبت IP فعلی</button></form>`)

	b.WriteString(`<h3>۲) تنظیم دستی روی دستگاه‌ها</h3>`)

	b.WriteString(`<h4>ویندوز ۱۰ و ۱۱</h4>`)
	b.WriteString(`<ol class="steps"><li>«تنظیمات» را باز کنید و به «شبکه و اینترنت» بروید.</li><li>روی شبکه متصل (Wi-Fi یا اترنت) بزنید و «ویرایش DNS» را انتخاب کنید.</li><li>«دستی» را انتخاب کنید، IPv4 را روشن کنید و آدرس بالا را در «DNS ترجیحی» بگذارید.</li><li>ذخیره کنید. اگر شبکه دیگری هم دارید، همین کار را برای آن تکرار کنید.</li></ol>`)
	b.WriteString(`<p class="muted">در ویندوز ۱۰ می‌توانید از «تنظیمات آداپتور» ← راست‌کلیک روی شبکه ← «Properties» ← «Internet Protocol Version 4 (TCP/IPv4)» ← «Use the following DNS server addresses» هم استفاده کنید.</p>`)

	if dot != nil && https && dot.Port == 853 && isHostName(host) {
		b.WriteString(`<h4>اندروید — DNS خصوصی</h4>`)
		b.WriteString(`<ol class="steps"><li>«تنظیمات» را باز کنید.</li><li>«شبکه و اینترنت» (در برخی گوشی‌ها «اتصالات») ← «DNS خصوصی».</li><li>«نام میزبان ارائه‌دهنده DNS خصوصی» را انتخاب کنید.</li><li>نام زیر را دقیقاً بنویسید و ذخیره کنید.</li></ol>`)
		b.WriteString(copyVal("mono", host))
		if gen.Domain != "" && host != gen.Domain {
			b.WriteString(`<p class="muted">این نام از گواهی پنل گرفته شده است، چون گواهی نام ` + html.EscapeString(gen.Domain) + ` را پوشش نمی‌دهد. اندروید گواهی را با همین نام بررسی می‌کند.</p>`)
		}
		b.WriteString(`<p class="muted">اگر هشدار «DNS کار نمی‌کند» آمد، اول مطمئن شوید نام دقیقاً همین است و یک فاصله یا نقطه اضافه ندارد.</p>`)
	} else {
		b.WriteString(`<h4>اندروید</h4>`)
		b.WriteString(`<p class="muted">DNS خصوصی روی این سرور فعال نیست؛ برای اتصال بدون تنظیم دستی، برنامه Atlan Breaker را نصب کنید.</p>`)
	}

	b.WriteString(`<h4>مودم و روتر — همه دستگاه‌های شبکه</h4>`)
	b.WriteString(`<ol class="steps"><li>صفحه مدیریت مودم را در مرورگر باز کنید؛ معمولاً <span class="mono">192.168.1.1</span> یا <span class="mono">192.168.8.1</span> است (روی برچسب پشت مودم نوشته شده) و با نام کاربری و رمز وارد شوید.</li><li>بخش DNS را پیدا کنید؛ معمولاً در <span class="mono">Network/WAN</span>، <span class="mono">LAN/DHCP</span> یا <span class="mono">Advanced</span> است.</li><li>DNS را از حالت خودکار خارج کنید، گزینه <span class="mono">Use the following DNS servers</span> را فعال کنید و آدرس بالا را در سرور DNS اول بگذارید (اگر خانه دوم را هم پر می‌کنید، همان آدرس را بگذارید). سپس ذخیره کنید و مودم را ری‌استارت کنید.</li><li>با دستگاهی که به همان شبکه وصل است، همین صفحه را باز کنید و در بخش <a href="#ip">آدرس و DNS</a> دکمه «اعلام IP فعلی من» را بزنید.</li></ol>`)
	b.WriteString(`<p class="muted">این تنظیم فقط برای همان مودم و شبکه اعمال می‌شود. اگر IP اینترنت شما پویا است و عوض شد، دوباره همین صفحه را باز کنید و «اعلام IP فعلی من» را بزنید.</p>`)

	b.WriteString(`<h4>آیفون و iPad</h4>`)
	b.WriteString(`<ol class="steps"><li>«تنظیمات» ← «Wi-Fi» ← دکمه (i) کنار شبکه فعلی ← «پیکربندی DNS».</li><li>«دستی» را انتخاب کنید و آدرس DNS بالا را اضافه کنید.</li><li>برای شبکه‌های دیگر با همین روش تکرار کنید.</li></ol>`)
	if dohURL != "" {
		b.WriteString(`<p class="muted">یا یک‌ضربه‌ای: <a href="/my/` + html.EscapeString(token) + `/ios.mobileconfig">دانلود پروفایل Atlan Breaker</a> را باز کنید. آیفون هشدار «پروفایل امضانشده» می‌دهد؛ آن را تأیید کنید تا DNS امن (DoH) در همه شبکه‌ها فعال شود. مراحل دستی بالا جایگزین آن است.</p>`)
	}

	if dohURL != "" {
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
	b.WriteString(`<p class="muted">بعد از تغییر DNS، مرورگر یا برنامه‌ای که باز است را ببندید و دوباره باز کنید.</p>`)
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
	// targeted lookups replace the full client scan: a static holder still
	// wins with a 409, dynamic claims are cleared so the latest announce wins
	for {
		o, err := w.p.DB.ClientIPHolder(ip.String(), c.ID)
		if err != nil {
			break // no holder left, or the store is down and the save below fails loudly
		}
		conflict := false
		for _, s := range o.IPs {
			if s == ip.String() {
				conflict = true
				break
			}
		}
		if conflict {
			return announceError{"این آدرس برای کاربر دیگری ثبت شده است.", 409}
		}
		w.p.DB.ClearDDNSIP(o.ID)
	}
	c.DDNSIP = ip.String()
	if err := w.p.DB.SaveClient(c); err != nil {
		return announceError{"ذخیره نشد، دوباره تلاش کنید.", 500}
	}
	// announces come in bursts (modem reboots, floods): one rebuild 2 s later
	// serves them all, the engine still sees the address within 2 s
	w.p.rebuildSoon()
	w.p.Log.Info("client IP announced", "comp", "panel", "client", c.Name, "ip", ip.String())
	w.p.DB.Audit(store.AuditEntry{Kind: "change", Event: "اعلام IP", Details: "کاربر " + c.Name + " آدرس " + ip.String() + " را ثبت کرد"})
	return nil
}

// iosMobileConfig serves the client's iOS configuration profile. Apple's DNSSettings payload
// carries encrypted DNS only (DNSProtocol HTTPS or TLS), so the profile exists when the panel
// can serve DoH and it turns DoH on for every domain; manual steps stay in the guide.
func (w *webServer) iosMobileConfig(rw http.ResponseWriter, r *http.Request, token string) {
	missing := func(msg string) {
		rw.Header().Set("Content-Type", "text/html; charset=utf-8")
		rw.WriteHeader(404)
		page(rw, "پیدا نشد", msg, "", "")
	}
	token = strings.TrimSpace(token)
	if len(token) < 8 || len(token) > 64 || strings.ContainsAny(token, "/?#") {
		missing("این لینک معتبر نیست.")
		return
	}
	if _, err := w.p.DB.ClientByDDNS(token); err != nil {
		missing("این لینک معتبر نیست.")
		return
	}
	dns := ""
	if n, err := w.p.DB.LocalNode(); err == nil && n.Addr != "" {
		dns = n.Addr
	}
	_, _, _, _, dohURL := guideEndpoints(w.p.DB, dns, w.p.Cert())
	if dohURL == "" {
		missing("پروفایل آیفون برای این سرور ساخته نمی‌شود؛ DNS را با مراحل دستی راهنما تنظیم کنید.")
		return
	}
	dnsAddrs := []string{}
	if dns != "" {
		dnsAddrs = []string{dns}
	}
	prof := w.iosProfile(dohURL, dnsAddrs)
	rw.Header().Set("Content-Type", "application/x-apple-aspen-config")
	rw.Header().Set("Content-Disposition", `attachment; filename="AtlanBreaker.mobileconfig"`)
	rw.Header().Set("Cache-Control", "no-store")
	rw.Write(prof)
}

// iosProfile builds the unsigned .mobileconfig: one com.apple.dnsSettings.managed payload that
// applies the panel's DoH to every domain. The keys follow Apple's DNSSettings schema. The
// identifier is stable for the same DoH URL, so reinstalling over the same server replaces it.
func (w *webServer) iosProfile(dohURL string, dnsAddrs []string) []byte {
	sum := sha256.Sum256([]byte(dohURL))
	ident := "ir.atlanbr.dns." + hex.EncodeToString(sum[:4])
	var b strings.Builder
	b.WriteString(`<?xml version="1.0" encoding="UTF-8"?>` + "\n")
	b.WriteString(`<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">` + "\n")
	b.WriteString(`<plist version="1.0"><dict>`)
	b.WriteString(`<key>PayloadContent</key><array><dict>`)
	b.WriteString(`<key>DNSSettings</key><dict><key>DNSProtocol</key><string>HTTPS</string>`)
	if len(dnsAddrs) > 0 {
		b.WriteString(`<key>ServerAddresses</key><array>`)
		for _, a := range dnsAddrs {
			b.WriteString(`<string>` + html.EscapeString(a) + `</string>`)
		}
		b.WriteString(`</array>`)
	}
	b.WriteString(`<key>ServerURL</key><string>` + html.EscapeString(dohURL) + `</string></dict>`)
	b.WriteString(`<key>PayloadDescription</key><string>تنظیم DNS دستگاه روی رزولور Atlan Breaker با HTTPS، برای همه شبکه‌ها.</string>`)
	b.WriteString(`<key>PayloadDisplayName</key><string>Atlan Breaker DNS</string>`)
	b.WriteString(`<key>PayloadIdentifier</key><string>` + ident + `.dnssettings</string>`)
	b.WriteString(`<key>PayloadType</key><string>com.apple.dnsSettings.managed</string>`)
	b.WriteString(`<key>PayloadUUID</key><string>` + randUUID() + `</string>`)
	b.WriteString(`<key>PayloadVersion</key><integer>1</integer><key>ProhibitDisablement</key><false/>`)
	b.WriteString(`</dict></array>`)
	b.WriteString(`<key>PayloadDescription</key><string>تنظیم DNS دستگاه روی رزولور Atlan Breaker با HTTPS، برای همه شبکه‌ها.</string>`)
	b.WriteString(`<key>PayloadDisplayName</key><string>Atlan Breaker</string>`)
	b.WriteString(`<key>PayloadIdentifier</key><string>` + ident + `</string>`)
	b.WriteString(`<key>PayloadOrganization</key><string>Atlan Breaker</string>`)
	b.WriteString(`<key>PayloadRemovalDisallowed</key><false/>`)
	b.WriteString(`<key>PayloadScope</key><string>System</string>`)
	b.WriteString(`<key>PayloadType</key><string>Configuration</string>`)
	b.WriteString(`<key>PayloadUUID</key><string>` + randUUID() + `</string>`)
	b.WriteString(`<key>PayloadVersion</key><integer>1</integer>`)
	b.WriteString(`</dict></plist>` + "\n")
	return []byte(b.String())
}

// randUUID returns a random UUID in the upper-case hyphenated form the profiles use.
func randUUID() string {
	var u [16]byte
	if _, err := rand.Read(u[:]); err != nil {
		return ""
	}
	u[6] = (u[6] & 0x0f) | 0x40
	u[8] = (u[8] & 0x3f) | 0x80
	return fmt.Sprintf("%X-%X-%X-%X-%X", u[0:4], u[4:6], u[6:8], u[8:10], u[10:16])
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
.steps{margin:6px 0 8px;padding-right:20px;font-size:13px;color:var(--dim)}
.steps li{margin:3px 0}
.guide .steps{margin:4px 0 8px;padding-right:20px;font-size:13px;color:var(--dim)}
.guide .steps li{margin:2px 0}
.guide .mono{display:inline-block;background:#0a121a;border:1px solid var(--line2);border-radius:9px;padding:7px 11px;font-size:13px;color:#bfeaf5;max-width:100%}
.guide .steps .mono{display:inline;background:none;border:0;padding:0;font-size:12.5px;color:#bfeaf5}
.apps{display:grid;grid-template-columns:repeat(2,minmax(0,1fr));gap:12px;margin:12px 0}
.app{background:var(--card2);border:1px solid var(--line);border-radius:14px;padding:15px;min-width:0;display:flex;flex-direction:column}
.app .os{align-self:flex-start;font-size:10.5px;letter-spacing:.08em;text-transform:uppercase;color:var(--accent);background:#0a1c27;border:1px solid #1b4d63;border-radius:999px;padding:2px 10px;margin-bottom:8px}
.app h3{font-size:15px;margin:0 0 4px;color:#e8f4fa}
.app .muted{margin:2px 0}
.dl-btn{display:block;text-align:center;background:linear-gradient(90deg,var(--accent),#13a3bd);color:#04141a;font-weight:700;font-size:14px;border-radius:11px;padding:11px 14px;margin:12px 0 8px;transition:filter .15s}
.dl-btn:hover{filter:brightness(1.12)}
.app .steps{margin-bottom:0}
.acct{margin-top:14px;padding-top:12px;border-top:1px solid #16222c}
.acct h3{font-size:13.5px;margin:0 0 2px;color:#cfe7f4}
.copy-row{display:flex;gap:8px;align-items:center;margin:6px 0 10px;flex-wrap:wrap}
.copy-btn{width:auto;padding:7px 14px;font-size:12px;border-radius:999px}
.qr svg{width:160px;height:160px;display:block;margin:10px auto;border-radius:10px}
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
  .apps{grid-template-columns:1fr;gap:10px}
  .panel{padding:15px;border-radius:14px}
  td:first-child{width:44%}
  td{font-size:13px}
}`
	var b strings.Builder
	b.WriteString(`<!doctype html><html lang="fa" dir="rtl"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1"><title>`)
	b.WriteString(html.EscapeString(title))
	b.WriteString(`</title><style>` + css + `</style></head><body><div class="wrap"><div class="brand"><span class="ring"></span><b>ATLAN BREAKER</b></div>`)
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
