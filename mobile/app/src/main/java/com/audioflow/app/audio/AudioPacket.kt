package com.audioflow.app.audio

import java.nio.ByteBuffer
import java.nio.ByteOrder

/**
 * One packet of phone audio (protocol/AUDIO.md): "AFA1" | seq u32 | rate u32 | channels u8 | format u8 (1 = s16le)
 * | reserved u16, then interleaved 16-bit little-endian PCM.
 */
object AudioPacket {
    const val HEADER = 16

    fun build(seq: Int, rate: Int, channels: Int, pcm: ShortArray, samples: Int): ByteArray {
        val b = ByteBuffer.allocate(HEADER + samples * 2).order(ByteOrder.LITTLE_ENDIAN)
        b.put('A'.code.toByte()).put('F'.code.toByte()).put('A'.code.toByte()).put('1'.code.toByte())
        b.putInt(seq).putInt(rate).put(channels.toByte()).put(1).putShort(0)
        for (i in 0 until samples) b.putShort(pcm[i])
        return b.array()
    }
}
