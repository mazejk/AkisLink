# DPI Engel Aşma, SplitWire ve Performans (Türkçe)

> **[← Türkçe Ana Sayfa](Ana-Sayfa-TR.md)** • **[English DPI Guide](DPI-Bypass-and-Presets.md)** • **[English SplitWire Guide](SplitWire-and-Performance.md)**

---

## Canlı DPI Ön Ayarları

FCarriers, Android içinde yerleşik ve optimize edilmiş bir **ByeDPI** motoru içerir. Engel aşma telefonda çalıştığı için bağlı tüm cihazlar ek VPN kurmadan yararlanır.

| Ön Ayar | Ne Yapar? | Ne Zaman Seçilmeli? |
| --- | --- | --- |
| **Varsayılan (Normal)** | Engel aşma kapalı, doğrudan mobil iletim. | Erişim kısıtlaması yoksa (en sade çalışma). |
| **Varsayılan + DPI Engel Aşma (OOB)** | Test edilmiş `--oob 1` paket parçalama yöntemini açar. | Yaygın SNI/DPI kısıtlamalarında kanıtlanmış çözüm. |
| **Akıllı Otomatik Engel Aşma** *(Önerilen)* | Önce doğrudan bağlanır; yalnızca bağlantı sıfırlanırsa (`RST`), yönlendirilirse veya SSL hatası alınırsa otomatik OOB devreye girer. | Kısıtsız siteleri hiç etkilemeden kısıtlı platformları açar. |
| **Özel (Custom)** | 16 yerleşik yöntemden birini veya özel ByeDPI CLI bayraklarını seçmenizi sağlar. | Farklı yöntem gerektiren özel operatör profilleri. |

### Bağlantıyı Kesmeden Canlı Değişim!
Paylaşım açıkken ön ayarı değiştirmek için bağlantıyı kesmenize gerek yok:
1. Telefon ana ekranından yeni ön ayarı seçin.
2. **Canlı uygula (bağlantıyı kesmeden)** düğmesine dokunun.
3. Yalnızca ByeDPI motoru ~100 ms içinde yenilenir; Wi-Fi Direct, USB Doğrudan veya USB ADB bağlantınız hiç kopmaz.

### Operatör DPI Strateji Testi
Hangi yöntemin kendi mobil operatörünüzde en hızlı ve sorunsuz çalıştığını görmek için:
1. Telefonda **Gelişmiş Mod**'a geçin (paylaşım durmuşken).
2. Ana ekranda **Operatörümde DPI yöntemlerini test et**'e dokunun.
3. Hedef alan adını girin (örn. `discord.com`) ve testi başlatın.
4. Test bitince en hızlı çalışan yöntem için **Önerileni uygula**'ya dokunun.

---

## SplitWire ve Performans

### SplitWire Çift Ağ Modu (Yalnızca Seçili Uygulamalar Telefondan)
Bilgisayarınız ev/yurt internetine (Ethernet veya Wi-Fi) bağlıyken **yalnızca Discord veya tarayıcıların** telefonunuzdan (ve DPI engel aşmadan) geçmesini sağlayabilirsiniz:
1. Windows FCarriers'te **Gelişmiş Mod → Ayarlar → Gelişmiş** bölümünü açın.
2. **Bölünmüş tünel modu**'nu **SplitWire Modu • YALNIZCA listedeki uygulamalar telefondan** yapın.
3. **+ Discord**, **+ Tarayıcılar** düğmelerini kullanın veya **Çalışan uygulamaları seç…** ile o an açık programları görsel listeden işaretleyin.
4. **Kaydet**'e tıklayın ve telefonunuzu tercihen **USB Doğrudan** ile bağlayın!

### Tek Tık Oyun / Düşük Gecikme Ön Ayarı (Windows)
**Ayarlar → Gelişmiş** içindeki **Oyun / Düşük Gecikme ön ayarı** tek tıkla şunları hazırlar:
- **MTU `1380`** (mobil ağlarda paket parçalanmasını önler)
- **TUN Yığını: `Karışık (Mixed)`** (uç noktadan bağımsız NAT ve 3 dakikalık UDP zaman aşımı otomatik etkindir)
- **Veri Tasarrufu: AÇIK** (Windows Update ve OneDrive arka plan indirmelerini durdurarak ping dalgalanmasını engeller; normal kullanımda varsayılan olarak **KAPALI** gelir)
- **Reklam ve Telemetri Engelleyici: AÇIK**

### Android Bağlantı Stabilizasyonu
**Android Ayarlar → Bağlantı Stabilizasyonu** kartı paylaşım sırasında gecikme dalgalanmalarını azaltır:
1. **Stabilizasyon Modu** *(varsayılan AÇIK)*: İletim iş parçacığına yüksek öncelik verir ve hücresel modemin boşluklarda uyku moduna geçip 200–400 ms gecikme sıçraması yapmasını önlemek için her 12 saniyede bir çok hafif (1 bayt) keep-alive gönderir.
2. **Telefondaki arka plan uygulamalarını kısıtla (Android Veri Tasarrufu):** Tek dokunuşla Android sistem Veri Tasarrufu ekranını açar. Sistem Veri Tasarrufu'nu açıp FCarriers'e sınırsız izin verdiğinizde telefonunuzdaki diğer uygulamalar paylaşım sırasında internetinizi tüketemez.

---

## Profiller, Otomasyon ve Güncellemeler

- **Basit / Gelişmiş Mod & Kurulum Sihirbazı:** Üst çubuktan anında geçiş yapabilir, Ayarlar'dan **Kurulum sihirbazını tekrar aç**abilirsiniz.
- **Profiller ve JSON Yedekleme:** Ev, Oyun, Okul gibi farklı ayar setlerini profil olarak kaydedip tek tıkla yükleyebilir, JSON olarak dışa/içe aktarabilirsiniz (Android dışa aktarımları güvenlik için Wi-Fi parolasını varsayılan olarak hariç tutar).
- **Bölüm Sıfırlama & Tam Fabrika Sıfırlama:** Her ayar başlığında o bölümü **Varsayılana dön** düğmesi ve en altta onay gerektiren **Tüm ayarları sıfırla** seçeneği bulunur.
- **Hızlı Ayarlar Kutucuğu & Otomasyon:** Android bildirim paneline **FCarriers** kutucuğu ekleyebilir, simgeye uzun basarak hızlı kısayollara ulaşabilir veya Gelişmiş Ayarlar'dan isteğe bağlı **Tasker / MacroDroid** yayın komutlarını (`ACTION_START` / `ACTION_STOP` / `ACTION_TOGGLE`) etkinleştirebilirsiniz.
- **Tek Tık Güncelleyici:** Windows'ta **Ayarlar → Güncellemeleri kontrol et → Güncellemeyi indir ve kur** ile yeni sürüm otomatik indirilip kurulur.
