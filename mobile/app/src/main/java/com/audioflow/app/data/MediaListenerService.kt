package com.audioflow.app.data

import android.service.notification.NotificationListenerService

/** Exists only so Android allows MediaSessionManager.getActiveSessions after the user grants Notification access. */
class MediaListenerService : NotificationListenerService()
