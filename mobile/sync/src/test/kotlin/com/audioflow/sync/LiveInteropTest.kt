package com.audioflow.sync

import com.audioflow.protocol.Ack
import com.audioflow.protocol.AckStatus
import com.audioflow.protocol.Capability
import com.audioflow.protocol.Command
import com.audioflow.protocol.CommandAction
import com.audioflow.protocol.CommandTarget
import com.audioflow.protocol.CompatibilityStatus
import com.audioflow.protocol.ConnectionStatus
import com.audioflow.protocol.ConnectionType
import com.audioflow.protocol.DeviceCategory
import com.audioflow.protocol.DeviceRecord
import com.audioflow.protocol.Hello
import com.audioflow.protocol.Inventory
import com.audioflow.protocol.Platform
import com.audioflow.protocol.ReasonCode
import org.junit.Assume.assumeTrue
import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertTrue

/**
 * Kotlin client ↔ C# server over real TLS on this machine. Runs only when build/run-sync-interop.ps1 starts the
 * C# host (tests/AudioFlow.Sync.InteropHost) and sets AUDIOFLOW_SYNC_PORT / AUDIOFLOW_SYNC_DIR.
 */
class LiveInteropTest {
    private val port = System.getenv("AUDIOFLOW_SYNC_PORT")?.toIntOrNull()
    private val dir = System.getenv("AUDIOFLOW_SYNC_DIR")?.let(::File)

    @Test
    fun pairReconnectExchangeAndCommand() {
        assumeTrue("C# interop host not running", port != null && dir != null)
        val key = SoftwareIdentityKey.generate()
        val node = "ph-00000000beef"

        var phoneCode = ""
        val pin = SyncClient(key, node, "Kotlin test phone").use { c -> c.pair("127.0.0.1", port!!, { phoneCode = it; true }) }
        val pcCode = File(dir, "code.txt").readText().trim()
        println("codes: phone=$phoneCode pc=$pcCode")
        assertEquals(pcCode, phoneCode, "Kotlin and C# computed the same 6-digit code")

        SyncClient(key, node, "Kotlin test phone").use { c ->
            c.authenticate("127.0.0.1", port!!, pin)
            val hello = c.receive()!!
            assertTrue(hello.body is Hello, "PC speaks first with hello")
            assertEquals(pin.nodeId, hello.from)
            c.send(Hello("Kotlin test phone", Platform.ANDROID, "0.4.0", listOf(1), emptyList()))
            val rec = DeviceRecord("$node/builtin-speaker", node, Platform.ANDROID, "Test speaker", null, null, DeviceCategory.BUILT_IN_SPEAKER,
                ConnectionType.BUILT_IN, ConnectionStatus.CONNECTED, null, null, null, listOf(Capability.AUDIO_OUTPUT), 1L,
                CompatibilityStatus.SUPPORTED, null)
            c.send(Inventory(1, true, listOf(rec), emptyList()))
            c.send(Command("cmd-k1", CommandAction.SET_VOLUME, CommandTarget.device("${pin.nodeId}/anything"), level = 30))
            var ack: Ack? = null
            while (ack == null) { val e = c.receive() ?: break; if (e.body is Ack) ack = e.body as Ack }
            assertEquals("cmd-k1", ack!!.commandId)
            assertEquals(AckStatus.REJECTED, ack.status, "the interop host never pretends to change volume")
            assertEquals(ReasonCode.NOT_SUPPORTED_BY_DEVICE, ack.reasonCode)
        }
        Thread.sleep(500)
        val log = File(dir, "received.txt").readText()
        println("host received: " + log.lines().joinToString(" | "))
        assertTrue(log.contains("inventory 1 device(s) $node/builtin-speaker"), log)

        // A different PC key at the same address must fail the pin before anything is sent.
        val forged = pin.copy(spkiSha256 = ByteArray(32))
        assertFailsWith<Exception> { SyncClient(key, node, "x").use { it.authenticate("127.0.0.1", port!!, forged) } }
    }
}
