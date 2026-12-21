# Créditos y licencias

Contabot se apoya en trabajo de terceros. Este archivo recoge cada pieza, su licencia y su origen.
Las licencias se comprobaron en los metadatos oficiales de cada paquete (NuGet) y de cada repositorio.

> **Al añadir o actualizar una dependencia, actualiza este archivo.** Antes de adoptar una librería,
> revisa su licencia: algunos proyectos .NET conocidos han pasado a licencias comerciales.

## Inspiración

| Proyecto | Licencia | Relación |
|---|---|---|
| [Firefly III](https://github.com/firefly-iii/firefly-iii) | AGPL-3.0 | **Solo inspiración conceptual.** Contabot toma la idea de su modelo (cuentas de activo, pasivo y externas; transacciones origen → destino; transferencias para pagar deudas). De Firefly III también se toma la idea de un catálogo de monedas precargado y gestionable (activas / predeterminada). **No contiene código, textos ni recursos de Firefly III.** Si en el futuro se importan sus datos, se hará por su API pública o por exportaciones del propio usuario. |

## Datos

| Dato | Origen | Nota |
|---|---|---|
| Catálogo de monedas (`CurrencyCatalogData.cs`) | Códigos y definición de la norma **ISO 4217** (agencia de mantenimiento: SIX Group). | Los códigos de divisa son identificadores normalizados. Los nombres en español, los símbolos habituales y el país principal los ha escrito el proyecto; no se copió ninguna lista de terceros. |

## Dependencias de la aplicación

| Paquete | Versión | Licencia | Origen |
|---|---|---|---|
| MudBlazor | 9.16.0 | MIT | <https://mudblazor.com/> · Garderoben, Henon y colaboradores |
| Npgsql.EntityFrameworkCore.PostgreSQL | 11.0.0 | PostgreSQL License | <https://github.com/npgsql/efcore.pg> |
| Npgsql (transitiva) | 11.0.0 | PostgreSQL License | <https://github.com/npgsql/npgsql> |
| Microsoft.EntityFrameworkCore y .Relational | 11.0.1 | MIT | <https://learn.microsoft.com/ef/core/> · Microsoft |
| Microsoft.AspNetCore.Identity.EntityFrameworkCore | 11.0.1 | MIT | <https://github.com/dotnet/aspnetcore> · Microsoft (usuarios y contraseñas con hash) |
| QRCoder | 1.10.0 | MIT | <https://github.com/codebude/QRCoder> · Raffael Herrmann y colaboradores (QR en SVG para vincular la app móvil, generado en el servidor) |
| MailKit | 5.1.1 | MIT | <https://github.com/jstedfast/MailKit> · Jeffrey Stedfast (envío por SMTP, con STARTTLS y SSL) |
| PdfPig | 0.1.16 | Apache-2.0 | <https://github.com/UglyToad/PdfPig> · UglyToad y colaboradores (lee el texto de los estados de cuenta en PDF, también con contraseña, en el servidor) |
| MimeKit.Core (transitiva) | 5.1.1 | MIT | <https://github.com/jstedfast/MimeKit> · Jeffrey Stedfast (composición del correo) |
| Microsoft.AspNetCore.Authentication.OpenIdConnect | 11.0.1 | MIT | <https://github.com/dotnet/aspnetcore> · Microsoft (entrar con un proveedor OpenID Connect: Authentik, Keycloak, Authelia…) |
| Microsoft.IdentityModel.* y System.IdentityModel.Tokens.Jwt (transitivas) | 8.19.x | MIT | <https://github.com/AzureAD/azure-activedirectory-identitymodel-extensions-for-dotnet> · Microsoft (validación de los tokens del proveedor) |
| Microsoft.Bcl.Cryptography (transitiva, fijada) | 11.0.1 | MIT | <https://github.com/dotnet/runtime> · Microsoft (se fija una versión sin vulnerabilidades conocidas) |
| Microsoft.AspNetCore.OpenApi | 11.0.1 | MIT | <https://github.com/dotnet/aspnetcore> · Microsoft (documento OpenAPI de la API) |
| Microsoft.OpenApi (transitiva) | 3.11.x | MIT | <https://github.com/microsoft/OpenAPI.NET> · Microsoft |
| Microsoft.EntityFrameworkCore.Design (solo desarrollo) | 11.0.1 | MIT | Microsoft |

## App Android (`android/`)

| Paquete | Versión | Licencia | Origen |
|---|---|---|---|
| Kotlin (compilador y biblioteca estándar) | 2.5.0 | Apache-2.0 | <https://kotlinlang.org/> · JetBrains |
| AndroidX Core KTX | 1.20.0 | Apache-2.0 | <https://developer.android.com/jetpack/androidx> · Google |
| AndroidX Biometric (`biometric`) | 1.1.0 | Apache-2.0 | <https://developer.android.com/jetpack/androidx/releases/biometric> · Google (huella o cara para desbloquear la app) |
| AndroidX WorkManager (`work-runtime-ktx`) | 2.12.0 | Apache-2.0 | <https://developer.android.com/jetpack/androidx/releases/work> · Google (cola de envío con reintentos) |
| Jetpack Compose (BOM `2026.12.00`: `ui`, `foundation`, `material3`) | 1.13.x / 1.5.x | Apache-2.0 | <https://developer.android.com/jetpack/compose> · Google (interfaz nativa; `material3` solo para hoja inferior, selector de fecha y tirar-para-actualizar) |
| AndroidX Activity Compose | 1.10.1 | Apache-2.0 | <https://developer.android.com/jetpack/androidx/releases/activity> · Google |
| AndroidX Lifecycle (`viewmodel-compose`, `runtime-compose`) | 2.10.0 | Apache-2.0 | <https://developer.android.com/jetpack/androidx/releases/lifecycle> · Google |
| Kotlin Compose compiler plugin | 2.5.0 | Apache-2.0 | <https://kotlinlang.org/> · JetBrains |
| Android Gradle Plugin (solo compilación) | 9.5.3 | Apache-2.0 | <https://developer.android.com/build> · Google |
| Gradle (solo compilación) | 9.9.4 | Apache-2.0 | <https://gradle.org/> · Gradle Inc. |
| ZXing Android Embedded | 4.3.0 | Apache-2.0 | <https://github.com/journeyapps/zxing-android-embedded> · JourneyApps (escáner de QR) |
| ZXing core (transitiva) | 3.4.1 | Apache-2.0 | <https://github.com/zxing/zxing> · ZXing authors |
| SignalR Java client (`com.microsoft.signalr:signalr`) | 11.0.1 | MIT | <https://github.com/dotnet/aspnetcore> · Microsoft (avisos en tiempo real desde tu servidor, sin servicios de terceros) |
| OkHttp (transitiva de SignalR) | 4.12.0 | Apache-2.0 | <https://square.github.io/okhttp/> · Square |
| Okio (transitiva) | 3.6.0 | Apache-2.0 | <https://square.github.io/okio/> · Square |
| RxJava 3 (transitiva de SignalR) | 3.0.11 | Apache-2.0 | <https://github.com/ReactiveX/RxJava> · RxJava contributors |
| Reactive Streams (transitiva) | 1.0.3 | MIT-0 | <https://www.reactive-streams.org/> |
| Gson (transitiva de SignalR) | 2.8.9 | Apache-2.0 | <https://github.com/google/gson> · Google |
| SLF4J API (transitiva de SignalR) | 1.7.25 | MIT | <https://www.slf4j.org/> |
| JUnit (solo pruebas) | 4.13.2 | EPL-1.0 | <https://junit.org/junit4/> |

La app no usa servicios de Google Play ni de terceros: solo habla con el servidor que el usuario indica.

## Tipografía

| Recurso | Licencia | Origen |
|---|---|---|
| Inter (variable, subconjunto latino, `wwwroot/fonts/inter-latin-wght.woff2`; también en la app Android como `res/font/inter.ttf`, convertida a TTF) | SIL Open Font License 1.1 | <https://rsms.me/inter/> · Rasmus Andersson. Archivo tomado del paquete `@fontsource-variable/inter`. Se sirve desde la propia aplicación (sin CDN). |

## Dependencias de pruebas (no se distribuyen)

| Paquete | Versión | Licencia | Origen |
|---|---|---|---|
| xunit | 2.10.0 | Apache-2.0 | <https://github.com/xunit/xunit> |
| xunit.runner.visualstudio | 4.0.2 | Apache-2.0 | <https://github.com/xunit/visualstudio.xunit> |
| Microsoft.AspNetCore.Mvc.Testing | 11.0.1 | MIT | <https://github.com/dotnet/aspnetcore> · Microsoft (solo pruebas) |
| Microsoft.NET.Test.Sdk | 18.13.0 | MIT | <https://github.com/microsoft/vstest> |
| coverlet.collector | 10.1.1 | MIT | <https://github.com/coverlet-coverage/coverlet> |
| NetArchTest.Rules | 1.3.2 | MIT | <https://github.com/BenMorris/NetArchTest> · Ben Morris |

## Plataforma e infraestructura

| Componente | Licencia | Notas |
|---|---|---|
| .NET / ASP.NET Core / Blazor | MIT | <https://github.com/dotnet> |
| PostgreSQL | PostgreSQL License | Imagen oficial `postgres` (base de la imagen y base de datos de desarrollo) |
| gosu | Apache-2.0 | Arranque de procesos sin privilegios dentro de la imagen |
| Material Design Icons (incluidos en MudBlazor) | Apache-2.0 | Iconos de `Icons.Material.*` |
| GitHub Actions: `actions/checkout`, `setup-dotnet`, `cache`, `upload-artifact` | MIT | Pipeline de la rama `dev` (`.github/workflows/dev.yml`); solo se ejecutan en CI, no se distribuyen |
| dotnet-sonarscanner y `actions/setup-java` | LGPL-3.0 / MIT | Análisis de calidad en SonarQube Cloud durante el CI (`.github/workflows/sonar.yml`); solo se instalan en el runner, no se distribuyen |
| GitHub Actions de Docker: `setup-buildx-action`, `metadata-action`, `login-action`, `build-push-action` | Apache-2.0 | Construcción y publicación de la imagen en GitHub Container Registry |

## Decisiones relacionadas con licencias

- **Sin MediatR.** Su licencia pasó a ser comercial en versiones recientes; los manejadores de comandos y
  eventos se implementan de forma propia (`Contabot.Application/Abstractions`).
- Solo se usan paquetes con licencias permisivas (MIT, Apache-2.0, PostgreSQL), compatibles con uso personal y distribución.

## Cómo verificar

```bash
# Lista todas las dependencias, incluidas las transitivas
dotnet list package --include-transitive
# Licencia declarada de un paquete concreto (ejemplo)
curl -s https://api.nuget.org/v3-flatcontainer/mudblazor/9.15.0/mudblazor.nuspec | grep -i license
```
