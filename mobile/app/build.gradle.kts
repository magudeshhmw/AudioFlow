import java.util.Properties

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

android {
    namespace = "com.audioflow.app"
    compileSdk = 36

    defaultConfig {
        applicationId = "com.audioflow.app"
        minSdk = 26
        targetSdk = 36
        versionCode = 4
        versionName = "0.7.0"
    }

    // Release signing key lives only on the build PC (mobile/keystore, password in local.properties; both untracked).
    val local = Properties().apply {
        val f = rootProject.file("local.properties"); if (f.exists()) f.inputStream().use { load(it) }
    }
    signingConfigs {
        create("release") {
            val ks = local.getProperty("audioflow.keystore")
            if (ks != null) {
                storeFile = rootProject.file(ks)
                storePassword = local.getProperty("audioflow.keystore.password")
                keyAlias = "audioflow"
                keyPassword = local.getProperty("audioflow.keystore.password")
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = false
            signingConfig = signingConfigs.getByName("release")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    buildFeatures { compose = true }
    testOptions { unitTests.isReturnDefaultValues = false }
}

dependencies {
    implementation(project(":protocol"))
    implementation(project(":sync"))
    val bom = platform("androidx.compose:compose-bom:2025.10.00")
    implementation(bom)
    implementation("androidx.activity:activity-compose:1.10.1")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.material:material-icons-extended")
    implementation("androidx.core:core-ktx:1.16.0")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.9.4")
    debugImplementation("androidx.compose.ui:ui-tooling")
    implementation("androidx.compose.ui:ui-tooling-preview")

    testImplementation(kotlin("test-junit"))
    testImplementation("junit:junit:4.13.2")
}
