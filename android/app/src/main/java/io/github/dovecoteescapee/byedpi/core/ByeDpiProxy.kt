package io.github.dovecoteescapee.byedpi.core

import kotlinx.coroutines.sync.Mutex

class ByeDpiProxy {
    companion object {
        val engineLock = Mutex()

        init {
            System.loadLibrary("byedpi")
        }
    }

    private val stateLock = Any()
    private var fd = -1
    private var eventLoopStarted = false

    external fun setMobileNetwork(handle: Long)
    external fun setUseDefaultRoute(enable: Boolean)
    external fun setBlockAds(enable: Boolean)
    external fun getBlockedAdsCount(): Long
    external fun resetBlockedAdsCount()

    suspend fun prepareProxy(preferences: ByeDpiProxyPreferences): Boolean =
        createSocket(preferences) >= 0

    fun runPreparedProxy(): Int {
        val targetFd = synchronized(stateLock) {
            if (fd < 0) return -1
            eventLoopStarted = true
            fd
        }
        return try {
            jniStartProxy(targetFd)
        } finally {
            synchronized(stateLock) {
                if (fd == targetFd) {
                    fd = -1
                    eventLoopStarted = false
                }
            }
        }
    }

    suspend fun startProxy(preferences: ByeDpiProxyPreferences): Int {
        if (!prepareProxy(preferences)) {
            return -1
        }
        return runPreparedProxy()
    }

    suspend fun stopProxy(): Int {
        val (targetFd, wasStarted) = synchronized(stateLock) {
            if (fd < 0) return 0
            val currentFd = fd
            val started = eventLoopStarted
            fd = -1
            eventLoopStarted = false
            currentFd to started
        }
        return if (wasStarted) {
            jniStopProxy(targetFd)
        } else {
            jniAbortPreparedSocket(targetFd)
            0
        }
    }

    private fun createSocket(preferences: ByeDpiProxyPreferences): Int =
        synchronized(stateLock) {
            if (fd >= 0) {
                throw IllegalStateException("Proxy is already running")
            }

            val created = createSocketFromPreferences(preferences)
            if (created < 0) {
                return -1
            }
            fd = created
            eventLoopStarted = false
            created
        }

    private fun createSocketFromPreferences(preferences: ByeDpiProxyPreferences) =
        when (preferences) {
            is ByeDpiProxyCmdPreferences -> jniCreateSocketWithCommandLine(preferences.args)
        }

    private external fun jniCreateSocketWithCommandLine(args: Array<String>): Int

    private external fun jniStartProxy(fd: Int): Int

    private external fun jniAbortPreparedSocket(fd: Int)

    private external fun jniStopProxy(fd: Int): Int
}
