# Other Devices (Zero-App Sharing)

> **[← Home](Home.md)** • **[🇹🇷 Türkçe Diğer Cihazlar Rehberi](Baglanti-Modlari-ve-Cihazlar-TR.md#uygulama-kurmadan-diğer-cihazlar)**

You do **not** need to install any client app to share your phone's internet with an **iPhone, iPad, Mac, Linux laptop, PlayStation, Xbox, Nintendo Switch, or Smart TV**.

When FCarriers runs on your Android phone with **HTTP/HTTPS & Auto-Proxy (:8080)** enabled *(on by default)*, it hosts a lightweight local proxy & setup web server right on your Wi-Fi Direct address (`192.168.49.1`):

| Endpoint | URL / Address | Purpose |
| --- | --- | --- |
| **Setup Web Portal** | `http://192.168.49.1:8080/` | Human-friendly page with step-by-step instructions & 1-tap Apple profile download |
| **Auto-Proxy (PAC)** | `http://192.168.49.1:8080/proxy.pac` | Automatic proxy config (direct for local LAN, proxy for internet) |
| **Apple Profile** | `http://192.168.49.1:8080/fcarriers.mobileconfig` | 1-tap Global HTTP/PAC profile for iPhone, iPad, and macOS |
| **Manual HTTP/HTTPS Proxy** | `192.168.49.1` • Port `8080` | Works on virtually every OS, console, and Smart TV |
| **SOCKS5 Proxy (TCP + UDP)** | `192.168.49.1` • Port `1080` | For apps and tools that natively support SOCKS5 |

> **Quick Pairing:** On your Android phone, tap **Show Wi-Fi QR code** to join the Wi-Fi instantly with another phone/tablet camera, or tap **Other devices (iPhone / Mac / Console)** to copy exact addresses.

---

## iPhone & iPad (iOS / iPadOS)

### Fastest Method — 1-Tap Setup Portal
1. Join your Android phone's `DIRECT-FC-FCarriers` Wi-Fi network on the iPhone/iPad (scan the QR code from FCarriers!).
2. Open **Safari** and go to `http://192.168.49.1:8080/`.
3. Tap **Download Apple Configuration Profile (`.mobileconfig`)** → tap **Allow**.
4. Open iOS **Settings → General → VPN & Device Management → FCarriers Proxy → Install**.

### Manual Method (No Profile)
1. Go to **Settings → Wi-Fi** → tap the **(i)** icon next to `DIRECT-FC-FCarriers`.
2. Scroll down to **Configure Proxy**:
   - Choose **Automatic** and enter: `http://192.168.49.1:8080/proxy.pac`
   - *Or* choose **Manual**, Server `192.168.49.1`, Port `8080`.
3. Tap **Save**.

---

## macOS

1. Join `DIRECT-FC-FCarriers` from the Wi-Fi menu.
2. Open **System Settings → Wi-Fi → Details… → Proxies**.
3. Enable **Auto Proxy Configuration** and set URL to:
   `http://192.168.49.1:8080/proxy.pac`
   *(Or enable both **Web Proxy (HTTP)** and **Secure Web Proxy (HTTPS)** with server `192.168.49.1` and port `8080`.)*
4. Click **OK**.

---

## Linux (Ubuntu / Fedora / Arch / KDE / GNOME)

- **GNOME:** *Settings → Network → Network Proxy → Automatic* → `http://192.168.49.1:8080/proxy.pac` (or Manual HTTP/HTTPS `192.168.49.1:8080` and SOCKS `192.168.49.1:1080`).
- **Terminal / CLI tools:**
  ```bash
  export http_proxy="http://192.168.49.1:8080"
  export https_proxy="http://192.168.49.1:8080"
  export all_proxy="socks5h://192.168.49.1:1080"
  ```

---

## PlayStation 4 / PlayStation 5

1. Open **Settings → Network → Settings → Set Up Internet Connection**.
2. Select `DIRECT-FC-FCarriers` and enter your Wi-Fi password.
3. Choose **Custom / Advanced Settings**:
   - IP Address: **Automatic**
   - DHCP Host Name: **Do Not Specify**
   - DNS Settings: **Automatic**
   - MTU Settings: **Automatic**
   - **Proxy Server:** **Use** → Address: `192.168.49.1`, Port: `8080`.
4. Test Internet Connection.

---

## Nintendo Switch

1. Open **System Settings → Internet → Internet Settings**.
2. Connect to `DIRECT-FC-FCarriers`, then select it → **Change Settings**.
3. Set **Proxy Settings** to **On**:
   - Server: `192.168.49.1`
   - Port: `8080`
4. Save and test connection.

---

## Smart TVs & Other Consoles (Android TV / Google TV / LG / Samsung / Xbox)

- **Android TV / Google TV:** *Settings → Network & Internet → `DIRECT-FC-FCarriers` → Proxy → Manual* → Hostname `192.168.49.1`, Port `8080`.
- **Smart TVs with Proxy support:** Set manual HTTP proxy to `192.168.49.1:8080`.
- **Note on Game Consoles & UDP:** HTTP proxy (`:8080`) handles web browsing, store downloads, streaming apps, and TCP game traffic cleanly. For full UDP voice/gaming on Windows PCs, use the native **FCarriers Windows TUN mode** instead.

> **Security Note:** The `:8080` HTTP proxy explicitly blocks SSRF/loopback targets (`127.0.0.0/8`, `::1`, `localhost`, numeric/octal/hex loopback representations) so connected devices cannot access local services on your phone.
