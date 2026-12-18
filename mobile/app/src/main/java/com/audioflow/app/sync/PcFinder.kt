package com.audioflow.app.sync

import java.net.DatagramPacket
import java.net.DatagramSocket
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import java.net.SocketTimeoutException

/** A PC running AudioFlow, found on this Wi-Fi. */
data class FoundPc(val name: String, val host: String, val port: Int, val nodeId: String)

/**
 * Finds AudioFlow PCs on the local network: broadcasts "AUDIOFLOW-DISCOVER 1" to UDP 47821 and collects
 * answers for [timeoutMs]. Needs no permission beyond Internet. Trust still comes from pairing (the
 * 6-digit code), not from this answer. Blocking: call from a background thread.
 */
object PcFinder {
    const val PORT = 47821
    private const val REQUEST = "AUDIOFLOW-DISCOVER 1"

    fun find(timeoutMs: Int = 2500): List<FoundPc> {
        val found = LinkedHashMap<String, FoundPc>()
        DatagramSocket().use { s ->
            s.broadcast = true
            s.soTimeout = 300
            val msg = REQUEST.toByteArray()
            val targets = broadcastAddresses() + InetAddress.getByName("255.255.255.255")
            val end = System.currentTimeMillis() + timeoutMs
            var nextSend = 0L
            val buf = ByteArray(512)
            while (System.currentTimeMillis() < end) {
                if (System.currentTimeMillis() >= nextSend) {
                    for (t in targets) runCatching { s.send(DatagramPacket(msg, msg.size, t, PORT)) }
                    nextSend = System.currentTimeMillis() + 800
                }
                val p = DatagramPacket(buf, buf.size)
                try { s.receive(p) } catch (_: SocketTimeoutException) { continue }
                parse(String(p.data, 0, p.length, Charsets.UTF_8), p.address.hostAddress ?: continue)?.let { found[it.nodeId] = it }
            }
        }
        return found.values.toList()
    }

    /** "AUDIOFLOW-PC 1 <port> <node id> <name…>" → FoundPc. */
    fun parse(answer: String, host: String): FoundPc? {
        val parts = answer.trim().split(' ', limit = 5)
        if (parts.size < 5 || parts[0] != "AUDIOFLOW-PC" || parts[1] != "1") return null
        val port = parts[2].toIntOrNull()?.takeIf { it in 1..65535 } ?: return null
        val node = parts[3].takeIf { it.length in 3..64 } ?: return null
        return FoundPc(parts[4].take(64), host, port, node)
    }

    private fun broadcastAddresses(): List<InetAddress> = runCatching {
        NetworkInterface.getNetworkInterfaces().toList()
            .filter { it.isUp && !it.isLoopback }
            .flatMap { it.interfaceAddresses }
            .filter { it.address is Inet4Address }
            .mapNotNull { it.broadcast }
    }.getOrDefault(emptyList())
}
