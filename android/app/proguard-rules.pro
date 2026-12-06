# Keep JNI native bridge methods and class name intact under R8 minification.
-keep class io.github.dovecoteescapee.byedpi.core.ByeDpiProxy {
    public *;
    private native *;
}

# Keep CLI SOCKS5 UDP diagnostic entry point runnable via app_process.
-keep class io.github.dovecoteescapee.byedpi.hotspot.ProxyProbe {
    public static void main(java.lang.String[]);
}
