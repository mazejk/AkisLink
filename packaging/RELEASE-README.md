# AkisLink 2.0.0-preview.2

Saved local release preview, 2026-10-01. Development can continue without changing this snapshot.

## English

Install **AkisLink-2.0.0-preview.2.apk** on the phone and run **AkisLink-2.0.0-preview.2-windows-x64.exe** on the PC. The phone package is `app.akislink.hotspot.release`, separately signed from the earlier development app. Both can coexist; stop sharing in the older app and PdaNet first. The release has its own settings and generated Wi-Fi password.

1. Disconnect the old Windows client.
2. Enable phone mobile data and Wi-Fi, open AkisLink and start sharing.
3. Join the displayed Wi-Fi network on the PC with the displayed password.
4. Open the EXE, enter the matching network name, and select Connect. Allow the Windows administrator prompt.
5. Select Check internet, then try your apps.

**Default** forwards mobile traffic with DPI bypass off. Choose **Default + DPI Bypass** on the phone to add the tested OOB method for restricted platforms. Custom methods are in Advanced. Both apps have visible English/Türkçe controls; switching language preserves draft edits. Hotspot name, password and band are changed on the phone while sharing is stopped. Connection settings saved on Windows take effect after reconnecting; language/theme apply immediately.

The Windows interface has a borderless window, light/dark/system themes, matching tray popup and one Connect/Cancel/Disconnect button. Close hides to the tray by default; Disconnect stops routing. Quit and stop routing stops the tracked helper. With Close to tray disabled, closing stops routing and exits. Windows controls its own administrator/security prompts.

Windows 10/11 x64 with Windows PowerShell 5.1 and .NET Framework 4.8 is required. No SDK, project folder, commands or separate engine download is needed. The EXE packages the WPF/PowerShell interface and sing-box engine and verifies its embedded files before launch. Versioned files live in `%LOCALAPPDATA%\AkisLink\Releases`, settings/logs in `%LOCALAPPDATA%\AkisLink\Runtime`. The GUI runs without administrator privileges; routing requires UAC. This EXE has no Authenticode publisher signature. The APK uses a persistent private release key; its public certificate is included. The existing certificate's subject retains the earlier project name for signing continuity.

This preview supports Wi-Fi Direct, cellular TCP/UDP forwarding, optional DPI bypass, public DoH and IPv4 by default. Android requires 10+ and ARM64; hardware testing so far is limited to the Xiaomi 14T Pro. The latest release has build/lint and configuration tests; it still needs an installation and end-to-end check on the phone. The earlier development transport passed short HTTPS/UDP probes.

Still unverified: carrier sharing accounting, sustained/screen-off stability, real game/voice performance, GSBWIFI/eduroam compatibility and general IPv6 support. Disconnect before joining campus Wi-Fi. USB remains an ADB TCP diagnostic. No raw-IP/inbound/ICMP forwarding or seamless failover is claimed. A successful internet test does not prove carrier billing behavior or all application protocols.

To remove, disconnect and quit, then delete the EXE. Cached Releases files can be removed; removing Runtime also deletes preferences/logs. No Windows background service is installed. Uninstall the phone app normally. Keep the source archives and notices with redistributed binaries.

## Türkçe

Telefona **AkisLink-2.0.0-preview.2.apk** dosyasını kurun; PC'de **AkisLink-2.0.0-preview.2-windows-x64.exe** dosyasını çalıştırın. Telefon paketi `app.akislink.hotspot.release` olup eski geliştirme uygulamasından ayrıdır. İkisi birlikte bulunabilir; önce eski uygulamanın ve PdaNet'in paylaşımını durdurun. Yeni uygulamanın ayarları ve oluşturulan Wi-Fi parolası ayrıdır.

1. Eski Windows istemcisinin bağlantısını kesin.
2. Telefonda mobil veriyi ve Wi-Fi'ı açın; AkisLink'te paylaşımı başlatın.
3. PC'den gösterilen Wi-Fi ağına, gösterilen parolayla katılın.
4. EXE'yi açın, aynı ağ adını girip Bağlan'a tıklayın; Windows yönetici isteğine izin verin.
5. İnterneti kontrol et'i kullanın, ardından uygulamalarınızı deneyin.

**Varsayılan**, DPI engel aşma kapalıyken mobil trafiği iletir. Kısıtlı platformlar için test edilmiş OOB yöntemini eklemek üzere telefonda **Varsayılan + DPI engel aşma** seçin. Özel yöntemler Gelişmiş bölümündedir. İki uygulamada da English/Türkçe görünürdür; dil değiştirmek taslakları silmez. Wi-Fi adı, parola ve bant telefonda paylaşım dururken değiştirilir. PC bağlantı ayarları yeniden bağlanınca, dil/tema hemen uygulanır.

Windows arayüzü çerçevesiz pencere, açık/koyu/sistem teması, uyumlu tepsi menüsü ve tek Bağlan/İptal/Bağlantıyı kes düğmesi kullanır. Kapatmak varsayılan olarak tepsiye gizler. Bağlantıyı kes yönlendirmeyi durdurur; Çık ve yönlendirmeyi durdur izlenen yardımcıyı durdurur. Tepsiye gizleme kapalıysa pencereyi kapatmak yönlendirmeyi durdurup çıkar. Yönetici/güvenlik isteklerini Windows gösterir.

Windows 10/11 x64, Windows PowerShell 5.1 ve .NET Framework 4.8 gerekir. SDK, proje klasörü veya ayrı motor indirmesi gerekmez. EXE WPF/PowerShell arayüzünü ve motoru içerir; başlarken dosyalarını doğrular. Dosyalar `%LOCALAPPDATA%\AkisLink\Releases`, ayarlar/günlükler `%LOCALAPPDATA%\AkisLink\Runtime` altında kalır. GUI yönetici olarak çalışmaz; yönlendirme UAC gerektirir. EXE'nin Authenticode yayıncı imzası yoktur. APK kalıcı özel sürüm anahtarıyla imzalıdır; açık sertifika eklenmiştir. İmza devamlılığı için mevcut sertifikanın eski proje adı korunmuştur.

Android 10+ ve ARM64 gerekir. Donanım denemeleri şimdiye kadar Xiaomi 14T Pro ile sınırlıdır. Bu sürümün derleme/lint ve ayar testleri yapılır; telefona kurulum ve uçtan uca deneme hâlâ gerekir. Önceki geliştirme sürümü kısa HTTPS/UDP kontrollerini geçti.

Operatör paylaşım kotası, uzun süreli/ekran kapalı kararlılık, oyun/ses performansı, GSBWIFI/eduroam uyumu ve genel IPv6 desteği henüz doğrulanmadı. Kampüs Wi-Fi'ına geçmeden önce bağlantıyı kesin. USB hâlâ ADB TCP tanılamasıdır. Başarılı internet kontrolü operatör kotasını veya tüm uygulamaları doğrulamaz.

Kaldırmak için bağlantıyı kesin, çıkın ve EXE'yi silin. Releases önbelleği silinebilir; Runtime silinirse tercihler ve günlükler de silinir. Kurulu Windows servisi yoktur. Telefon uygulamasını normal şekilde kaldırın. Yeniden dağıtırken kaynak arşivlerini ve lisansları da saklayın.
