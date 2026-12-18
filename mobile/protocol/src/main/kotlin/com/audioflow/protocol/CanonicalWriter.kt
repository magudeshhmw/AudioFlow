package com.audioflow.protocol

/**
 * Minimal JSON writer for the canonical form of PROTOCOL.md §1: compact, fields in written order, only the
 * mandatory escapes. Must stay byte-identical to src/AudioFlow.Protocol/CanonicalWriter.cs.
 */
internal class CanonicalWriter {
    private val sb = StringBuilder(512)
    private var needComma = false

    fun beginObject() { separator(); sb.append('{'); needComma = false }
    fun endObject() { sb.append('}'); needComma = true }
    fun beginArray() { separator(); sb.append('['); needComma = false }
    fun endArray() { sb.append(']'); needComma = true }

    fun name(name: String): CanonicalWriter {
        separator()
        writeString(name)
        sb.append(':')
        needComma = false
        return this
    }

    fun string(v: String) { separator(); writeString(v); needComma = true }
    fun number(v: Long) { separator(); sb.append(v.toString()); needComma = true }
    fun bool(v: Boolean) { separator(); sb.append(if (v) "true" else "false"); needComma = true }
    fun nul() { separator(); sb.append("null"); needComma = true }

    fun stringOrNull(v: String?) = if (v == null) nul() else string(v)
    fun numberOrNull(v: Long?) = if (v == null) nul() else number(v)
    fun boolOrNull(v: Boolean?) = if (v == null) nul() else bool(v)

    override fun toString() = sb.toString()

    private fun separator() {
        if (needComma) sb.append(',')
        needComma = false
    }

    private fun writeString(s: String) {
        sb.append('"')
        for (c in s) {
            when (c) {
                '"' -> sb.append("\\\"")
                '\\' -> sb.append("\\\\")
                '\b' -> sb.append("\\b")
                '\u000C' -> sb.append("\\f")
                '\n' -> sb.append("\\n")
                '\r' -> sb.append("\\r")
                '\t' -> sb.append("\\t")
                else -> if (c.code < 0x20) sb.append("\\u00").append(c.code.toString(16).padStart(2, '0')) else sb.append(c)
            }
        }
        sb.append('"')
    }
}
