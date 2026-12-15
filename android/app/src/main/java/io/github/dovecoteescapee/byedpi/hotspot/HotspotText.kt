package io.github.dovecoteescapee.byedpi.hotspot

// Paired strings keep every product-owned message reviewable in both languages.
object HotspotText {
    fun text(language: String, english: String, turkish: String) = if (language == "tr") turkish else english
    fun phase(language: String, phase: SessionPhase): String {
        val pair = when (phase) {
            SessionPhase.STOPPED -> "Ready to start" to "Başlatmaya hazır"
            SessionPhase.WAIT_MOBILE -> "Waiting for mobile data" to "Mobil veri bekleniyor"
            SessionPhase.CREATE_HOTSPOT -> "Creating hotspot" to "Erişim noktası oluşturuluyor"
            SessionPhase.START_FORWARDER -> "Starting forwarding" to "İletim başlatılıyor"
            SessionPhase.READY -> "Hotspot ready • PC check needed" to "Erişim noktası hazır • PC kontrolü gerekli"
            SessionPhase.STOPPING -> "Stopping safely" to "Güvenli şekilde durduruluyor"
            SessionPhase.FAILED -> "Sharing stopped — action needed" to "Paylaşım durdu — işlem gerekli"
        }
        return text(language, pair.first, pair.second)
    }
    fun error(language: String, code: String): String {
        val pair = when (code) {
            "WIFI_LOST" -> "Wi-Fi Direct disconnected. Enable Wi-Fi and start again." to "Wi-Fi Direct bağlantısı kesildi. Wi-Fi'ı açıp yeniden başlatın."
            "WIFI_OFF" -> "Wi-Fi is off. Enable it in phone settings." to "Wi-Fi kapalı. Telefon ayarlarından açın."
            "MOBILE_LOST", "MOBILE_UNAVAILABLE", "MOBILE_REQUEST" -> "Mobile data is unavailable. Check signal, mobile data and your data SIM, then retry." to "Mobil veri kullanılamıyor. Sinyali, mobil veriyi ve veri SIM'ini kontrol edip tekrar deneyin."
            "UPSTREAM_WIFI_UNAVAILABLE" -> "No active Wi-Fi internet connection was found for Wi-Fi Repeater mode. Connect your phone to a Wi-Fi network first, or switch upstream back to Mobile Data." to "Wi-Fi Tekrarlayıcı modu için etkin bir Wi-Fi internet bağlantısı bulunamadı. Önce telefonunuzu bir Wi-Fi ağına bağlayın veya kaynağı Mobil Veri olarak değiştirin."
            "UPSTREAM_VPN_UNAVAILABLE" -> "No active default internet / VPN route was found on this phone. Check your VPN or mobile data and retry." to "Bu telefonda etkin bir varsayılan internet / VPN rotası bulunamadı. VPN'inizi veya mobil veriyi kontrol edip tekrar deneyin."
            "BATTERY_LOW" -> "Sharing stopped automatically by the low-battery guard. Plug in a charger or adjust the threshold in Settings." to "Düşük pil koruması nedeniyle paylaşım otomatik durduruldu. Şarj kablosu takın veya Ayarlar'dan eşiği değiştirin."
            "DATA_LIMIT" -> "Sharing stopped automatically because the session data limit was reached." to "Oturum veri sınırına ulaşıldığı için paylaşım otomatik durduruldu."
            "IDLE_TIMEOUT" -> "Sharing stopped automatically because no devices were connected within the idle timeout." to "Boşta kalma süresi boyunca bağlı cihaz olmadığı için paylaşım otomatik durduruldu."
            "USB_TETHER_OFF" -> "Android USB Tethering is not active. Plug in your USB cable, enable USB tethering in phone Settings, then tap Start again." to "Android USB İnternet Paylaşımı etkin değil. USB kablosunu takın, telefon Ayarları'ndan USB internet paylaşımını açıp tekrar Başlat'a dokunun."
            "USB_TETHER_LOST" -> "USB cable disconnected or USB Tethering turned off." to "USB kablosu çıkarıldı veya USB internet paylaşımı kapatıldı."
            "WIFI_PERMISSION" -> "Nearby Wi-Fi permission is required. Allow it in app settings, then retry." to "Yakındaki Wi-Fi izni gerekiyor. Uygulama ayarlarından izin verip tekrar deneyin."
            "WIFI_UNSUPPORTED", "WIFI_INIT", "WIFI_SERVICE" -> "Wi-Fi Direct is unavailable. Check Wi-Fi, then retry." to "Wi-Fi Direct kullanılamıyor. Wi-Fi'ı kontrol edip tekrar deneyin."
            "GROUP_CONFLICT" -> "Another sharing app owns Wi-Fi Direct. Stop its sharing before starting FCarriers." to "Başka bir paylaşım uygulaması Wi-Fi Direct'i kullanıyor. FCarriers'i başlatmadan önce onun paylaşımını durdurun."
            "NO_GROUP" -> "No existing group was found. Use normal Wi-Fi hotspot mode." to "Mevcut bir grup bulunamadı. Normal Wi-Fi erişim noktası modunu kullanın."
            "GROUP_TIMEOUT" -> "Hotspot setup timed out. Try Auto band and stop other sharing apps." to "Erişim noktası kurulumu zaman aşımına uğradı. Otomatik bandı deneyip diğer paylaşım uygulamalarını durdurun."
            "GROUP_BAND", "GROUP_CREATE" -> "This hotspot could not start. Try Auto band, check Wi-Fi and stop other sharing apps." to "Bu erişim noktası başlatılamadı. Otomatik bandı deneyin, Wi-Fi'ı kontrol edin ve diğer paylaşım uygulamalarını durdurun."
            "ENGINE_EXIT", "ENGINE_START" -> "Forwarding failed. Stop other sharing apps and retry; copy diagnostics if it repeats." to "İletim başarısız oldu. Diğer paylaşım uygulamalarını durdurup tekrar deneyin; tekrarlanırsa tanılama bilgilerini kopyalayın."
            else -> "Check the connection and retry. Technical details are available in Diagnostics." to "Bağlantıyı kontrol edip tekrar deneyin. Teknik ayrıntılar Tanılama bölümünde bulunur."
        }
        return text(language, pair.first, pair.second)
    }
}
