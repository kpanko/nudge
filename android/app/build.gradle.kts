import org.jetbrains.kotlin.gradle.dsl.JvmTarget

plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
    id("org.jetbrains.kotlin.plugin.compose")
    id("org.jetbrains.kotlin.plugin.serialization")
    id("com.google.devtools.ksp")
}

android {
    namespace = "nudge.android"
    compileSdk = 35
    buildToolsVersion = "35.0.0"

    defaultConfig {
        // Registered with Google under this name; the code's own
        // namespace stays nudge.android.
        applicationId = "io.github.kpanko.nudge"
        minSdk = 26
        targetSdk = 35
        // CI passes its run number, so every build installs over the
        // one before.
        versionCode = (findProperty("nudgeVersionCode") as String?)
            ?.toInt() ?: 1
        versionName = "0.1.$versionCode"
    }

    // The app's own key, when the build is given one (CI reads it
    // from repository secrets). Without it the release is signed
    // with the debug key, which is fine for a local build but
    // differs on every CI runner, so such builds do not install over
    // each other.
    val keystore = System.getenv("NUDGE_KEYSTORE")?.takeIf { it.isNotBlank() }
    signingConfigs {
        if (keystore != null) {
            create("nudge") {
                storeFile = file(keystore)
                storePassword = System.getenv("NUDGE_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("NUDGE_KEY_ALIAS")
                keyPassword = System.getenv("NUDGE_KEY_PASSWORD")
            }
        }
    }

    buildTypes {
        release {
            signingConfig = signingConfigs.getByName(
                if (keystore != null) "nudge" else "debug",
            )
            isMinifyEnabled = false
        }
    }

    buildFeatures {
        compose = true
    }

    // The database tests run Room on the JVM, where Android's own
    // classes are stubs; they get no further than a Context that is
    // never used.
    testOptions {
        unitTests.isReturnDefaultValues = true
    }

    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
}

// The database's schema of each version, kept in the repository so
// a later version's migration can be checked against it.
ksp {
    arg("room.schemaLocation", "$projectDir/schemas")
}

kotlin {
    compilerOptions {
        jvmTarget.set(JvmTarget.JVM_17)
        allWarningsAsErrors.set(true)
    }
}

dependencies {
    val composeBom = platform("androidx.compose:compose-bom:2024.12.01")
    implementation(composeBom)
    implementation("androidx.compose.material3:material3")
    implementation("androidx.compose.ui:ui")
    implementation("androidx.activity:activity-compose:1.9.3")
    implementation("androidx.core:core-ktx:1.15.0")
    implementation("androidx.lifecycle:lifecycle-viewmodel-compose:2.8.7")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.8.7")
    implementation("androidx.work:work-runtime-ktx:2.10.0")
    implementation("com.squareup.okhttp3:okhttp:4.12.0")
    implementation("org.jetbrains.kotlinx:kotlinx-serialization-json:1.7.3")
    implementation("androidx.room:room-runtime:2.7.2")
    ksp("androidx.room:room-compiler:2.7.2")
    // Pushes from the server. Started in code with settings the
    // server gives (Push.kt), so there is no google-services.json
    // and no Google services plugin.
    implementation(platform("com.google.firebase:firebase-bom:33.7.0"))
    implementation("com.google.firebase:firebase-messaging")
    // Firebase brings an old Fragment, which mishandles the
    // permission request in MainActivity (lint stops the build).
    implementation("androidx.fragment:fragment-ktx:1.8.5")

    testImplementation("junit:junit:4.13.2")
    testImplementation("com.squareup.okhttp3:mockwebserver:4.12.0")
    testImplementation("org.jetbrains.kotlinx:kotlinx-coroutines-test:1.9.0")
    // Runs the database tests on the JVM with a real SQLite.
    testImplementation("androidx.sqlite:sqlite-bundled-jvm:2.5.2")
}
