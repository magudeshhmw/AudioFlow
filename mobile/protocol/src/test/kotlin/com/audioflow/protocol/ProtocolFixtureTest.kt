package com.audioflow.protocol

import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.int
import kotlinx.serialization.json.jsonArray
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import java.io.File
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertFailsWith
import kotlin.test.assertFalse
import kotlin.test.assertNull
import kotlin.test.assertTrue

/**
 * Runs the shared fixtures in protocol/fixtures — the same files tests/AudioFlow.Tests/ProtocolTests.cs runs —
 * and requires byte-identical canonical output, so the Windows and Android sides agree exactly.
 */
class ProtocolFixtureTest {
    private val dir = File(System.getProperty("audioflow.fixtures") ?: error("audioflow.fixtures not set"))
    private val cases: JsonObject = Json.parseToJsonElement(File(dir, "cases.json").readText()).jsonObject

    private fun fixture(rel: String) = File(dir, rel)
    private fun load(name: String) = ProtocolCodec.parse(fixture("valid/$name.json").readBytes()).message!!

    @Test
    fun validFixturesParseAndMatchCanonicalBytes() {
        var n = 0
        for (c in cases["valid"]!!.jsonArray) {
            val o = c.jsonObject
            val file = o["file"]!!.jsonPrimitive.content
            val r = ProtocolCodec.parse(fixture(file).readBytes())
            assertTrue(r.ok, "$file: ${r.error}")
            assertEquals(o["type"]!!.jsonPrimitive.content, r.message!!.type.wire, file)
            val canon = o["canonical"]!!
            if (canon !is JsonNull) {
                val expected = fixture(canon.jsonPrimitive.content).readText(Charsets.UTF_8).trimEnd('\n')
                val ours = ProtocolCodec.serialize(r.message!!)
                assertEquals(expected, ours, "$file: canonical bytes differ from the C# output")
                val again = ProtocolCodec.parse(ours)
                assertTrue(again.ok, "$file canonical: ${again.error}")
                assertEquals(ours, ProtocolCodec.serialize(again.message!!), "$file: not idempotent")
            }
            n++
        }
        assertEquals(cases["valid"]!!.jsonArray.size, n)
    }

    @Test
    fun invalidFixturesReportExactCodeAndPath() {
        var n = 0
        for (c in cases["invalid"]!!.jsonArray) {
            val o = c.jsonObject
            val (name, input) = if ("synthetic" in o) {
                assertEquals("oversize", o["synthetic"]!!.jsonPrimitive.content)
                "oversize" to oversize(cases["oversize_bytes"]!!.jsonPrimitive.int)
            } else {
                val f = o["file"]!!.jsonPrimitive.content
                f to fixture(f).readBytes()
            }
            val r = ProtocolCodec.parse(input)
            assertFalse(r.ok, "$name parsed but should fail")
            assertEquals(o["code"]!!.jsonPrimitive.content, r.error!!.code.wire, "$name: ${r.error}")
            assertEquals(o["path"]!!.jsonPrimitive.content, r.error!!.path, "$name: ${r.error}")
            n++
        }
        assertEquals(n, cases["invalid"]!!.jsonArray.size)
        assertTrue(n >= 32)
    }

    /** The shared definition: {"pad":"aaa…"} with exactly [size] bytes. */
    private fun oversize(size: Int) = ("{\"pad\":\"" + "a".repeat(size - 10) + "\"}").toByteArray(Charsets.UTF_8)

    @Test
    fun forwardCompatibilityUnknownValuesFallBack() {
        val hello = load("hello").body as Hello
        assertEquals(listOf(Feature.MEDIA_CONTROL, Feature.REMOTE_VOLUME), hello.features)

        val inv = load("inventory_windows").body as Inventory
        assertEquals(DeviceCategory.OTHER, inv.devices[2].category)
        assertEquals(
            listOf(Capability.VOLUME_CONTROL, Capability.MUTE_CONTROL, Capability.BATTERY_STATUS, Capability.CONNECTION_CONTROL, Capability.AUDIO_OUTPUT),
            inv.devices[0].capabilities,
        )
        assertEquals("Écran – Salon \uD83C\uDFA7", inv.devices[2].displayName)

        val bud = (load("inventory_android_partial").body as Inventory).devices[0]
        assertEquals(ConnectionStatus.UNKNOWN, bud.connectionStatus)
        assertNull(bud.batteryLevel, "absent nullable reads as null")
        assertNull(bud.compatibilityNote)
        assertEquals(Platform.ANDROID, bud.platform)

        assertEquals(ReasonCode.OTHER, (load("ack_rejected").body as Ack).reasonCode)
        assertEquals(ErrorCode.OTHER, (load("error").body as ErrorBody).code)
        assertEquals(EventKind.UNKNOWN, (load("event_unknown_kind").body as Event).kind)
        assertEquals(MediaState.UNKNOWN, (load("event_media_session").body as Event).session!!.state)
    }

    @Test
    fun unsupportedActionStillYieldsCommandId() {
        val r = ProtocolCodec.parse(fixture("invalid/command_unknown_action.json").readBytes())
        assertEquals(ParseErrorCode.UNSUPPORTED_ACTION, r.error!!.code)
        assertEquals("cmd-1", r.error!!.commandId)
        assertEquals("m-0003", r.error!!.messageId)
    }

    @Test
    fun serializeRefusesInvalidMessages() {
        val dev = (load("inventory_windows").body as Inventory).devices[0]
        val noCaps = dev.copy(capabilities = listOf(Capability.AUDIO_OUTPUT))
        assertFailsWith<ProtocolException> { ProtocolCodec.serialize(Envelope(1, "m-1", 0, "pc-1", Event(EventKind.DEVICE_CHANGED, device = noCaps))) }
        assertFailsWith<ProtocolException> { ProtocolCodec.serialize(Envelope(1, "m-1", 0, "pc-1", Ack("c-1", AckStatus.COMPLETED, ReasonCode.BUSY, null))) }
        assertFailsWith<ProtocolException> { ProtocolCodec.serialize(Envelope(1, "bad id", 0, "pc-1", Heartbeat(1, 1))) }
        assertFailsWith<ProtocolException> {
            ProtocolCodec.serialize(Envelope(1, "m-1", 0, "pc-1", Command("c-1", CommandAction.MEDIA_PLAY, CommandTarget.device("pc/1"))))
        }
        assertFailsWith<ProtocolException> { ProtocolCodec.serialize(Envelope(1, "m-1", 0, "pc-1", Event(EventKind.UNKNOWN))) }
    }

    @Test
    fun builtMessagesRoundTrip() {
        val bodies = listOf(
            Hello("Phone", Platform.ANDROID, "0.1.0", listOf(1), listOf(Feature.SYNCHRONIZED_RENDERING, Feature.MEDIA_CONTROL)),
            Command("c-1", CommandAction.SET_VOLUME, CommandTarget.device("pc/a"), level = 0),
            Command("c-2", CommandAction.SET_MUTE, CommandTarget.device("pc/a"), muted = false),
            Command("c-3", CommandAction.REFRESH_INVENTORY, CommandTarget.NONE),
            Ack("c-1", AckStatus.FAILED, ReasonCode.DEVICE_UNAVAILABLE, "Turned off"),
            Event(EventKind.STREAM_STATE, stream = StreamInfo("s", "pc/a", StreamState.STALLED, 0, 3, null, Audible.REPORTED_SILENT)),
            Heartbeat(0, 0),
            ErrorBody(ErrorCode.TOO_LARGE, null, null),
        )
        for (b in bodies) {
            val json = ProtocolCodec.serialize(Envelope(1, "m-x", 1766050000000, "android-1", b))
            val r = ProtocolCodec.parse(json)
            assertTrue(r.ok, "${b.type}: ${r.error}")
            assertEquals(json, ProtocolCodec.serialize(r.message!!))
        }
    }

    /** Optional: AUDIOFLOW_EXTRA_MESSAGE=<file> checks a message produced elsewhere (e.g. `afpoc inventory --json`) round-trips byte for byte. */
    @Test
    fun externalMessageRoundTripsIfProvided() {
        val path = System.getenv("AUDIOFLOW_EXTRA_MESSAGE") ?: return
        val text = File(path).readText(Charsets.UTF_8).trimEnd('\r', '\n')
        val r = ProtocolCodec.parse(text)
        assertTrue(r.ok, "external message: ${r.error}")
        assertEquals(text, ProtocolCodec.serialize(r.message!!), "external message: canonical bytes differ")
        println("external message ok: ${r.message!!.type.wire}, ${text.length} chars")
    }

    @Test
    fun versionNegotiation() {
        assertEquals(1, ProtocolCodec.negotiate(listOf(2, 1)))
        assertEquals(1, ProtocolCodec.negotiate(listOf(1)))
        assertNull(ProtocolCodec.negotiate(listOf(2, 3)))
        assertNull(ProtocolCodec.negotiate(emptyList()))
    }
}
