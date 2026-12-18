plugins {
    kotlin("jvm")
}

kotlin {
    jvmToolchain(17)
}

dependencies {
    api(project(":protocol"))
    implementation("org.jetbrains.kotlinx:kotlinx-serialization-json:1.9.0")
    implementation("com.squareup.okhttp3:okhttp:4.12.0")
    testImplementation(kotlin("test-junit"))
    testImplementation("junit:junit:4.13.2")
}

tasks.test {
    useJUnit()
    systemProperty("audioflow.fixtures", rootProject.projectDir.parentFile.resolve("protocol/fixtures").absolutePath)
    // Optional live interop with the C# server (tests/AudioFlow.Sync.InteropHost): set by build/run-sync-interop.ps1.
    listOf("AUDIOFLOW_SYNC_PORT", "AUDIOFLOW_SYNC_DIR").forEach { k -> System.getenv(k)?.let { environment(k, it) } }
    testLogging { events("passed", "failed", "skipped"); showStandardStreams = true; exceptionFormat = org.gradle.api.tasks.testing.logging.TestExceptionFormat.FULL }
}
