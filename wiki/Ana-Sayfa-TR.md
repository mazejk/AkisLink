# FCarriers Wiki (Türkçe)

> **[English Wiki Home →](Home.md)** • **Geliştirici:** [mazejk](https://github.com/mazejk) • **Son Sürüm:** [v3.2.0](https://github.com/mazejk/FCarriers/releases/latest) • **Lisans:** GPL-3.0

**FCarriers**, **Android** telefonunuzun internetini (mobil veri, Wi-Fi veya telefondaki aktif VPN) root gerektirmeden **Wi-Fi Direct**, **USB Doğrudan (ADB'siz)** veya **USB ADB** üzerinden **Windows** bilgisayarınıza ve diğer cihazlara (**iPhone, iPad, Mac, Linux, PlayStation, Xbox, Nintendo Switch, Akıllı TV**) paylaşan ücretsiz, açık kaynaklı bir internet paylaşım çözümüdür. **Uzak bir VPN sunucusu kullanılmaz**; isteğe bağlı **ByeDPI** engel aşma motoru doğrudan telefonunuzda çalışır.

---

## FCarriers Nasıl Çalışır?

```mermaid
flowchart LR
    subgraph PC["Windows PC / Diğer Cihazlar"]
        A["Uygulamalar, Oyunlar ve Ses"] --> B["FCarriers Masaüstü<br/>(TUN Bağdaştırıcısı veya Sistem Proxy)"]
        O["iPhone / Mac / Konsol / TV<br/>(Uygulama Gerekmez)"]
    end

    subgraph Link["Yerel Bağlantı (Bulut Sunucusu Yok)"]
        W["Wi-Fi Direct (192.168.49.1)<br/>USB Doğrudan RNDIS (ADB'siz)<br/>USB Kablo (ADB UoT v2)"]
    end

    subgraph Phone["Android Telefon (Root Gerekmez)"]
        P1["SOCKS5 :1080<br/>(ByeDPI + 512 KB UDP)"]
        P2["HTTP / PAC / Portal :8080<br/>(Apple .mobileconfig)"]
        U["Telefon İnternet Kaynağı<br/>Mobil Veri / Wi-Fi / Aktif VPN"]
        P2 --> P1 --> U
    end

    B --> W --> P1
    O --> W --> P2
    U --> I(("İnternet"))
```

### Öne Çıkan Özellikler

| Özellik | Açıklama |
| --- | --- |
| **Root Gerektirmeyen Android** | Android 10+ (ARM64, 16 KB hizalı). Root veya harici sunucu gerekmez. |
| **3 Bağlantı Yöntemi** | **Wi-Fi Erişim Noktası** (tek tık Wi-Fi'a katıl + QR), **USB Doğrudan (ADB'siz — en hızlı)**, **USB ADB (TCP + UDP)**. |
| **3 İnternet Kaynağı** | **Mobil Veri**, **Wi-Fi Tekrarlayıcı** (otel/yurt Wi-Fi paylaşımı) veya **Aktif Telefon VPN'i** (WireGuard / WARP / OpenVPN). |
| **Uygulamasız Çoklu Cihaz** | Dahili `:8080` HTTP/HTTPS proxy, Otomatik Proxy (`proxy.pac`), kurulum sayfası ve tek dokunuşlu Apple `.mobileconfig` profili. |
| **Kesintisiz Canlı DPI Değişimi** | Paylaşım açıkken Wi-Fi veya USB bağlantısını kesmeden ~100 ms içinde DPI ön ayarını değiştirin. |
| **SplitWire Çift Ağ Modu** | Sadece seçtiğiniz uygulamaları (örn. Discord veya tarayıcılar) telefondan yönlendirin; oyunlarınız ve diğer uygulamalarınız ev internetinde kalsın. |
| **Basit ve Gelişmiş Mod** | İlk açılış kurulum sihirbazı, sade günlük dil sunan **Basit Mod**, uzmanlar için **Gelişmiş Mod**, adlandırılmış profiller + JSON yedekleme ve tek tık güncelleyici. |
| **Yönetici İzni Gerektirmeyen Seçenek** | İsteğe bağlı Arka Plan Hizmeti tekrarlayan UAC onaylarını kaldırır; kilitli okul/iş PC'leri için **Yalnızca Sistem Proxy** modu yönetici izni olmadan çalışır. |

---

## Türkçe Rehber Dizini

1. **[Hızlı Başlangıç](Hizli-Baslangic-TR.md)** — İndirme, kurulum, ilk açılış sihirbazı, pil ayarları ve 2 dakikada bağlanma.
2. **[Bağlantı Modları ve Diğer Cihazlar](Baglanti-Modlari-ve-Cihazlar-TR.md)** — Wi-Fi vs USB Doğrudan vs USB ADB, TUN vs Sistem Proxy, Wi-Fi Tekrarlayıcı, VPN paylaşımı ve iPhone/Mac/Konsol/TV kurulumu.
3. **[DPI Engel Aşma, SplitWire ve Performans](DPI-SplitWire-ve-Performans-TR.md)** — Canlı ön ayar değişimi, operatör strateji testi, SplitWire çift ağ modu, Oyun ön ayarı, Bağlantı Stabilizasyonu, profiller ve otomasyon.
4. **[Sorun Giderme ve Sık Sorulan Sorular](Sorun-Giderme-ve-SSS-TR.md)** — Tüm Windows/Android hata kodları, Ağ Doktoru, Xiaomi/Samsung arka plan ayarları, `eduroam`/`GSBWIFI` ve gizlilik yanıtları.

*Geliştirici / kaynak koddan derleme belgeleri için: **[Building from Source (EN)](Building-from-Source.md)**.*
