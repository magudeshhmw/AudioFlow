pluginManagement {
    repositories {
        gradlePluginPortal()
        google()
        mavenCentral()
    }
}

dependencyResolutionManagement {
    repositories {
        google()
        mavenCentral()
    }
}

rootProject.name = "audioflow-mobile"

// Pure-Kotlin protocol model shared with the Android app (Phase 4) and tested against protocol/fixtures.
include(":protocol")

// Pairing + TLS WebSocket client (Phase 5), pure Kotlin/JVM so it is tested without a phone.
// Android app (Phase 4): Kotlin + Jetpack Compose.
include(":sync")
include(":app")
