# Bağlantı Modları ve Diğer Cihazlar (Türkçe)

> **[← Türkçe Ana Sayfa](Ana-Sayfa-TR.md)** • **[English Connection Modes](Connection-Modes.md)** • **[English Other Devices](Other-Devices.md)**

---

## 1. Telefon ↔ Bilgisayar Bağlantı Türleri

| Mod | Hız ve Gecikme | Gereksinim | En Uygun Kullanım |
| --- | --- | --- | --- |
| **Wi-Fi Erişim Noktası** *(Wi-Fi Direct)* | Yüksek (5 GHz öncelikli, desteklenmezse otomatik 2,4 GHz) | Telefon Wi-Fi + Yakındaki Cihazlar izni | Kablosuz günlük kullanım ve birden fazla cihaza aynı anda paylaşım |
| **USB Doğrudan (ADB'siz)** *(RNDIS / NCM)* | **En hızlı ve en düşük jitter** | USB kablo + Android USB İnternet Paylaşımı AÇIK | Oyun, Discord ses, büyük indirmeler, şarj olurken paylaşım — **USB hata ayıklama veya `adb.exe` gerekmez!** |
| **USB Kablo (ADB)** *(Sıfır-Tahsisli UoT v2)* | Çok hızlı (tek kablodan TCP + UDP) | USB kablo + USB Hata Ayıklama + `adb.exe` | Operatörün veya telefonun normal USB İnternet Paylaşımı menüsünü gizlediği cihazlar |

### Wi-Fi İpuçları
- **Tek Tıkla Katılım:** Windows uygulamasındaki **Wi-Fi'a katıl…** düğmesi, parolanızı girmenizle birlikte Windows'u doğrudan telefonun Wi-Fi ağına bağlar.
- **Otomatik Güvenli Kesme:** Bilgisayarınızda başka bir Wi-Fi ağına (ev Wi-Fi'ı, `eduroam` vb.) geçtiğinizde FCarriers yönlendirmeyi otomatik durdurur; internetiniz kilitlenmez.
- **2,4 GHz / 5 GHz:** Varsayılan **Otomatik (5 GHz tercih edilir)** ayarıdır. Eski Wi-Fi kartlarında veya uzak mesafede Android Ayarlar'dan **2,4 GHz** seçebilirsiniz.

### USB Doğrudan (ADB'siz) Kurulumu
1. USB kablosunu takın.
2. Telefonda FCarriers'te **USB Kablo / USB Doğrudan**'ı seçin ve çıkan **Telefon USB İnternet Paylaşımı ayarlarını aç** düğmesinden Android USB paylaşımını açın.
3. Telefonda **Başlat**'a dokunun; Windows'ta **USB Doğrudan** seçip **Bağlan**'a tıklayın. FCarriers, Windows Remote NDIS bağdaştırıcısını ve telefonun IP adresini otomatik algılar.

---

## 2. Windows Yönlendirme Modları

Gelişmiş Mod'da **Ayarlar → Yönlendirme Modu** altından seçilir:

- **Tüm Cihaz (TUN Bağdaştırıcısı) — *Önerilen*:** Geçici bir Wintun sanal ağ kartı oluşturur; tarayıcılar, oyunlar, Discord ses, Steam ve tüm uygulamaların TCP + UDP trafiğini iletir. Arka Plan Hizmeti kuruluysa tek tıkla UAC onayı olmadan çalışır.
- **Yalnızca Sistem Proxy (Yönetici İzni Gerekmez):** Kilitli okul/iş bilgisayarları içindir. Yönetici yetkisi istemez; Chrome, Edge, Firefox ve proxy destekli uygulamaları telefonun `:8080` HTTP proxy'si üzerinden yönlendirir. Bağlantı kesilince Windows proxy ayarını eski haline döndürür.

---

## 3. Android İnternet Kaynağı (Yukarı Akış)

Gelişmiş Mod'da **Android Ayarlar → İnternet kaynağı** altından değiştirilebilir:

| Kaynak | Ne Yapar? | Ne Zaman Kullanılır? |
| --- | --- | --- |
| **Mobil Veri** *(Varsayılan)* | Trafiği yalnızca hücresel veriye bağlar. 5G ↔ 4G baz istasyonu geçişlerinde 8 saniyelik toleransla bağlantıyı koparmaz. | Normal mobil internet paylaşımı |
| **Wi-Fi Tekrarlayıcı** | Telefonun bağlı olduğu Wi-Fi internetini ayrı bir Wi-Fi Direct / USB hattıyla bilgisayarınıza aktarır. | Otel/yurt Wi-Fi'ını birden çok cihazla paylaşmak veya telefonu masaüstü PC için USB Wi-Fi adaptörü gibi kullanmak |
| **Etkin Telefon VPN'ini Paylaş** | Trafiği telefonunuzda o an çalışan VPN (WireGuard, Cloudflare WARP, OpenVPN vb.) üzerinden geçirir. | Telefondaki VPN bağlantısını PC, konsol veya TV'ye ek uygulama kurmadan aktarmak |

---

## Uygulama Kurmadan Diğer Cihazlar

Telefonda **HTTP/HTTPS ve Otomatik Proxy (`:8080`)** açıkken *(varsayılan olarak açık)*, hiçbir uygulama kurmadan her cihazı bağlayabilirsiniz:

- **Kurulum Web Sayfası:** `http://192.168.49.1:8080/`
- **Otomatik Proxy (PAC):** `http://192.168.49.1:8080/proxy.pac`
- **Apple Profili (iPhone/iPad/Mac):** `http://192.168.49.1:8080/fcarriers.mobileconfig`
- **Manuel HTTP/HTTPS Proxy:** Sunucu `192.168.49.1`, Port `8080`
- **SOCKS5 Proxy:** Sunucu `192.168.49.1`, Port `1080`

### iPhone ve iPad
1. Telefonunuzdaki QR kodu tarayarak (veya elle) `DIRECT-FC-FCarriers` Wi-Fi ağına katılın.
2. **Safari**'de `http://192.168.49.1:8080/` adresini açıp **Apple Profilini (`.mobileconfig`)** indirin ve **Ayarlar → Genel → VPN ve Aygıt Yönetimi**'nden yükleyin.
   *(Veya profil kurmadan: Wi-Fi ağı yanındaki `(i)` → Proxy'yi Ayarla → **Otomatik** → `http://192.168.49.1:8080/proxy.pac`.)*

### macOS
*Sistem Ayarları → Wi-Fi → Ayrıntılar → Proxy'ler → Otomatik Proxy Yapılandırması* → `http://192.168.49.1:8080/proxy.pac`.

### PlayStation 4 / PlayStation 5
*Ayarlar → Ağ → İnternet Bağlantısı Kur* → `DIRECT-FC-FCarriers` → **Özel / Gelişmiş** → Proxy Sunucusu: **Kullan** → Adres `192.168.49.1`, Port `8080`.

### Nintendo Switch
*Sistem Ayarları → İnternet → İnternet Ayarları* → `DIRECT-FC-FCarriers` → Ayarları Değiştir → **Proxy Ayarları: Açık** → Sunucu `192.168.49.1`, Port `8080`.

### Android TV / Google TV / Akıllı TV
Wi-Fi ağı gelişmiş ayarlarında **Proxy → Manuel** seçip Sunucu `192.168.49.1`, Port `8080` girin.
