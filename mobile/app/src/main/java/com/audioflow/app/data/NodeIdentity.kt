package com.audioflow.app.data

import android.content.Context
import android.os.Build
import androidx.core.content.edit
import java.security.SecureRandom

/** This phone's protocol node id: random "ph-" + 12 hex, created once. Not derived from hardware or the user's name. */
class NodeIdentity(context: Context) {
    private val prefs = context.getSharedPreferences("audioflow", Context.MODE_PRIVATE)

    val nodeId: String = prefs.getString(KEY_ID, null)?.takeIf { ID.matches(it) } ?: run {
        val bytes = ByteArray(6).also { SecureRandom().nextBytes(it) }
        val id = "ph-" + bytes.joinToString("") { "%02x".format(java.util.Locale.ROOT, it) }
        prefs.edit { putString(KEY_ID, id) }
        id
    }

    var displayName: String
        get() = prefs.getString(KEY_NAME, null) ?: Build.MODEL.orEmpty().ifBlank { "Android phone" }
        set(v) { prefs.edit { putString(KEY_NAME, v.trim().take(128)) } }

    private companion object {
        const val KEY_ID = "node_id"
        const val KEY_NAME = "display_name"
        val ID = Regex("^ph-[0-9a-f]{12}$")
    }
}
