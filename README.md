<img src="assets/icon.svg" width="64" height="64" alt="">

# Contabot

Gestión de finanzas del hogar: gastos, ingresos, cuentas de ahorro y **deudas** (tarjetas de crédito y préstamos)
en una interfaz moderna. Self-hosted, hecho en **.NET 10 + Blazor + PostgreSQL**.

Inspirado en el modelo de [Firefly III](https://github.com/firefly-iii/firefly-iii) (ver [CREDITS.md](CREDITS.md)).

## Qué hace hoy

- **Cuentas separadas por naturaleza**: *lo que tienes* (corriente, ahorro, efectivo, inversión) y
  *lo que debes* (tarjeta de crédito, préstamo, hipoteca). Patrimonio neto = activos − deudas.
- **Deudas como saldo negativo**, con límite y crédito disponible en tarjetas y cuota/plazo/interés en préstamos.
- **Movimientos** de gasto, ingreso y transferencia. Pagar una tarjeta o amortizar un préstamo es una
  *transferencia*, por lo que **no cuenta dos veces como gasto**.
- **Captura rápida** (botón «Añadir»), comercios que se crean al usarlos, categorías, filtros y búsqueda.
- **Saldo inicial con fecha**: cada cuenta guarda con qué saldo y desde qué día empieza. No se aceptan movimientos anteriores
  a esa fecha y, al filtrar por cuenta, el historial termina en una línea «Saldo inicial».
- **Editar lo ya creado**: movimientos (importe, fecha, comercio, cuenta, categoría y nota; el tipo y la moneda no cambian) y
  cuentas (nombre, entidad, número, saldo inicial y fecha, límite/cuota). Una cuenta se puede **cerrar** (sale del Resumen y de los
  formularios, el historial se conserva) y reabrir.
- **Número de cuenta o IBAN** opcional. En las tarjetas solo se guardan los **últimos 4 dígitos**, nunca el número completo.
- **Tarjetas de crédito**: se guarda el **día de corte** y los **días para pagar** que da tu banco (no un día de pago fijo,
  porque cada emisor lo decide en su contrato; en RD suele rondar 20 días). Con eso se calcula y muestra la fecha límite de cada mes
  («corte día 15 · pagar antes del 04/01»); si el corte cae en un día que el mes no tiene, se usa el último día.
- **Movimientos recurrentes** (alquiler, suscripciones, nómina…): se define una vez (gasto, ingreso o transferencia; cada semana, mes o año;
  con fecha final opcional) y se crean solos el día que toca. Un proceso en segundo plano los genera al arrancar y cada 30 minutos; si la
  primera fecha ya pasó, se crean los que faltan. Pausar y reanudar no recupera lo saltado. Si una ocurrencia no es válida (p. ej. la cuenta
  empieza después), el recurrente se pausa y muestra el motivo. Pantalla **Recurrentes**.
- **Notificaciones** (solo administradores, pantalla **Notificaciones**): canales por correo (SMTP con usuario y contraseña, o SMTP
  relay de confianza sin credenciales), Telegram y webhook (POST con JSON, firmado con HMAC-SHA256 si defines un secreto). Cada canal
  se prueba con un botón y recuerda el resultado; las contraseñas y tokens se guardan cifrados con las claves de protección de datos
  (si pierdes la carpeta de claves hay que volver a escribirlos). Avisos, cada uno con su interruptor: **recordatorio de pago** de
  recurrentes y suscripciones y **fecha límite de pago de tarjetas** con deuda (5, 3 y 1 días antes y el propio día),
  **presupuestos** al 80 % y al 100 % del límite, y un **resumen semanal** de los lunes (desactivado por defecto). Se envían desde las
  8:00, hora del servidor (define `TZ`), sin repetir lo ya avisado. Las cuotas de un préstamo se avisan si las registras como recurrente.
- **Presupuestos**: un límite mensual por categoría y moneda; la pantalla **Presupuestos** compara lo gastado en el mes con el límite
  (barra de progreso, «te pasas»/«quedan»), permite ver meses anteriores y lista las categorías con gasto que aún no tienen presupuesto.
  Lo gastado se calcula siempre desde los movimientos; solo cuentan los gastos de esa categoría en esa moneda.
- **Estadísticas y microgastos**: pantalla **Estadísticas** (`/estadisticas`) con selector de periodo (3, 6 o 12 meses) y moneda.
  Muestra ahorro medio mensual, tasa de ahorro, variación frente al periodo anterior, evolución de ingresos/gastos, ahorro neto mensual,
  patrimonio neto y desglose por categoría con sparklines. Incluye lecturas en lenguaje claro («Lo que dicen tus números») y una sección
  dedicada a **microgastos** («gastos hormiga») con umbral automático o personalizado, proyección anual, ranking de comercios repetitivos,
  distribución por día de la semana y evolución mensual. Los gráficos son SVG puros, sin librerías externas.
- **Importar CSV**: desde **Importar**, con vista previa antes de confirmar. Reconoce la exportación de **Firefly III** (gastos, ingresos,
  transferencias, pago de deudas y saldos iniciales; crea las cuentas, comercios y categorías que falten) y el CSV de un banco u hoja de
  cálculo (fecha + importe, y opcionalmente descripción, comercio y categoría; negativo = gasto). Es todo o nada y **idempotente**: repetir
  la importación omite lo que ya existe (misma fecha, importe, cuentas y descripción). Máximo 5 MB y 20.000 filas.
- **Entidades financieras** (bancos, emisores de tarjetas, financieras): se crean en *Entidades* o al abrir una cuenta,
  y se asignan a cuentas, tarjetas y préstamos —también a los que ya existen—. Renombrar una se refleja en todas sus cuentas;
  no se puede borrar una que tenga cuentas.
- **Comprobantes en los gastos**: adjunta la foto o el PDF de la factura (hasta 5 por gasto, 10 MB cada uno).
  En el móvil, «Hacer foto» abre la cámara. Se pueden añadir o quitar después desde el clip de la lista de movimientos.
  El formato se comprueba por el contenido del archivo (JPG, PNG, WebP, HEIC, PDF), no por la extensión.
- **API para integraciones** con tokens personales (Home Assistant, n8n, Atajos de iOS, scripts).
- **Acceso protegido**: inicio de sesión con cookie, configuración inicial de un solo uso y registro cerrado después.
- **Resumen mensual**: ingresos, gastos, gasto por categoría y estado de las deudas. Tema claro/oscuro.

## Arquitectura (DDD + capas)

```
src/
  Contabot.Domain          Núcleo: agregados, objetos de valor, eventos, interfaces de repositorio. Sin dependencias.
  Contabot.Application     Casos de uso: comandos + manejadores, Result<T>, consultas (lado de lectura).
  Contabot.Infrastructure  EF Core + PostgreSQL, repositorios, Unit of Work, publicación de eventos.
  Contabot.Web             Blazor Server + MudBlazor. Solo presentación.
tests/Contabot.Tests       Dominio, arquitectura e integración (PostgreSQL real).
```

| Concepto | Dónde |
|---|---|
| **Agregados** (`Account`, `Transaction`, `Category`) | Solo se crean por fábricas (`Account.Open`, `Transaction.Record`) que aplican las invariantes |
| **Objetos de valor** | `Money` (importe + divisa, máx. 2 decimales), `Currency`, `CreditCardTerms`, `LoanTerms` |
| **IDs tipados** | `AccountId`, `TransactionId`, `CategoryId`: no se pueden mezclar por error |
| **Servicio de dominio** | `BalanceCalculator`: única fuente de verdad de la regla de saldos |
| **Eventos de dominio** | Se emiten en el agregado y se publican **tras** confirmar la transacción |
| **Repositorio + Unit of Work** | Interfaces en Domain; implementación en Infrastructure |
| **CQRS ligero** | Comandos con manejadores (escritura) y `IFinanceQueries` con proyecciones planas (lectura) |
| **Result pattern** | Los fallos esperables no son excepciones; el dominio lanza `DomainException` y la capa de aplicación la convierte |

**Regla de saldos**: los importes se guardan siempre en positivo y el sentido lo marcan origen y destino.
`saldo = apertura (negativa si es deuda) + entradas − salidas`. Comprar con la tarjeta *saca* dinero de ella
(la deuda crece); pagarla *mete* dinero (la deuda baja).

Las dependencias entre capas se **verifican con tests de arquitectura** (`ArchitectureTests`).

## Puesta en marcha

Requisitos: Docker (y el SDK de .NET 10 para desarrollar).

```bash
# Desarrollo: base de datos en Docker, app con dotnet run
cp .env.example .env            # y cambia la contraseña
docker compose -f docker-compose.dev.yml up -d db
# La cadena de desarrollo usa la contraseña 'contabot_dev'. Alinea .env o usa user-secrets:
dotnet user-secrets set "ConnectionStrings:Contabot" "Host=localhost;Database=contabot;Username=contabot;Password=<tu contraseña>" --project src/Contabot.Web
dotnet run --project src/Contabot.Web

# Despliegue: un solo contenedor
docker compose up -d --build    # http://localhost:8080
```

## Instalación en un servidor

Cada versión publicada (`vX.Y.Z`) incluye todo lo necesario. En un servidor Debian/Ubuntu, un solo comando
instala la última versión, y ejecutarlo otra vez (o `contabot-update`) la actualiza guardando antes una copia de la base de datos:

```bash
bash -c "$(curl -fsSL https://github.com/wxberroa/contabot/releases/latest/download/install.sh)"
```

En **Proxmox VE**, desde el host, crea un contenedor LXC con Contabot ya instalado (variables opcionales: `CTID`, `CORES`, `RAM`, `DISK`, `STORAGE`, `BRIDGE`):

```bash
bash -c "$(curl -fsSL https://github.com/wxberroa/contabot/releases/latest/download/proxmox-lxc.sh)"
CTID=105 bash -c "$(curl -fsSL https://github.com/wxberroa/contabot/releases/latest/download/proxmox-lxc.sh)" update   # actualizar
```

Con **Docker**: `docker run -d -p 8080:8080 -v contabot:/data ghcr.io/wxberroa/contabot:latest`.
El APK de Android está en la misma página de la release.

## Publicar una versión

```bash
git tag v0.0.1 && git push origin v0.0.1
```

El workflow `release` ejecuta las pruebas y construye el APK firmado, la imagen Docker (amd64 y arm64), los paquetes Linux
y crea la release de GitHub con todo adjunto. Para que las actualizaciones del APK conserven la firma, define en
*Settings → Secrets → Actions*: `ANDROID_KEYSTORE_BASE64`, `ANDROID_KEYSTORE_PASSWORD` y `ANDROID_KEY_ALIAS`.

Al arrancar se aplican las migraciones y se crean categorías iniciales
(desactívalo con `Database:MigrateOnStartup=false`).

## Pruebas

```bash
dotnet test                                    # dominio + arquitectura (integración se omite)
CONTABOT_TEST_SERVER="Host=localhost;Port=5432;Username=contabot;Password=..." dotnet test   # incluye PostgreSQL real
```

Las pruebas de integración crean una base de datos temporal por ejecución y la eliminan al terminar.

## Integración continua (rama `dev`)

`.github/workflows/dev.yml` se ejecuta en cada *push* a `dev` (y en los *pull requests* hacia `dev`, sin publicar nada):

1. **Compilar**: `dotnet build` en Release (las advertencias son errores).
2. **Pruebas**: dominio, arquitectura e integración contra un PostgreSQL real (servicio del job). Guarda el `.trx` como artefacto.
3. **Imagen Docker**: construye la imagen, la **arranca y comprueba** que responde y que sirve `blazor.web.js`,
   y solo entonces la publica en GitHub Container Registry con las etiquetas `dev` y `sha-<commit>`.

```bash
docker pull ghcr.io/<usuario>/<repositorio>:dev
```

Requisitos en GitHub: *Settings → Actions → General → Workflow permissions* con permiso de lectura y escritura (o dejar el
valor por defecto, ya que el job pide `packages: write` por sí mismo). El paquete se crea **privado**; para descargarlo desde otra
máquina, inicia sesión con un *personal access token* con el permiso `read:packages`.

## Seguridad

- **Seguro por defecto**: toda página exige sesión (política de autorización por defecto); lo público se marca con `[AllowAnonymous]`.
- **Primer arranque**: sin usuarios, `/login` lleva a `/configuracion-inicial`. Tras crear el primero (que es **administrador**), el registro queda cerrado.
- **Bienvenida guiada** (`/bienvenida`): tras crear el acceso, el administrador elige la **moneda predeterminada** (sugerida por el idioma del navegador) y puede **añadir sus primeras cuentas** con atajos (corriente, efectivo, ahorros, tarjeta…). Se puede omitir y solo aparece una vez; las instalaciones que ya tenían cuentas no la ven.
- **Usuarios y roles** (`/usuarios`, solo administradores): el administrador crea usuarios y les asigna rol. **Administrador** (todo), **Miembro** (registra y edita finanzas) y **Solo lectura** (consulta). Se aplican en el servidor para cada comando (decorador `AuthorizedCommandHandler` con `[RequiresRole]`), no solo ocultando botones; la API y el generador de recurrentes pasan por la misma regla. Siempre queda al menos un administrador y nadie puede eliminarse a sí mismo. Un cambio de rol surte efecto al instante en lo que se puede hacer; la pantalla se refresca en menos de un minuto o al volver a entrar. Los usuarios anteriores a los roles pasan a administrador.
- **Contraseñas**: hash de ASP.NET Core Identity, mínimo 10 caracteres, bloqueo de 10 min tras 5 fallos.
- **Sin enumeración de usuarios**: el mismo mensaje para «correo inexistente» y «contraseña errónea».
- **Redirecciones**: tras entrar solo se vuelve a rutas locales (`LocalRedirect`), contra *open redirect*.
- **Los tokens son de su dueño** (pestaña *Tokens de API* de **Mi perfil**, `/perfil`): cada persona ve y revoca solo los suyos —ni un administrador accede a los de otros—, y el propietario sale de la sesión, no de un parámetro. Un token nunca puede más que su dueño: al crearlo solo admite permisos que su rol ya tiene (Solo lectura: únicamente lectura; Miembro y Administrador: también `transactions:write`), y al usarlo se recortan a los del rol actual. Si el dueño baja de rol sus tokens pierden esos permisos al instante, y si se elimina el usuario se borran sus tokens. En **Mi perfil → Cuenta** cada quien cambia su contraseña (pide la actual).
- **Cierre de sesión** por POST con token antiforgery.
- **Cookie** `HttpOnly`, `SameSite=Lax`. Si la expones fuera de tu red, ponla detrás de un proxy **HTTPS**.
- Los usuarios y tokens viven en el esquema `identity`, separados de los datos financieros (otro `DbContext`).

## API para integraciones

Crea un token en **Mi perfil → Tokens de API → Nuevo token** y úsalo así:

```bash
curl -H "Authorization: Bearer ctb_…" http://localhost:8080/api/v1/accounts
```

| Endpoint | Permiso | Descripción |
|---|---|---|
| `GET /api/v1/token` | cualquier token | Nombre y permisos del token que llama (lo usa la app para saber qué mostrar) |
| `GET /api/v1/currencies` | `accounts:read` | Divisas con símbolo y decimales |
| `GET /api/v1/server-info` | pública | `{"app":"contabot","apiVersion":1}`: permite a una app comprobar que una dirección es un Contabot antes de darle credenciales |
| `GET /api/v1/accounts` · `GET /api/v1/accounts/{id}` | `accounts:read` | Cuentas y saldos (las deudas, en negativo) con sus condiciones (límite, día de corte, cuota…) |
| `POST /api/v1/accounts` | `accounts:write` | Crea una cuenta propia (`checking`, `savings`, `cash`, `investment`, `creditCard`, `loan`, `mortgage`) |
| `PATCH /api/v1/accounts/{id}` | `accounts:write` | Corrige una cuenta; lo que no envías conserva su valor |
| `PUT /api/v1/accounts/{id}/active` | `accounts:write` | Cierra (`{"active":false}`) o reabre una cuenta; el historial se conserva |
| `GET /api/v1/categories` | `categories:read` | Categorías |
| `GET /api/v1/transactions` · `GET /api/v1/transactions/{id}` | `transactions:read` | Movimientos (`from`, `to`, `accountId`, `categoryId`, `search`, `take`, `skip`): paginado, devuelve menos de `take` cuando no quedan más |
| `POST /api/v1/transactions` | `transactions:write` | Crea un movimiento (`expense`, `income` o `transfer`) |
| `PATCH /api/v1/transactions/{id}` | `transactions:update` | Corrige un movimiento; lo que no envías conserva su valor |
| `DELETE /api/v1/transactions/{id}` | `transactions:delete` | Elimina un movimiento (no se puede deshacer) |
| `POST /api/v1/ingest` | `transactions:write` | Pago detectado en el móvil: importe + comercio + (`cardLast4` o `accountId`). **Exige `Idempotency-Key`** |
| `GET /api/v1/summary` | `summary:read` | Resumen de un mes (`month=AAAA-MM`, `currency`): activos, deudas, patrimonio, ingresos, gastos y gasto por categoría |
| `GET /api/v1/stats` | `stats:read` | Estadísticas (`months` 1–24, `currency`, `microThreshold`): ingresos, gastos, ahorro, patrimonio, categorías y gastos hormiga |

Documentación completa (OpenAPI) en `/api/openapi.json`, con sesión iniciada.

```bash
# Crear un gasto de forma segura ante reintentos
curl -X POST http://localhost:8080/api/v1/transactions \
  -H "Authorization: Bearer ctb_…" -H "Content-Type: application/json" \
  -H "Idempotency-Key: mi-importacion-2026-12-11-0001" \
  -d '{"type":"expense","date":"2026-12-11","amount":12.5,"accountId":"<id>","payee":"Mercadona"}'
```

- **Ingesta (`/ingest`)**: para notificaciones de Google Wallet/banco (app Android) y Atajos de iOS. El cliente envía `{"amount":4.5,"merchant":"Cafetería Sol","cardLast4":"4321","occurredAt":"2026-12-12T09:14:00+01:00"}`; el servidor busca entre tus cuentas activas la que **termina en** esos dígitos (en tarjetas guardas solo los últimos 4 en la cuenta). Sin coincidencia → `404`, varias → `409` (nunca adivina; el cliente puede reintentar con `accountId`); divisa distinta a la de la cuenta → `400`. `direction: "income"` registra devoluciones. Los errores incluyen `code` (`not_found`, `conflict`, `validation`…).
- **Tokens**: formato `ctb_<id>_<secreto>`; el secreto (256 bits) se muestra **una sola vez** y en base de datos solo se guarda su hash SHA-256.
- **Permisos mínimos**: cada token lleva solo los permisos que le des; nada se implica (escribir no implica leer, ni editar, ni borrar). Borrar movimientos y gestionar cuentas son permisos aparte, y al vincular un móvil por QR solo se proponen los permisos que necesita la app actual (leer y crear movimientos): ampliarlos es una decisión tuya en la pantalla de vinculación. Un token de un usuario con rol *Solo lectura* solo admite permisos de lectura.
- **Caducidad**: 90 días por defecto (30 d, 1 año o sin caducidad con aviso). Se revocan al instante desde la pantalla.
- **Idempotencia**: con `Idempotency-Key`, repetir la petición devuelve el mismo movimiento (`200` + `Idempotent-Replayed: true`) en vez de duplicarlo. La misma clave con datos distintos da `409`.
- **Aislamiento**: la cookie de sesión no sirve en la API y un token no abre la interfaz.
- **Límites**: 60 peticiones/min por token y 120/min por IP, solo en `/api` (`429` al superarlos). Máximo 25 tokens activos por usuario.
- **Errores**: `401` (sin credencial válida, siempre el mismo mensaje), `403` (falta permiso), `400` (datos inválidos), `404`, `409`.

### Automatizar con n8n

En n8n usa el nodo **HTTP Request** con estos ajustes y reutiliza la credencial en todos los nodos:

- **Authentication**: *Generic Credential Type → Header Auth*, con `Name = Authorization` y `Value = Bearer ctb_…`.
- **Gastos automáticos**: `POST {tu-contabot}/api/v1/transactions`, *Body Content Type* JSON y la cabecera `Idempotency-Key` con un valor único del evento (el id del correo o de la notificación). Así un reintento de n8n no duplica el gasto.
- **Perfil recomendado del token**: *Automatización (lee y crea)* para registrar gastos. Añade `transactions:update` o `transactions:delete` solo si el flujo corrige o borra, y `stats:read` / `summary:read` para informes.
- **Resúmenes**: `GET /api/v1/summary?month=2026-12` y `GET /api/v1/stats?months=6` devuelven JSON listo para un nodo de correo, Telegram o Sheets.

## App móvil sin servidor fijo

La app móvil (nativa: consulta tus cuentas y movimientos, registra gastos y lee notificaciones de pagos) **no está atada a ningún backend**: cada persona la conecta al suyo, como Home Assistant.

1. En la app: «Conecta tu servidor» → escribe la dirección o **escanea el QR**.
2. La app comprueba `GET /api/v1/server-info` (¿es un Contabot?) antes de enviar nada.
3. En Contabot: **Mi perfil → App móvil → Generar código de vinculación**. Crea un token propio del dispositivo con los permisos que marques (por defecto, leer todo y crear, editar y borrar movimientos; nunca más que tu rol: un lector solo lee) y lo muestra una vez como QR (`contabot://connect?server=…&token=…`) y en texto. Aparece en *Tokens de API* y se revoca desde ahí.
4. La app guarda el token cifrado en el dispositivo y permite «Cambiar de servidor» cuando quieras.

### La app Android (`android/`)

Kotlin nativo con Jetpack Compose (ya no es una WebView), sin servicios de Google Play. Usa la misma línea gráfica que la web (colores, Inter, tarjetas y degradados) y habla con la API con el token del dispositivo (ver `CREDITS.md`). Qué hace:

- **Resumen, Cuentas, Movimientos y Estadísticas** con tema oscuro/claro/sistema; alta, edición y borrado de movimientos. Cada pantalla respeta los permisos del token: si falta alguno muestra «Sin permiso» en vez de fallar (los tokens antiguos de 4 permisos: vuelve a vincular el móvil).
- **Ajustes propios**: servidor y permisos del token, apariencia, apps vigiladas, cuenta por defecto, pagos detectados y desconexión.

- **Conecta tu servidor**: escanea el QR, abre el enlace `contabot://connect…` o escribe dirección y token. Antes de guardar nada comprueba `server-info` y que el token funciona. El token se cifra con una clave del Android Keystore. «Cambiar de servidor» lo olvida.
- **Lee notificaciones** (`NotificationListenerService`) **solo de las apps que elijas** (por defecto Google Wallet); el resto se ignora sin leerse.
- **Interpreta el aviso** (importe, comercio, últimos 4 dígitos de la tarjeta, devoluciones) y lo envía a `POST /api/v1/ingest` con `Idempotency-Key`. Sin conexión (o con el servidor caído) queda en cola en el teléfono, sobrevive a reinicios y se reenvía al primer contacto: al volver la red, al abrir la app, con cada aviso nuevo, con espera creciente y, de red de seguridad, cada 15 minutos. Un aviso republicado o reenviado no duplica el pago (clave de idempotencia).
- **Lo que no entiende no se inventa**: un aviso sin importe o sin palabra de pago queda en «Sin interpretar»; uno que el servidor rechaza (tarjeta desconocida o ambigua) queda en «Revisar» con el motivo, y puedes reintentar o descartar.

```bash
cd android
export JAVA_HOME=/opt/homebrew/opt/openjdk@17      # JDK 17
./gradlew :app:testDebugUnitTest                   # pruebas del intérprete y del enlace de vinculación
./gradlew :app:assembleDebug                       # app/build/outputs/apk/debug/app-debug.apk
adb install -r app/build/outputs/apk/debug/app-debug.apk
```

Tras instalar: **Conceder acceso** a notificaciones (si el APK no viene de una tienda, Android pide antes «Permitir ajustes restringidos» en Ajustes → Apps → Contabot → ⋮). Guarda en cada tarjeta sus **últimos 4 dígitos** para que los pagos se asocien solos. En iOS no hace falta app: Atajos (automatización «Transacción») + `POST /api/v1/ingest`.

La app permite `http` (sin cifrar) porque cada persona tiene su servidor y algunos solo en casa; avisa al conectar. Para firmar una versión de publicación crea tu propio *keystore*; no se incluye ninguno en el repositorio.

Los QR se generan en el servidor (QRCoder, SVG), sin servicios externos. Para usar la app fuera de casa necesitas llegar a Contabot por HTTPS (Cloudflare Tunnel, Tailscale, Caddy…): si va detrás de un proxy inverso, activa `Hosting__ForwardedHeaders=true` para que Contabot respete `X-Forwarded-*` (IP real para el límite de peticiones, `https` en los enlaces y cookies seguras). **Actívalo solo si Contabot es accesible únicamente a través del proxy**: si no, cualquiera podría falsear su IP.

## Migraciones

Hay dos contextos, así que `--context` es obligatorio:

```bash
dotnet ef migrations add NombreCambio --context ContabotDbContext  -p src/Contabot.Infrastructure -s src/Contabot.Infrastructure -o Persistence/Migrations
dotnet ef migrations add NombreCambio --context AppIdentityDbContext -p src/Contabot.Infrastructure -s src/Contabot.Infrastructure -o Identity/Migrations
```

## Limitaciones conocidas / siguientes pasos

- **Una sola instancia**: la idempotencia y la configuración inicial serializan con cerrojos en memoria. Para escalar a varias réplicas habría que moverlos a la base de datos (p. ej. *advisory locks*).
- **Detrás de un proxy**, activa `Hosting__ForwardedHeaders=true` (ver «App móvil sin servidor fijo»); por defecto está desactivado y el límite por IP vería la IP del proxy.
- **Auditoría solo en logs** (emisión y revocación de tokens, escrituras por API). Un registro persistente consultable está pendiente.
- **2FA (TOTP)**: pendiente, decidido para después de los tokens.
- Las claves de idempotencia no se purgan todavía.
- **Los comprobantes viven en PostgreSQL** (columna `bytea`): una sola copia de seguridad lo cubre todo, pero la base crece con ellos.
  Si acumulas miles de facturas, valora moverlos a disco o a almacenamiento de objetos (la lectura ya está aislada tras `IReceiptQueries`).
- Los comprobantes solo se gestionan desde la web; la API todavía no los expone.

- **Una sola divisa por hogar** en el resumen; no hay conversión entre divisas.
- Pendiente: reglas de categorización y cuotas de préstamo en dos partes (capital + intereses) desde la interfaz.
- **Claves de cookies sin cifrar en disco**: en Docker viven en el volumen `contabot-keys` (`/keys`) para que reiniciar no cierre sesiones; quien tenga acceso al volumen tiene acceso a las claves. Aceptable en un solo equipo; para algo más serio, cifrarlas (certificado o almacén de secretos).
- El aviso `libgssapi_krb5.so.2` del arranque en Docker es inofensivo (Npgsql sondea Kerberos y no lo usamos).
