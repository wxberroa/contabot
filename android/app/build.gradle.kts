plugins {
    id("com.android.application")
    id("org.jetbrains.kotlin.plugin.compose")
}

android {
    namespace = "app.contabot.android"
    // Las bibliotecas actuales de AndroidX exigen compilar contra la API 37.1; targetSdk no cambia (comportamiento en ejecución).
    compileSdk { version = release(37) { minorApiLevel = 1 } }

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
    buildFeatures { compose = true }
    // Las pruebas comprueban los textos en español, el idioma de referencia, vaya como vaya el ordenador que las ejecuta.
    testOptions { unitTests.all { it.jvmArgs("-Duser.language=es", "-Duser.country=ES") } }
    kotlin { compilerOptions { jvmTarget.set(org.jetbrains.kotlin.gradle.dsl.JvmTarget.JVM_17) } }
}

dependencies {
    // Interfaz nativa: Jetpack Compose (Apache-2.0). La apariencia es propia (tokens de la web), no la de Material.
    implementation(platform("androidx.compose:compose-bom:2026.12.00"))
    implementation("androidx.compose.ui:ui")
    implementation("androidx.compose.foundation:foundation")
    implementation("androidx.compose.material3:material3")        // solo hoja inferior y selector de fecha
    implementation("androidx.activity:activity-compose:1.10.1")
    implementation("androidx.lifecycle:lifecycle-viewmodel-compose:2.9.3")
    implementation("androidx.lifecycle:lifecycle-runtime-compose:2.9.3")
    implementation("androidx.core:core-ktx:1.20.0")
    implementation("androidx.biometric:biometric:1.4.0")           // huella o cara para desbloquear
    implementation("androidx.work:work-runtime-ktx:2.12.0")        // cola con reintentos y red
    implementation("com.journeyapps:zxing-android-embedded:4.3.0") // escáner de QR (ZXing, Apache-2.0)
    // Avisos en tiempo real desde tu servidor: cliente SignalR de Java (MIT; trae OkHttp, RxJava, Gson y SLF4J).
    implementation("com.microsoft.signalr:signalr:11.0.1")
    testImplementation("junit:junit:4.13.2")
}
