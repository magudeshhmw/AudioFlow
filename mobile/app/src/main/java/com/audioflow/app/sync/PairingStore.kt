package com.audioflow.app.sync

import android.content.Context
import androidx.core.content.edit
import com.audioflow.sync.PairingCrypto
import com.audioflow.sync.PinnedPc

/** The one PC this phone is paired with, and where it was last reached. */
class PairingStore(context: Context) {
    private val prefs = context.getSharedPreferences("audioflow_pairing", Context.MODE_PRIVATE)

    data class Saved(val pc: PinnedPc, val host: String, val port: Int)

    fun load(): Saved? {
        val node = prefs.getString("pc_node", null) ?: return null
        val pin = PairingCrypto.fromHex(prefs.getString("pc_pin", null), 32) ?: return null
        val host = prefs.getString("host", null) ?: return null
        return Saved(PinnedPc(node, prefs.getString("pc_name", "PC")!!, pin), host, prefs.getInt("port", 47820))
    }

    fun save(s: Saved) = prefs.edit {
        putString("pc_node", s.pc.nodeId); putString("pc_name", s.pc.name); putString("pc_pin", PairingCrypto.hex(s.pc.spkiSha256))
        putString("host", s.host); putInt("port", s.port)
    }

    fun clear() = prefs.edit { clear() }
}
