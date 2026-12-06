package io.github.dovecoteescapee.byedpi.core

import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock

class ByeDpiProxy {
    companion object {
        init {
            System.loadLibrary("byedpi")
        }
    }

    private val mutex = Mutex()
    private var fd = -1

    external fun setMobileNetwork(handle: Long)
    external fun setUseDefaultRoute(enable: Boolean)

    suspend fun prepareProxy(preferences: ByeDpiProxyPreferences): Boolean =
        createSocket(preferences) >= 0

    fun runPreparedProxy(): Int = jniStartProxy(fd)

    suspend fun startProxy(preferences: ByeDpiProxyPreferences): Int {
        val fd = createSocket(preferences)
        if (fd < 0) {
            return -1
        }
        return jniStartProxy(fd)
    }

    suspend fun stopProxy(): Int {
        mutex.withLock {
            if (fd < 0) {
                throw IllegalStateException("Proxy is not running")
            }

            val result = jniStopProxy(fd)
            if (result == 0) {
                fd = -1
            }
            return result
        }
    }

    private suspend fun createSocket(preferences: ByeDpiProxyPreferences): Int =
        mutex.withLock {
            if (fd >= 0) {
                throw IllegalStateException("Proxy is already running")
            }

            val fd = createSocketFromPreferences(preferences)
            if (fd < 0) {
                return -1
            }
            this.fd = fd
            fd
        }

    private fun createSocketFromPreferences(preferences: ByeDpiProxyPreferences) =
        when (preferences) {
            is ByeDpiProxyCmdPreferences -> jniCreateSocketWithCommandLine(preferences.args)
        }

    private external fun jniCreateSocketWithCommandLine(args: Array<String>): Int

    private external fun jniStartProxy(fd: Int): Int

    private external fun jniStopProxy(fd: Int): Int
}
