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
	When      string              `json:"when"`
	Before    map[string][]string `json:"before,omitempty"`
	Addresses []string            `json:"addresses,omitempty"`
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

func probePublicIP() (string, error) {
	// Ask an outside identity service what public address it sees. No data
	// leaves the machine except the request itself.
	dialer := &net.Dialer{Timeout: 8 * time.Second}
	tr := &http.Transport{
		TLSClientConfig: &tls.Config{MinVersion: tls.VersionTLS12},
		DialContext:     dialer.DialContext,
	}
	client := &http.Client{Transport: tr, Timeout: 10 * time.Second}
	for _, u := range []string{"https://one.one.one.one/cdn-cgi/trace", "https://api.ipify.org", "https://checkip.amazonaws.com", "https://ifconfig.me/ip"} {
		resp, err := client.Get(u)
		if err != nil {
			continue
		}
		body, _ := io.ReadAll(resp.Body)
		resp.Body.Close()
		text := strings.TrimSpace(string(body))
		for _, line := range strings.Split(text, "\n") {
			line = strings.TrimSpace(line)
			if strings.HasPrefix(line, "ip=") {
				ip := strings.TrimPrefix(line, "ip=")
				if net.ParseIP(ip) != nil {
					return ip, nil
				}
			}
		}
		if ip := net.ParseIP(text); ip != nil {
			return ip.String(), nil
		}
	}
	return "", fmt.Errorf("آدرس عمومی فعلی پیدا نشد")
}

func announce(token, shownIP string) error {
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

func isAdmin() bool {
	advapi32 := syscall.NewLazyDLL("advapi32.dll")
	fn := advapi32.NewProc("IsUserAnAdmin")
	r, _, _ := fn.Call()
	return r != 0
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
	out, err := runPS(`Get-NetAdapter -Physical | Where-Object Status -eq 'Up' | ForEach-Object { $_.Name }`)
	if err != nil {
		return nil
	}
	var list []adapter
	for _, line := range strings.Split(out, "\n") {
		line = strings.TrimSpace(line)
		if line == "" {
			continue
		}
		list = append(list, adapter{Name: line})
	}
	for i := range list {
		info, err := runPS(fmt.Sprintf(`$a = Get-NetIPInterface -InterfaceAlias "%s" -AddressFamily IPv4 -ErrorAction SilentlyContinue | Select-Object -First 1; if ($a) { $c = Get-DnsClientServerAddress -InterfaceIndex $a.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue; [pscustomobject]@{Idx=$a.InterfaceIndex; DHCP=$a.Dhcp; Servers=@($c.ServerAddresses)} | ConvertTo-Json -Compress }`, psQuote(list[i].Name)))
		if err != nil {
			continue
		}
		var parsed struct {
			Idx     int      `json:"Idx"`
			DHCP    string   `json:"DHCP"`
			Servers []string `json:"Servers"`
		}
		if json.Unmarshal([]byte(strings.TrimSpace(info)), &parsed) == nil {
			list[i].IfIdx = parsed.Idx
			list[i].DHCP = parsed.DHCP == "Enabled"
			list[i].IP = parsed.Servers
		}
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
	for _, x := range a {
		before[x.Name] = x.IP
	}
	b := dnsBackup{When: time.Now().Format(time.RFC3339), Before: before}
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
	byName := map[string][]string{}
	for n, ips := range b.Before {
		byName[n] = ips
	}
	for _, a := range listAdapters() {
		ips := byName[a.Name]
		if len(ips) > 0 {
			runPS(fmt.Sprintf("Set-DnsClientServerAddress -InterfaceIndex %d -ServerAddresses %s -ErrorAction Stop", a.IfIdx, strings.Join(quoted(ips), ",")))
		} else {
			runPS(fmt.Sprintf("Set-DnsClientServerAddress -InterfaceIndex %d -ResetServerAddresses -ErrorAction Stop", a.IfIdx))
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

	// Test and register the current IP first; no admin needed for this.
	ip, perr := probePublicIP()
	if perr == nil {
		fmt.Printf("آدرس عمومی فعلی: %s\n", ip)
		if aerr := announce(token, ip); aerr != nil {
			fmt.Printf("ثبت IP نشد: %v\n", aerr)
		} else {
			fmt.Println("IP در پنل ثبت شد.")
		}
	} else {
		fmt.Printf("نمی‌شود آدرس فعلی را دید: %v\n", perr)
		fmt.Println("با دکمه ۱ دوباره تلاش کن.")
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
			if err != nil {
				fmt.Println(err)
				continue
			}
			fmt.Printf("آدرس عمومی فعلی: %s\n", ip)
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
