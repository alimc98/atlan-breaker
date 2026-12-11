// Command atlandns is the small Windows helper for the Atlan DNS service.
//
// It holds no DNS client of its own. Its job is to save the user the taps:
// it registers the computer's current public IP with the panel (so the
// panel accepts DNS from this line), shows the values to type, and sets the
// preferred DNS address on the active network adapters. Setting DNS needs
// administrator rights, so the program asks Windows to restart it elevated.
package main

import (
	"bufio"
	"bytes"
	"crypto/tls"
	"encoding/json"
	"fmt"
	"io"
	"net"
	"net/http"
	"os"
	"os/exec"
	"path/filepath"
	"regexp"
	"strings"
	"syscall"
	"time"
	"unsafe"
)

const (
	panelHost  = "my.atlanbr.ir"
	adminHost  = "plus.atlanbr.ir"
	dnsHost    = "plus.atlanbr.ir"
	dohURL     = "https://plus.atlanbr.ir/dns-query"
	credsFile  = "atlan-dns.txt"
	backupFile = "atlan-dns-backup.json"
)

type credentialsFile struct {
	Token string `json:"token"`
	Note  string `json:"note,omitempty"`
}

type dnsBackup struct {
	When string `json:"when"`
	// Before holds the DNS servers of each adapter name before the change.
	Before map[string][]string `json:"before,omitempty"`
	// Index holds the interface index of each adapter name, so restore works
	// even if PowerShell name lookup changes.
	Index map[string]int `json:"index,omitempty"`
}

type adapter struct {
	Name  string
	IfIdx int
	IP    []string
	DHCP  bool
}

func exeDir() string {
	exe, err := os.Executable()
	if err != nil {
		return "."
	}
	return filepath.Dir(exe)
}

func readToken() (string, error) {
	data, err := os.ReadFile(filepath.Join(exeDir(), credsFile))
	if err != nil {
		return "", err
	}
	text := strings.TrimSpace(string(data))
	if strings.HasPrefix(text, "{") {
		var c credentialsFile
		if json.Unmarshal(data, &c) == nil && c.Token != "" {
			return c.Token, nil
		}
	}
	// Plain text: the first line that looks like nothing else is the token.
	for _, line := range strings.Split(text, "\n") {
		line = strings.TrimSpace(line)
		if line != "" && !strings.Contains(line, " ") {
			return line, nil
		}
	}
	return "", fmt.Errorf("فایل %s توکن ندارد", credsFile)
}

var ipv4Re = regexp.MustCompile(`\b(?:[0-9]{1,3}\.){3}[0-9]{1,3}\b`)

// parseIPFromText finds the first public IPv4 address in s. It accepts a bare
// address, an "ip=..." line (Cloudflare trace), or an address inside a page.
func parseIPFromText(s string) string {
	for _, line := range strings.Split(s, "\n") {
		line = strings.TrimSpace(line)
		if strings.HasPrefix(line, "ip=") {
			if ip := net.ParseIP(strings.TrimPrefix(line, "ip=")); ip != nil && ip.To4() != nil {
				return ip.String()
			}
		}
	}
	for _, m := range ipv4Re.FindAllString(s, -1) {
		ip := net.ParseIP(m)
		if ip == nil || ip.To4() == nil {
			continue
		}
		if ip.IsGlobalUnicast() && !ip.IsPrivate() {
			return m
		}
	}
	return ""
}

func probePublicIP() (string, error) {
	// Ask several outside identity services what public address they see and
	// take the first answer. On many Iranian lines some of these are blocked
	// or fail, so every source runs at once and each failure is kept for the
	// report instead of silently trying the next one.
	tr := &http.Transport{
		Proxy:           http.ProxyFromEnvironment,
		TLSClientConfig: &tls.Config{MinVersion: tls.VersionTLS12},
		DialContext:     (&net.Dialer{Timeout: 5 * time.Second}).DialContext,
	}
	client := &http.Client{Transport: tr, Timeout: 6 * time.Second}
	sources := []string{
		"https://checkip.amazonaws.com",
		"https://api64.ipify.org",
		"https://api.ipify.org",
		"https://one.one.one.one/cdn-cgi/trace",
		"https://ident.me",
		"https://icanhazip.com",
		"https://ifconfig.me/ip",
		"http://checkip.amazonaws.com",
		"http://api64.ipify.org",
	}
	type answer struct {
		ip  string
		err error
		url string
	}
	ch := make(chan answer, len(sources))
	for _, u := range sources {
		go func(u string) {
			resp, err := client.Get(u)
			if err != nil {
				ch <- answer{err: err, url: u}
				return
			}
			body, _ := io.ReadAll(io.LimitReader(resp.Body, 4096))
			resp.Body.Close()
			if resp.StatusCode < 200 || resp.StatusCode >= 300 {
				ch <- answer{err: fmt.Errorf("status %d", resp.StatusCode), url: u}
				return
			}
			ip := parseIPFromText(string(body))
			if ip == "" {
				ch <- answer{err: fmt.Errorf("no IP in answer"), url: u}
				return
			}
			ch <- answer{ip: ip, url: u}
		}(u)
	}
	var fails []string
	for range sources {
		a := <-ch
		if a.ip != "" {
			return a.ip, nil
		}
		fails = append(fails, fmt.Sprintf("%s: %v", strings.TrimPrefix(strings.TrimPrefix(a.url, "https://"), "http://"), a.err))
	}
	return "", fmt.Errorf("آدرس عمومی فعلی پیدا نشد (%s)", strings.Join(fails, "؛ "))
}

func announce(token, shownIP string) error {
	// The panel sees the address this request comes from and compares it with
	// shownIP. An empty shownIP still registers: the address the panel sees is
	// the address of this line, so it is accepted as-is.
	url := "https://" + panelHost + "/ddns/" + token
	client := &http.Client{Timeout: 15 * time.Second}
	resp, err := client.Get(url)
	if err != nil {
		return err
	}
	defer resp.Body.Close()
	body, _ := io.ReadAll(resp.Body)
	text := string(body)
	plain := stripHTML(text)
	if resp.StatusCode >= 200 && resp.StatusCode < 300 {
		if shownIP != "" && !strings.Contains(text, shownIP) && !strings.Contains(plain, shownIP) {
			return fmt.Errorf("پنل پاسخ داد ولی آدرس دیده نشد: %s", firstLine(plain))
		}
		return nil
	}
	return fmt.Errorf("پنل پاسخ نداد (%d): %s", resp.StatusCode, firstLine(plain))
}

func stripHTML(s string) string {
	var b strings.Builder
	inTag := false
	for _, r := range s {
		switch r {
		case '<':
			inTag = true
		case '>':
			inTag = false
		default:
			if !inTag {
				b.WriteRune(r)
			}
		}
	}
	return b.String()
}

func firstLine(s string) string {
	s = strings.TrimSpace(s)
	for _, line := range strings.Split(s, "\n") {
		if t := strings.TrimSpace(line); t != "" {
			return t
		}
	}
	return s
}

// isAdmin reports whether this process runs elevated (the built-in
// Administrators group has a deny-only SID until elevation). It uses
// OpenProcessToken + GetTokenInformation(TokenElevation); the old
// IsUserAnAdmin export is not present on modern Windows and must not be
// used — a missing lazy proc panics instead of returning false.
func isAdmin() (ok bool) {
	defer func() {
		if recover() != nil {
			ok = false
		}
	}()
	advapi32 := syscall.NewLazyDLL("advapi32.dll")
	openToken := advapi32.NewProc("OpenProcessToken")
	getInfo := advapi32.NewProc("GetTokenInformation")
	kernel32 := syscall.NewLazyDLL("kernel32.dll")
	getCurrent := kernel32.NewProc("GetCurrentProcess")
	closeHandle := kernel32.NewProc("CloseHandle")

	proc, _, _ := getCurrent.Call()
	var token uintptr
	r1, _, _ := openToken.Call(proc, 0x0008 /* TOKEN_QUERY */, uintptr(unsafe.Pointer(&token)))
	if r1 == 0 || token == 0 {
		return false
	}
	defer closeHandle.Call(token)
	// TOKEN_ELEVATION { ULONG TokenIsElevated; } — 1 when elevated.
	var elevation uint32
	var size uint32
	r2, _, _ := getInfo.Call(token, 20 /* TokenElevation */, uintptr(unsafe.Pointer(&elevation)), uintptr(unsafe.Sizeof(elevation)), uintptr(unsafe.Pointer(&size)))
	if r2 == 0 {
		return false
	}
	return elevation != 0
}

// elevateMe restarts this program with a UAC prompt. --elevated stops loops.
func elevateMe() bool {
	shell32 := syscall.NewLazyDLL("shell32.dll")
	fn := shell32.NewProc("ShellExecuteW")
	exe, err := os.Executable()
	if err != nil {
		return false
	}
	params, err := syscall.UTF16PtrFromString("--elevated")
	if err != nil {
		return false
	}
	file, err := syscall.UTF16PtrFromString(exe)
	if err != nil {
		return false
	}
	verb, err := syscall.UTF16PtrFromString("runas")
	if err != nil {
		return false
	}
	r, _, _ := fn.Call(0, uintptr(unsafe.Pointer(verb)), uintptr(unsafe.Pointer(file)), uintptr(unsafe.Pointer(params)), 0, 1)
	return int32(r) > 32
}

func runPS(script string) (string, error) {
	cmd := exec.Command("powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", script)
	var out bytes.Buffer
	cmd.Stdout = &out
	cmd.Stderr = &out
	err := cmd.Run()
	return out.String(), err
}

func listAdapters() []adapter {
	// One PowerShell call returns name, index, DHCP and DNS servers for every
	// IPv4 interface that is up. The names come from Get-NetIPInterface, so a
	// name with spaces is safe. A missing index (0) means the lookup failed;
	// such rows are dropped, never used for Set-DnsClientServerAddress.
	out, err := runPS(`Get-NetIPInterface -AddressFamily IPv4 | Where-Object {$_.ConnectionState -eq 'Connected'} | ForEach-Object { $c = $null; try { $c = Get-DnsClientServerAddress -InterfaceIndex $_.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue } catch {}; [pscustomobject]@{ Name=$_.InterfaceAlias; Idx=$_.InterfaceIndex; DHCP=[string]$_.Dhcp; Servers=@($c.ServerAddresses) } } | ConvertTo-Json -Compress`)
	if err != nil {
		return nil
	}
	text := strings.TrimSpace(out)
	if text == "" {
		return nil
	}
	// ConvertTo-Json emits a single object for one row and an array for many.
	if strings.HasPrefix(text, "{") {
		text = "[" + text + "]"
	}
	var rows []struct {
		Name    string
		Idx     int
		DHCP    string
		Servers []string
	}
	if json.Unmarshal([]byte(text), &rows) != nil {
		return nil
	}
	var list []adapter
	for _, r := range rows {
		if r.Idx == 0 || r.Name == "" || strings.HasPrefix(r.Name, "Loopback") {
			continue
		}
		list = append(list, adapter{Name: r.Name, IfIdx: r.Idx, DHCP: r.DHCP == "Enabled", IP: r.Servers})
	}
	return list
}

func psQuote(s string) string { return strings.ReplaceAll(s, "'", "''") }

func setDNS(adapters []adapter, addrs []string) (string, error) {
	if len(adapters) == 0 {
		return "", fmt.Errorf("کارت شبکه فعال پیدا نشد")
	}
	parts := []string{"$addrs = @(" + strings.Join(quoted(addrs), ",") + ")"}
	for _, a := range adapters {
		parts = append(parts, fmt.Sprintf("Set-DnsClientServerAddress -InterfaceIndex %d -ServerAddresses $addrs -ErrorAction Stop", a.IfIdx))
	}
	parts = append(parts, "Get-DnsClientServerAddress -AddressFamily IPv4 | Select-Object InterfaceAlias, ServerAddresses | ConvertTo-Json -Compress")
	return runPS(strings.Join(parts, "; "))
}

func restoreDNS(adapters []adapter) (string, error) {
	for _, a := range adapters {
		if len(a.IP) > 0 {
			if _, err := runPS(fmt.Sprintf("Set-DnsClientServerAddress -InterfaceIndex %d -ServerAddresses %s -ErrorAction Stop", a.IfIdx, strings.Join(quoted(a.IP), ","))); err != nil {
				return "", err
			}
		} else {
			if _, err := runPS(fmt.Sprintf("Set-DnsClientServerAddress -InterfaceIndex %d -ResetServerAddresses -ErrorAction Stop", a.IfIdx)); err != nil {
				return "", err
			}
		}
	}
	return "", nil
}

func quoted(s []string) []string {
	out := make([]string, len(s))
	for i, v := range s {
		out[i] = "'" + psQuote(v) + "'"
	}
	return out
}

func saveBackup(a []adapter) {
	before := map[string][]string{}
	index := map[string]int{}
	for _, x := range a {
		before[x.Name] = x.IP
		index[x.Name] = x.IfIdx
	}
	b := dnsBackup{When: time.Now().Format(time.RFC3339), Before: before, Index: index}
	data, _ := json.MarshalIndent(b, "", "  ")
	os.WriteFile(filepath.Join(exeDir(), backupFile), data, 0o600)
}

func loadBackup() (dnsBackup, bool) {
	data, err := os.ReadFile(filepath.Join(exeDir(), backupFile))
	if err != nil {
		return dnsBackup{}, false
	}
	var b dnsBackup
	if json.Unmarshal(data, &b) != nil {
		return dnsBackup{}, false
	}
	return b, true
}

func restoreFromBackup() {
	b, ok := loadBackup()
	if !ok {
		fmt.Println("فایل برگردانی پیدا نشد.")
		return
	}
	byIndex := map[int][]string{}
	for name, ips := range b.Before {
		if idx, seen := b.Index[name]; seen && idx != 0 {
			byIndex[idx] = ips
		}
	}
	for _, a := range listAdapters() {
		ips, seen := byIndex[a.IfIdx]
		if !seen {
			fmt.Printf("برگردانی برای این کارت نیست: %s\n", a.Name)
			continue
		}
		if len(ips) > 0 {
			if _, err := runPS(fmt.Sprintf("Set-DnsClientServerAddress -InterfaceIndex %d -ServerAddresses %s -ErrorAction Stop", a.IfIdx, strings.Join(quoted(ips), ","))); err != nil {
				fmt.Printf("برگردانده نشد: %s (%v)\n", a.Name, err)
				continue
			}
		} else if _, err := runPS(fmt.Sprintf("Set-DnsClientServerAddress -InterfaceIndex %d -ResetServerAddresses -ErrorAction Stop", a.IfIdx)); err != nil {
			fmt.Printf("برگردانده نشد: %s (%v)\n", a.Name, err)
			continue
		}
		fmt.Printf("برگردانده شد: %s\n", a.Name)
	}
}

func showValues(serverIP string) {
	fmt.Println("این آدرس‌ها را در تنظیمات شبکه بگذارید:")
	fmt.Printf("  آدرس DNS سرور: %s\n", serverIP)
	fmt.Printf("  نام DNS خصوصی (DoT): %s\n", dnsHost)
	fmt.Printf("  آدرس DoH: %s\n", dohURL)
}

func ask(reader *bufio.Reader, prompt string) string {
	fmt.Print(prompt)
	line, _ := reader.ReadString('\n')
	return strings.TrimSpace(line)
}

func main() {
	reader := bufio.NewReader(os.Stdin)
	elevated := false
	for _, a := range os.Args[1:] {
		if a == "--elevated" {
			elevated = true
		}
	}
	fmt.Println("کمک‌کار DNS اطلس")
	fmt.Println("-----------------")
	token, err := readToken()
	if err != nil {
		fmt.Printf("خطا: فایل %s کنار برنامه نیست یا توکن ندارد.\n", credsFile)
		fmt.Println("لینک حساب کاربر را باز کن و توکن را در این فایل بگذار.")
		pause(reader)
		return
	}

	// Test and register the current IP first; no admin needed for this. If the
	// outside identity services all fail, ask the panel directly: it sees the
	// same address from the request, so registration still works.
	ip, perr := probePublicIP()
	if perr == nil {
		fmt.Printf("آدرس عمومی فعلی: %s\n", ip)
	} else {
		fmt.Printf("آدرس عمومی از منبع بیرونی پیدا نشد: %v\n", perr)
		fmt.Println("ثبت را مستقیم با پنل امتحان می‌کنم...")
	}
	if aerr := announce(token, ip); aerr != nil {
		fmt.Printf("ثبت IP نشد: %v\n", aerr)
		if perr != nil {
			fmt.Println("IP فعلی را با دکمه ۱ دوباره ثبت کن.")
		}
	} else {
		if ip == "" {
			fmt.Println("IP در پنل ثبت شد (آدرس را از خود درخواست خواند).")
		} else {
			fmt.Println("IP در پنل ثبت شد.")
		}
	}

	adapters := listAdapters()
	serverIP := ""
	if len(adapters) > 0 {
		for _, a := range adapters {
			if len(a.IP) > 0 {
				serverIP = a.IP[0]
				break
			}
		}
	}
	if serverIP == "" {
		serverIP = "94.184.37.126"
	}
	showValues(serverIP)

	for {
		fmt.Println()
		fmt.Println("۱) تست و ثبت دوباره IP فعلی")
		fmt.Println("۲) تنظیم DNS روی کارت شبکه (دسترسی مدیریت می‌خواهد)")
		fmt.Println("۳) برگرداندن DNS قبلی")
		fmt.Println("۴) خروج")
		choice := ask(reader, "شماره را بزنید: ")
		switch choice {
		case "1":
			ip, err := probePublicIP()
			if err == nil {
				fmt.Printf("آدرس عمومی فعلی: %s\n", ip)
			} else {
				fmt.Printf("منبع بیرونی جواب نداد: %v\n", err)
				fmt.Println("ثبت را مستقیم با پنل امتحان می‌کنم...")
			}
			if err := announce(token, ip); err != nil {
				fmt.Println("ثبت نشد:", err)
			} else {
				fmt.Println("IP در پنل ثبت شد.")
			}
		case "2":
			if !isAdmin() {
				fmt.Println("ویندوز اجازه مدیریت می‌خواهد؛ پنجره تایید را بزنید...")
				if elevateMe() {
					fmt.Println("برنامه با دسترسی مدیریت باز شد. آنجا گزینه ۲ را بزنید.")
				} else {
					fmt.Println("اجازه داده نشد. DNS عوض نشد.")
				}
				pause(reader)
				return
			}
			current := listAdapters()
			if len(current) == 0 {
				fmt.Println("کارت شبکه فعال پیدا نشد.")
				continue
			}
			saveBackup(current)
			fmt.Println("تنظیم قبلی در فایل " + backupFile + " ذخیره شد.")
			out, err := setDNS(current, []string{serverIP})
			if err != nil {
				fmt.Println("تنظیم نشد:", err, out)
				continue
			}
			fmt.Printf("DNS روی این کارت‌ها تنظیم شد: %s\n", serverIP)
			fmt.Println(out)
			fmt.Println("اگر مرورگر کش دارد، یک بار ببند و باز کن.")
		case "3":
			if !isAdmin() {
				fmt.Println("برای برگرداندن هم اجازه مدیریت لازم است.")
				if elevateMe() {
					fmt.Println("برنامه با دسترسی مدیریت باز شد. آنجا گزینه ۳ را بزنید.")
				}
				pause(reader)
				return
			}
			restoreFromBackup()
		case "4", "":
			fmt.Println("خداحافظ.")
			return
		default:
			fmt.Println("شماره ۱ تا ۴ را بزنید.")
		}
		_ = elevated
	}
}

func pause(reader *bufio.Reader) {
	fmt.Print("Enter را بزنید تا بسته شود...")
	reader.ReadString('\n')
}
