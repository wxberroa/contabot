# Sin reglas especiales: la app no usa reflexión propia.

# Cliente SignalR: lee los avisos con Gson (por reflexión) y usa SLF4J sin proveedor.
-keep class app.contabot.android.LiveNotice { *; }
-keep class com.microsoft.signalr.** { *; }
-dontwarn org.slf4j.**
-dontwarn javax.annotation.**
-dontwarn org.conscrypt.**
-dontwarn org.bouncycastle.**
-dontwarn org.openjsse.**
