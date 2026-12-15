namespace AkisLink.Core.Localization;

public static class Strings
{
    public static string T(string lang, string en, string tr) =>
        string.Equals(lang, "tr", StringComparison.OrdinalIgnoreCase) ? tr : en;

    public static string RecoveryMessage(string lang, string code) => code switch
    {
        "CLIENT_ALREADY_RUNNING" => T(lang,
            "Another FCarriers session is already running. Disconnect it before starting a new one.",
            "Başka bir FCarriers oturumu zaten çalışıyor. Yenisini başlatmadan önce bağlantıyı kesin."),
        "WIFI_TIMEOUT" => T(lang,
            "Phone Wi-Fi was not joined. Start the phone hotspot, save its password once via Join Wi-Fi… (or join in Windows Wi-Fi), then retry.",
            "Telefon Wi-Fi ağına katılınamadı. Telefon erişim noktasını başlatın, parolasını bir kez Wi-Fi'a katıl… ile kaydedin (veya Windows Wi-Fi'dan katılın) ve tekrar deneyin."),
        "ADB_MISSING" => T(lang,
            "adb.exe was not found for USB mode. Install Android platform-tools or set the ADB path in Settings.",
            "USB modu için adb.exe bulunamadı. Android platform-tools kurun veya Ayarlar'dan ADB yolunu belirtin."),
        "USB_NO_DEVICE" => T(lang,
            "No authorized USB Android phone was found. Plug in the cable, enable USB debugging, accept the prompt on your phone, and retry.",
            "Yetkili USB Android telefonu bulunamadı. Kabloyu takın, USB hata ayıklamayı açın, telefondaki izni onaylayıp tekrar deneyin."),
        "USB_RNDIS_MISSING" => T(lang,
            "No Android USB Tethering adapter was detected. Plug in your USB cable, enable USB Tethering on the phone, start USB Direct in FCarriers, and retry.",
            "Android USB İnternet Paylaşımı bağdaştırıcısı algılanamadı. USB kablosunu takın, telefonda USB internet paylaşımını açın, FCarriers'te USB Doğrudan'ı başlatıp tekrar deneyin."),
        "PHONE_UNREACHABLE" => T(lang,
            "The phone forwarder is unreachable. Start sharing on the phone and check its address and port in Settings.",
            "Telefon ileticisine ulaşılamıyor. Telefonda paylaşımı başlatın ve Ayarlar'dan adres ile bağlantı noktasını kontrol edin."),
        "PHONE_NOT_READY" => T(lang,
            "The phone answered but forwarding is not ready. Restart sharing on the phone and retry.",
            "Telefon yanıt verdi ancak iletim hazır değil. Telefondaki paylaşımı yeniden başlatıp tekrar deneyin."),
        "SSID_INVALID" => T(lang,
            "Enter the Wi-Fi name shown by the phone (up to 32 bytes).",
            "Telefonda gösterilen Wi-Fi adını girin (en fazla 32 bayt)."),
        "ENGINE_MISSING" => T(lang,
            "sing-box.exe is missing from the bin folder.",
            "bin klasöründe sing-box.exe eksik."),
        "START_DENIED" => T(lang,
            "Administrator permission was not granted. Click Connect and allow the Windows prompt, or install the Background Service in Settings.",
            "Yönetici izni verilmedi. Bağlan'a tıklayıp Windows isteğine izin verin veya Ayarlar'dan Arka Plan Hizmetini kurun."),
        "ENGINE_EXIT" => T(lang,
            "The routing engine stopped unexpectedly. Retry or inspect the technical log if it repeats.",
            "Yönlendirme motoru beklenmedik şekilde durdu. Tekrar deneyin veya tekrarlanırsa teknik günlüğü inceleyin."),
        "DATA_LIMIT" => T(lang,
            "Disconnected automatically because the session data limit in Settings was reached.",
            "Ayarlar'daki oturum veri sınırına ulaşıldığı için bağlantı otomatik kesildi."),
        "HTTP_PROXY_UNREACHABLE" => T(lang,
            "Phone HTTP proxy (port 8080) did not respond. Enable HTTP/HTTPS & Auto-Proxy on the phone and start sharing first.",
            "Telefon HTTP proxy'si (port 8080) yanıt vermedi. Önce telefonda HTTP/HTTPS ve Otomatik Proxy'yi açıp paylaşımı başlatın."),
        _ => T(lang,
            "Connection stopped. Check your phone sharing, mobile data, and permissions, then retry.",
            "Bağlantı durdu. Telefon paylaşımını, mobil veriyi ve izinleri kontrol edip tekrar deneyin.")
    };
}
