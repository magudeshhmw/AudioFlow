package com.audioflow.app.sync

import com.audioflow.app.audio.AudioPacket
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class PcFinderTest {
    @Test fun parsesThePcsAnswer_withSpacesInTheName() {
        val pc = PcFinder.parse("AUDIOFLOW-PC 1 47820 pc-d97db13f7271 LAPTOP OF MINE", "192.168.1.20")!!
        assertEquals(FoundPc("LAPTOP OF MINE", "192.168.1.20", 47820, "pc-d97db13f7271"), pc)
    }

    @Test fun ignoresOtherAnswers() {
        assertNull(PcFinder.parse("HELLO 1 47820 x y", "1.2.3.4"))
        assertNull(PcFinder.parse("AUDIOFLOW-PC 2 47820 pc-x name", "1.2.3.4"))
        assertNull(PcFinder.parse("AUDIOFLOW-PC 1 99999 pc-x name", "1.2.3.4"))
        assertNull(PcFinder.parse("AUDIOFLOW-PC 1 47820", "1.2.3.4"))
    }

    /** Same bytes as the C# PhoneAudioPacket.Build: the PC must read what the phone sends. */
    @Test fun audioPacketLayout() {
        val b = AudioPacket.build(7, 48000, 2, shortArrayOf(1, -2, 300, 0), 4)
        assertArrayEquals(byteArrayOf('A'.code.toByte(), 'F'.code.toByte(), 'A'.code.toByte(), '1'.code.toByte(),
            7, 0, 0, 0, 0x80.toByte(), 0xBB.toByte(), 0, 0, 2, 1, 0, 0,
            1, 0, 0xFE.toByte(), 0xFF.toByte(), 0x2C, 0x01, 0, 0), b)
    }
}
