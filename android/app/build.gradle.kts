plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.android")
}

android {
    namespace = "app.contabot.android"
    compileSdk = 35

    defaultConfig {
        applicationId = "app.contabot.android"
        minSdk = 26
        targetSdk = 35
        // El workflow de lanzamiento los pasa desde la etiqueta (v1.2.3 → versionCode 10203).
        versionCode = (project.findProperty("appVersionCode") as String?)?.toInt() ?: 1
        versionName = (project.findProperty("appVersionName") as String?) ?: "0.0.0-dev"
    }

    // Firma de lanzamiento: solo si el CI aporta el almacén de claves (variables CONTABOT_KEYSTORE_*).
    signingConfigs {
        val store = System.getenv("CONTABOT_KEYSTORE_FILE")
        if (store != null) {
            create("release") {
                storeFile = file(store)
                storePassword = System.getenv("CONTABOT_KEYSTORE_PASSWORD")
                keyAlias = System.getenv("CONTABOT_KEY_ALIAS")
                keyPassword = System.getenv("CONTABOT_KEY_PASSWORD")
            }
        }
    }

    buildTypes {
        release {
            isMinifyEnabled = true
            isShrinkResources = true
            signingConfigs.findByName("release")?.let { signingConfig = it }
            proguardFiles(getDefaultProguardFile("proguard-android-optimize.txt"), "proguard-rules.pro")
        }
    }
    compileOptions {
        sourceCompatibility = JavaVersion.VERSION_17
        targetCompatibility = JavaVersion.VERSION_17
    }
    kotlin { compilerOptions { jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17) } }
}

dependencies {
    implementation("androidx.core:core-ktx:1.16.0")
    implementation("androidx.work:work-runtime-ktx:2.10.0")        // cola con reintentos y red
    implementation("com.journeyapps:zxing-android-embedded:4.3.0") // escáner de QR (ZXing, Apache-2.0)
    testImplementation("junit:junit:4.13.2")
}
