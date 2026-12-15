# Hızlı Başlangıç Rehberi (Türkçe)

> **[← Türkçe Ana Sayfa](Ana-Sayfa-TR.md)** • **[English Quick Start](Quick-Start.md)**

2 dakikadan kısa sürede FCarriers ile internete bağlanın.

---

## Gereksinimler

| Platform | Gereksinim |
| --- | --- |
| **Android (Telefon)** | Android 10 (API 29) veya üzeri, 64-bit ARM (`arm64-v8a`). Root gerekmez. |
| **Windows (Bilgisayar)** | Windows 10 veya Windows 11 (64-bit x64). Tek tık kurulum paketi `.NET 10` ve `sing-box` bileşenlerini kendisi içerir — **ekstra kurulum gerekmez**. |
| **Diğer Cihazlar** | Wi-Fi ve HTTP/PAC/SOCKS5 proxy destekleyen her cihaz (iPhone, iPad, Mac, Linux, PlayStation, Xbox, Switch, Akıllı TV). |

---

## 1. Adım: İndirme

En güncel sürümü **[GitHub Releases](https://github.com/mazejk/FCarriers/releases/latest)** sayfasından indirin:

- **Windows (Önerilen — Tek Tık Kurulum):** `FCarriers-3.0.0-setup-x64.exe`
- **Windows (Kurulumsuz / Taşınabilir ZIP):** `FCarriers-3.0.0-windows-portable-x64.zip`
- **Android:** `FCarriers-3.0.0*.apk`

> **Windows SmartScreen Uyarısı:** FCarriers ücretli bir ticari sertifika olmadan açık kaynak olarak derlendiği için Windows ilk çalıştırmada *"Windows kişisel bilgisayarınızı korudu"* uyarısı gösterebilir. **Ek bilgi → Yine de çalıştır** seçeneğine tıklayın. Dilerseniz dosya bütünlüğünü sürüm sayfasındaki `SHA256SUMS.txt` ile doğrulayabilirsiniz.

---

## 2. Adım: Android Kurulumu

1. İndirdiğiniz `.apk` dosyasını telefonunuza kurun.
2. **FCarriers**'i açtığınızda **3 adımlı Kurulum Sihirbazı** karşılar:
   - **Adım 1:** Dil (**English** varsayılan veya **Türkçe**) ve tema seçin.
   - **Adım 2:** **Basit Mod** *(Önerilen — sade ekran, günlük dil)* veya **Gelişmiş Mod** seçin.
   - **Adım 3:** Başlangıç ön ayarını seçin (Standart Wi-Fi, Akıllı Otomatik Engel Aşma veya USB Doğrudan).
3. **Ekran Kapalıyken Kesilmemesi İçin (Önemli):** Uygulamada **Yardım → Pil optimizasyonu ayarlarını aç**'a dokunun ve FCarriers için **Kısıtlanmamış (Unrestricted)** seçeneğini işaretleyin.
4. **Erişim noktasını başlat**'a dokunun (istenirse *Yakındaki Wi-Fi cihazları* iznini onaylayın).
5. 8 haneli kolay Wi-Fi parolanızı kopyalayın (**Mevcut Wi-Fi parolasını kopyala**) veya başka cihazdan okutmak için **Wi-Fi QR kodunu göster**'i kullanın.

---

## 3. Adım: Windows Kurulumu

### Seçenek A — Tek Tık Kurulum Dosyası (Önerilen)
1. `FCarriers-3.0.0-setup-x64.exe` dosyasını çalıştırın (kurulum sihirbazından **Türkçe** veya **English** seçebilirsiniz).
2. **"Arka Plan Yönlendirme Hizmetini kur"** kutusunu işaretli bırakın!
   - Bu sayede **Bağlan / Bağlantıyı kes** tıklamalarında bir daha Windows Yönetici (UAC) onay penceresi çıkmaz.
3. İsterseniz **"Windows açıldığında FCarriers'i sistem tepsisinde başlat"** seçeneğini işaretleyin.

### Seçenek B — Taşınabilir ZIP (Kurulumsuz)
1. `FCarriers-3.0.0-windows-portable-x64.zip` dosyasını bir klasöre çıkarıp `FCarriers.exe`'yi çalıştırın.
2. Taşınabilir modda bağlanırken tek seferlik yönetici onayı istenir (dilerseniz Ayarlar'dan Arka Plan Hizmetini kurabilir veya yönetici izni gerektirmeyen **Sistem Proxy** moduna geçebilirsiniz).

### İlk Açılış Sihirbazı (Windows)
1. **Dil ve Tema** seçin (canlı önizleme).
2. **Basit Mod** veya **Gelişmiş Mod** seçin (sağ üstteki düğmeyle dilediğiniz zaman geçiş yapabilirsiniz).
3. Kullanım ön ayarınızı seçip **Tamamla ve Başla**'ya tıklayın.

---

## 4. Adım: Bağlanma ve Doğrulama

### Wi-Fi ile Bağlanma
1. Telefonda paylaşımı başlatın.
2. Windows'ta FCarriers içinden **Wi-Fi'a katıl…** düğmesine tıklayıp telefondaki 8 haneli parolayı girin (veya Windows Wi-Fi listesinden `DIRECT-FC-FCarriers` ağına katılın).
3. **Bağlan**'a tıklayın.
4. Durum göstergesi yeşil (**Bağlı**) olduğunda **İnterneti test et** (Gelişmiş Mod'da **Ağ Doktoru**) ile bağlantıyı doğrulayın.

### USB Kablo ile Bağlanma (En Hızlı — ADB Gerekmez!)
1. Telefonu veri destekli USB kablosuyla bilgisayara bağlayın.
2. Telefonda **USB Doğrudan / USB Kablo** seçip **Telefon USB İnternet Paylaşımı ayarlarını aç** kısayolundan Android **USB internet paylaşımı**'nı açın.
3. Telefonda **Başlat**'a dokunun, ardından Windows'ta **USB Kablo (Hızlı) / USB Doğrudan** seçip **Bağlan**'a tıklayın.
