# Sorun Giderme ve Sık Sorulan Sorular (Türkçe)

> **[← Türkçe Ana Sayfa](Ana-Sayfa-TR.md)** • **[English Troubleshooting & FAQ](Troubleshooting-and-FAQ.md)**

---

## Ağ Doktoru (Network Doctor)

Bağlıyken ana ekrandaki **İnterneti test et** (Gelişmiş Mod'da **Ağ Doktoru**) düğmesine tıklayın:
1. Tünel üzerinden **3 kez HTTPS gecikme (ms) ve jitter** ölçümü yapar.
2. **RFC 5389 STUN UDP testi** ile ses (Discord) ve oyun trafiğinin uçtan uca geçtiğini doğrular.

Bir sorun bildirirken Windows'ta **Tanılama → Gizli bilgiler çıkarılmış raporu kopyala**, Android'de **Yardım → Gizli bilgiler çıkarılmış tanılamayı kopyala** düğmelerini kullanabilirsiniz. Parolalar, Wi-Fi adları ve gezinme geçmişi rapora **asla** eklenmez.

---

## Sık Karşılaşılan Hata Kodları

### Windows
| Hata Kodu | Neden | Çözüm |
| --- | --- | --- |
| `WIFI_TIMEOUT` | PC telefonun Wi-Fi ağına bağlı değil. | Önce telefonda paylaşımı başlatın, sonra FCarriers'te **Wi-Fi'a katıl…** ile bağlanın. |
| `USB_RNDIS_MISSING` | USB İnternet Paylaşımı bağdaştırıcısı bulunamadı. | Veri aktarımı destekleyen USB kablo kullanın, telefonda **Android USB İnternet Paylaşımı**'nı açın ve FCarriers'te **USB Doğrudan**'ı başlatın. |
| `ADB_MISSING` / `USB_NO_DEVICE` | USB ADB modunda `adb.exe` eksik veya telefon izin vermedi. | ADB gerekmeden çalışan **USB Doğrudan (ADB'siz)** modunu kullanın veya Android `platform-tools` kurup USB Hata Ayıklama iznini onaylayın. |
| `PHONE_UNREACHABLE` | Telefon ileticisine (`:1080`) ulaşılamıyor. | Telefonda paylaşımın aktif olduğundan ve doğru Wi-Fi / USB bağlantısının seçili olduğundan emin olun. |
| `HTTP_PROXY_UNREACHABLE` | Sistem Proxy modunda `:8080` yanıt vermiyor. | Telefonda **HTTP/HTTPS ve Otomatik Proxy (`:8080`)** ayarının açık olduğunu kontrol edin. |
| `START_DENIED` | Windows yönetici (UAC) onayı reddedildi. | Onayı kabul edin, **veya** Ayarlar'dan **Arka Plan Hizmeti**'ni bir kez kurun, **veya** yönetici gerektirmeyen **Sistem Proxy** moduna geçin. |
| `ENGINE_EXIT` | Yönlendirme motoru beklenmedik şekilde kapandı. | **Tanılama → Teknik günlüğü aç** ile ayrıntıya bakın ve tekrar **Bağlan**'a tıklayın (v3.0.0 eski kalan TUN bağdaştırıcılarını otomatik temizler). |

### Android
| Hata Kodu | Neden | Çözüm |
| --- | --- | --- |
| `WIFI_PERMISSION` | Yakındaki Wi-Fi / Konum izni verilmedi. | **Yardım → Uygulama izinleri** bölümünden **Yakındaki cihazlar** (Android 13+) veya **Konum** (Android 10–12) iznini açın. |
| `GROUP_CONFLICT` | Başka bir paylaşım uygulaması Wi-Fi Direct'i tutuyor. | Diğer tethering uygulamalarını kapatın, telefon Wi-Fi'ını kapatıp açın ve tekrar deneyin. |
| `MOBILE_LOST` / `MOBILE_UNAVAILABLE` | Mobil veri kapalı veya 8 sn'den uzun kesildi. | Mobil veri düğmesini, sinyali ve aktif veri SIM'ini kontrol edin. |
| `USB_TETHER_OFF` | Android USB İnternet Paylaşımı kapalı. | FCarriers içindeki kısayolla telefon Ayarları'ndan **USB internet paylaşımı**'nı açın. |
| `BATTERY_LOW` / `DATA_LIMIT` / `IDLE_TIMEOUT` | Güvenlik koruması tetiklendi. | Şarja takın veya Gelişmiş Ayarlar'dan koruma eşiklerini düzenleyin. |

---

## Ekran Kapalıyken Paylaşımın Durmaması İçin (Xiaomi / Samsung)

Bazı telefon üreticileri ekran kilitlenince arka plan uygulamalarını kapatır:
1. FCarriers'te **Yardım → Pil optimizasyonu ayarlarını aç** → FCarriers için **Kısıtlanmamış** seçin.
2. **Xiaomi (HyperOS / MIUI):** *Uygulama Bilgisi → Pil Tasarrufu → Kısıtlama yok* + **Otomatik başlatma** açın ve Son Uygulamalar ekranında FCarriers'i kilitleyin.
3. **Samsung (OneUI):** *Ayarlar → Pil → Arka plan kullanım sınırları → Hiçbir zaman uyutulmayan uygulamalar* listesine FCarriers'i ekleyin.

---

## Kampüs / Giriş Ekranlı Ağlar (`eduroam`, `GSBWIFI`, Otel Wi-Fi)

- PC'den doğrudan `eduroam` veya `GSBWIFI`'a bağlanmadan önce Windows FCarriers bağlantısını kesin (Wi-Fi modunda başka ağa geçildiğinde otomatik de kesilir).
- Tek cihaz sınırı olan otel/yurt Wi-Fi'ını paylaşmak için önce telefonunuzla giriş yapın, ardından Android FCarriers'te **İnternet kaynağı → Wi-Fi Tekrarlayıcı** seçerek PC veya konsolunuzu telefon üzerinden bağlayın.

---

## Sık Sorulan Sorular (SSS)

**S: FCarriers trafiğimi uzak bir sunucudan geçiriyor mu veya veri topluyor mu?**
Hayır. FCarriers'in hiçbir uzak sunucusu yoktur. Trafiğiniz doğrudan yerel Wi-Fi/USB üzerinden telefonunuza ve oradan kendi internet hattınıza çıkar. Geçmiş ve ayarlar yalnızca kendi cihazınızda saklanır.

**S: Android cihazımda root gerekiyor mu?**
Hayır. Android 10 ve üzeri tüm standart cihazlarda root olmadan çalışır.

**S: Yeni Android APK'yı kurarken "Paket mevcut bir paketle çakışıyor" hatası alıyorum.**
Farklı imza anahtarıyla derlenmiş (ör. eski geliştirici/debug derlemesi) bir sürümün üzerine kurulum yapılırken Android bu uyarıyı verir. İsterseniz önce **Ayarlar → JSON dışa aktar** ile ayarlarınızı kopyalayın, eski uygulamayı kaldırıp yeni APK'yı temiz kurun.

**S: Windows kurulum dosyasını açarken SmartScreen uyarısı çıkıyor, güvenli mi?**
FCarriers, **mazejk** tarafından GPL-3.0 açık kaynak lisansıyla geliştirilir ve tüm kurulum dosyaları şeffaf biçimde GitHub Actions üzerinde kaynak koddan derlenir. Ücretli ticari imza sertifikası olmadığından SmartScreen uyarı gösterebilir; `SHA256SUMS.txt` ile doğrulayıp **Ek bilgi → Yine de çalıştır** diyebilirsiniz.

**S: Bu uygulama operatör hotspot kotasını kesin olarak atlatmayı garanti eder mi?**
Hayır; operatör kota/faturalama davranışları operatöre göre değişir ve garanti edilmez.
