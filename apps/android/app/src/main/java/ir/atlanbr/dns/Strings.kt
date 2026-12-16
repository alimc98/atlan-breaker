package ir.atlanbr.dns

/**
 * Single-language UI text for the Android shell (FA default, EN available).
 * Same vocabulary as the Windows/Linux shells: one word per meaning.
 */
object Strings {

    var isFa: Boolean = true

    private fun T(fa: String, en: String): String = if (isFa) fa else en

    /** Localizes digits for the current language. */
    fun num(s: String): String = Fmt.faDigits(s, isFa)

    // --- shell ---
    val appName get() = T("آتلان‌برکر", "Atlan Breaker")
    val tagline get() = "BREAK THE LIMITS"
    val tabDashboard get() = T("داشبورد", "Dashboard")
    val tabConnection get() = T("اتصال", "Connection")
    val tabSettings get() = T("تنظیمات", "Settings")
    val tabLog get() = T("لاگ", "Log")

    // --- dashboard hero ---
    val heroOn get() = T("DNS فعال است", "DNS is active")
    val heroOff get() = T("DNS غیرفعال است", "DNS is off")
    val heroBusy get() = T("در حال بررسی…", "Working…")
    val heroOffHint get() = T("برای فعال شدن، روی «روشن کردن» بزنید.", "Press “Turn on” to activate DNS.")
    val powerOn get() = T("روشن کردن", "Turn on")
    val powerOff get() = T("خاموش کردن", "Turn off")
    val powerBusy get() = T("لطفاً صبر کنید…", "Please wait…")
    val registerIp get() = T("ثبت IP فعلی", "Register current IP")
    val registerBusy get() = T("در حال ثبت IP…", "Registering IP…")
    val publicIpLabel get() = T("IP عمومی", "Public IP")
    val none get() = "—"
    val testDns get() = T("تست DNS", "Test DNS")
    val testDnsBusy get() = T("در حال تست DNS…", "Testing DNS…")

    // self-test / announce status lines
    val dnsOk get() = T("روشن — DNS پاسخ داد", "On — DNS answered")
    val dnsOkDetail get() = T("کوئری آزمایشی از داخل تونل جواب گرفت.", "A test query through the tunnel was answered.")
    val dnsRefused get() = T("روشن ولی پنل این IP را قبول نکرد — اول «ثبت IP فعلی» را بزنید", "On, but the panel did not accept this IP — press “Register current IP” first")
    val dnsSuspended get() = T("روشن ولی سرور خطای DNS داد", "On, but the DNS server returned an error")
    val dnsTimeout get() = T("روشن ولی DNS پاسخ نداد", "On, but DNS did not answer")
    fun dnsBadCode(code: Int) = T("روشن ولی DNS درست جواب نداد (کد $code)", "On, but DNS did not answer properly (code $code)")
    val announcedPrefix get() = T("نتیجه ثبت IP: ", "IP registration: ")
    fun announcedOk(ip: String) = T("IP ثبت شد: $ip", "IP registered: $ip")
    val announcedNotSeen get() = T("پنل پاسخ داد ولی IP دیده نشد.", "The panel replied but the IP was not seen.")
    fun announcedRejected(code: Int) = T("پنل این لینک را نپذیرفت (کد $code).", "The panel did not accept this link (code $code).")
    val announcedNoIp get() = T("آدرس عمومی فعلی پیدا نشد.", "Could not find the current public IP.")
    val announcedNoPanel get() = T("به پنل وصل نشد.", "Could not reach the panel.")
    val tokenMissing get() = T("اول حسابتان را اضافه کنید.", "Add your account first.")

    // --- onboarding / account gate (first run: link first, then the app) ---
    val welcomeTitle get() = T("به آتلان‌برکر خوش آمدید", "Welcome to Atlan Breaker")
    val welcomeBody get() = T("برای شروع، حساب کاربری خود را اضافه کنید.", "Add your account to get started.")
    val addAccountCta get() = T("افزودن حساب کاربری", "Add account")
    val quit get() = T("خروج", "Quit")
    val connectTitle get() = T("حساب خود را وصل کنید", "Connect your account")
    val connectCaption get() = T("لینک حساب را از پنل بگیرید و اینجا بچسبانید.", "Copy your account link from the panel and paste it here.")
    val verify get() = T("بررسی و ورود", "Verify and continue")
    val verifying get() = T("در حال بررسی لینک…", "Checking your link…")
    val verified get() = T("حساب تأیید شد؛ در حال ورود…", "Account verified. Opening…")
    val back get() = T("بازگشت", "Back")
    val addAccount get() = T("افزودن حساب", "Add account")
    val errLinkInvalid get() = T("این لینک معتبر نیست. لینک پنل یا توکن را وارد کنید.", "This link isn't valid. Paste your panel link or token.")
    val errNoPublicIp get() = T("آدرس عمومی اینترنت پیدا نشد. اتصال را بررسی و دوباره تلاش کنید.", "Couldn't find your public IP. Check your connection and try again.")
    val errPanelRejected get() = T("پنل این لینک را نپذیرفت. درست بودن لینک را بررسی کنید.", "The panel didn't accept this link. Check that it's correct.")
    val errPanelRetry get() = T("به پنل وصل نشد. اتصال را بررسی و دوباره تلاش کنید.", "Couldn't reach the panel. Check your connection and try again.")
    val errNotSeen get() = T("پنل پاسخ داد ولی IP ثبت نشد؛ دوباره تلاش کنید.", "The panel replied but the IP was not registered. Try again.")

    // --- subscription card ---
    val subTitle get() = T("اشتراک من", "My subscription")
    val subNoToken get() = T("حسابی ثبت نشده — توکن را در تنظیمات وارد کنید.", "No account yet — enter your token in Settings.")
    val subUnavailable get() = T("اطلاعات اشتراک دریافت نشد", "Subscription info unavailable")
    val subRefresh get() = T("بازخوانی", "Refresh")
    val subRefreshing get() = T("در حال دریافت…", "Loading…")
    val subActive get() = T("اشتراک فعال", "Active subscription")
    val subBlocked get() = T("غیرفعال یا تمام‌شده", "Inactive or finished")
    val remainingTraffic get() = T("ترافیک باقی‌مانده", "Remaining traffic")
    val unlimited get() = T("بدون محدودیت", "Unlimited")
    val usage get() = T("مصرف این دوره", "Used this period")
    val dailyRequests get() = T("درخواست DNS امروز", "DNS requests today")
    val expiry get() = T("تاریخ انقضا", "Expiry")
    val noExpiry get() = T("بدون پایان", "No expiry")
    val expired get() = T("تمام شده", "Expired")
    fun daysLeft(n: Int) = T("$n روز مانده", if (n == 1) "1 day left" else "$n days left")
    fun usedOfLimit(pct: Int, limit: String) = T("$pct٪ از $limit", "$pct% of $limit")
    fun usedPct(pct: Int) = T("$pct٪ مصرف شده", "$pct% used")
    fun reqToday(used: Long, remaining: Long) = T("$used امروز، $remaining باقی‌مانده", "$used today, $remaining left")
    fun reqDaily(limit: Long) = T("سقف روزانه: $limit", "Daily limit: $limit")
    fun reqUnlimitedToday(used: Long) = T("$used درخواست امروز", "$used requests today")
    val downUpLabel get() = T("دانلود / آپلود", "Down / Up")
    fun downUp(down: String, up: String) = T("دانلود $down · آپلود $up", "Down $down · Up $up")

    // --- server card ---
    val serverTitle get() = T("سرور", "Server")
    val serverDnsLabel get() = T("آدرس DNS", "DNS address")
    val latency get() = T("تأخیر", "Latency")
    val noReply get() = T("بدون پاسخ", "No reply")
    val serverReplying get() = T("سرور پاسخ می‌دهد", "Server is replying")
    val serverNoReply get() = T("سرور پاسخی نداد", "Server did not reply")
    val transportLabel get() = T("مسیر انتقال", "Transport")
    val transportNone get() = T("—", "—")
    val transportUdp get() = T("UDP/53", "UDP/53")
    val transportDoh get() = T("DoH (HTTPS)", "DoH (HTTPS)")
    fun ms(v: Int) = T("$v میلی‌ثانیه", "$v ms")

    // --- connection page ---
    val connTunnel get() = T("وضعیت تونل", "Tunnel status")
    val connTunnelRow get() = T("تونل DNS", "DNS tunnel")
    val connOn get() = T("روشن", "On")
    val connOff get() = T("خاموش", "Off")
    val connDohFallback get() = T("پشتیبان DoH", "DoH fallback")
    val connDohActive get() = T("فعال (پورت 443)", "Active (port 443)")
    val connDohIdle get() = T("آماده", "Ready")
    val connUnderlay get() = T("شبکه زیرین", "Underlying network")
    val connBound get() = T("مستقیم (بیرون از تونل)", "Direct (outside the tunnel)")
    val privDnsTitle get() = T("DNS خصوصی دستگاه", "Device Private DNS")
    fun privDnsWarn(name: String) = T(
        "روی «$name» فعال است. اگر سایت‌ها باز نشدند، در تنظیمات اندروید آن را روی «خودکار» بگذارید.",
        "Active on “$name”. If sites stop loading, set it to “Automatic” in Android settings."
    )
    val privDnsOk get() = T("سخت‌گیرانه فعال نیست؛ همین‌طور بماند.", "Not set to strict; keep it that way.")
    val guideTitle get() = T("راهنما", "Guide")
    val guideSteps get() = T(
        "۱) لینک حساب یا توکن را در تنظیمات بگذارید.\n۲) «ثبت IP فعلی» را بزنید.\n۳) «روشن کردن» را بزنید؛ اگر سایتی باز نشد، متن وضعیت در داشبورد را ببینید.",
        "1) Put your account link or token in Settings.\n2) Press “Register current IP”.\n3) Press “Turn on”; if a site does not open, check the status line on the Dashboard."
    )
    val vpnPermissionDenied get() = T("اجازه تونل داده نشد.", "Tunnel permission was not granted.")

    // --- settings page ---
    val setAccountTitle get() = T("حساب", "Account")
    val tokenHint get() = T("لینک پنل یا توکن", "Panel link or token")
    val paste get() = T("چسباندن", "Paste")
    val save get() = T("ذخیره", "Save")
    val removeAccount get() = T("حذف حساب", "Remove account")
    val savedOk get() = T("ذخیره شد", "Saved")
    val invalidToken get() = T("لینک یا توکن معتبر نیست.", "This link or token isn't valid.")
    val clipboardEmpty get() = T("چیزی در کلیپ‌بورد نیست.", "Nothing to paste.")
    val accountLinked get() = T("حساب متصل", "Linked account")
    val noAccount get() = T("حسابی ثبت نشده", "No account yet")
    val accountRemoved get() = T("حساب حذف شد", "Account removed")
    val setAppearanceTitle get() = T("نمایش", "Appearance")
    val langLabel get() = T("زبان", "Language")
    val langFa get() = "فارسی"
    val langEn get() = "English"
    val themeLabel get() = T("پوسته", "Theme")
    val themeDark get() = T("تیره", "Dark")
    val themeLight get() = T("روشن", "Light")
    val setBehaviorTitle get() = T("رفتار", "Behavior")
    val autoConnect get() = T("اتصال خودکار هنگام اجرا", "Auto-connect on launch")
    val aboutTitle get() = T("درباره", "About")
    val version get() = T("نسخه ۰.۳.۰", "Version 0.3.0")
    val aboutBody get() = T(
        "DNS آتلان برای اندروید — فقط کوئری‌های DNS از تونل عبور می‌کنند.",
        "Atlan DNS for Android — only DNS queries go through the tunnel."
    )

    // --- log page ---
    val logTitle get() = T("لاگ", "Log")
    val refresh get() = T("بازخوانی", "Refresh")
    val clear get() = T("پاک کردن", "Clear")
    val logEmpty get() = T("لاگی ثبت نشده است", "No log entries yet")
}
