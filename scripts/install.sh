#!/usr/bin/env bash
# Instala o actualiza Contabot en un servidor Debian/Ubuntu (también dentro de un LXC de Proxmox).
#   Instalar:     bash -c "$(curl --proto '=https' --tlsv1.2 -fsSL https://github.com/wxberroa/contabot/releases/latest/download/install.sh)"
#   Actualizar:   contabot-update            (o ejecutar el mismo comando de instalación otra vez)
# Variables opcionales: CONTABOT_VERSION=0.0.1 (por defecto la última), CONTABOT_PORT=8080,
#                       CONTABOT_TARBALL=/ruta/local.tar.gz (para probar sin descargar).
set -euo pipefail

REPO="wxberroa/contabot"
APP_DIR=/opt/contabot
DATA_DIR=/var/lib/contabot
ENV_FILE=/etc/contabot/contabot.env
BACKUPS=/var/backups/contabot
PORT="${CONTABOT_PORT:-8080}"

msg()  { printf '\033[1;32m==>\033[0m %s\n' "$*"; }
fail() { printf '\033[1;31mError:\033[0m %s\n' "$*" >&2; exit 1; }

[[ "$(id -u)" = 0 ]] || fail "Ejecútalo como root."
command -v apt-get >/dev/null || fail "Solo se admite Debian/Ubuntu (necesita apt)."

case "$(uname -m)" in
  x86_64)  ARCH=x64 ;;
  aarch64) ARCH=arm64 ;;
  *) fail "Arquitectura no admitida: $(uname -m)" ;;
esac

UPDATING=0; [[ -d "$APP_DIR" ]] && UPDATING=1

msg "Instalando dependencias (PostgreSQL, ICU, curl)…"
export DEBIAN_FRONTEND=noninteractive
apt-get update -qq
ICU="$(apt-cache search --names-only '^libicu[0-9]+$' | awk '{print $1}' | sort -V | tail -n1)"
apt-get install -y -qq --no-install-recommends postgresql curl ca-certificates openssl "$ICU" >/dev/null

# ── Descarga ───────────────────────────────────────────────────────────────────────────────
WORK="$(mktemp -d)"; trap 'rm -rf "$WORK"' EXIT
if [[ -n "${CONTABOT_TARBALL:-}" ]]; then
  cp "$CONTABOT_TARBALL" "$WORK/app.tar.gz"; VERSION="local"
else
  if [[ -n "${CONTABOT_VERSION:-}" ]]; then
    BASE="https://github.com/$REPO/releases/download/v${CONTABOT_VERSION#v}"
  else
    BASE="https://github.com/$REPO/releases/latest/download"
  fi
  msg "Descargando Contabot ($ARCH)…"
  curl --proto '=https' --tlsv1.2 -fsSL "$BASE/contabot-linux-$ARCH.tar.gz" -o "$WORK/app.tar.gz" || fail "No se pudo descargar la versión."
  curl --proto '=https' --tlsv1.2 -fsSL "$BASE/SHA256SUMS" -o "$WORK/SHA256SUMS" || fail "No se pudo descargar SHA256SUMS."
  (cd "$WORK" && grep -E " (\./)?contabot-linux-$ARCH\.tar\.gz\$" SHA256SUMS | sed "s/contabot-linux-$ARCH.tar.gz/app.tar.gz/" | sha256sum -c - >/dev/null) \
    || fail "La suma de verificación no coincide."
  VERSION="${CONTABOT_VERSION:-latest}"
fi
mkdir -p "$WORK/app" && tar -xzf "$WORK/app.tar.gz" -C "$WORK/app"

# ── Usuario, carpetas y base de datos ──────────────────────────────────────────────────────
id contabot >/dev/null 2>&1 || useradd --system --home "$DATA_DIR" --shell /usr/sbin/nologin contabot
mkdir -p "$DATA_DIR/keys" "$(dirname "$ENV_FILE")" "$BACKUPS"
chown -R contabot:contabot "$DATA_DIR"

if [[ ! -f "$ENV_FILE" ]]; then
  DB_PASS="$(openssl rand -hex 24)"
  su postgres -c "psql -qtAc \"SELECT 1 FROM pg_roles WHERE rolname='contabot'\"" | grep -q 1 \
    || su postgres -c "psql -q -c \"CREATE ROLE contabot LOGIN PASSWORD '$DB_PASS'\""
  su postgres -c "psql -qtAc \"ALTER ROLE contabot PASSWORD '$DB_PASS'\"" >/dev/null
  su postgres -c "psql -qtAc \"SELECT 1 FROM pg_database WHERE datname='contabot'\"" | grep -q 1 \
    || su postgres -c "createdb -O contabot contabot"
  umask 077
  cat > "$ENV_FILE" <<ENV
ASPNETCORE_URLS=http://0.0.0.0:$PORT
DataProtection__KeysPath=$DATA_DIR/keys
Hosting__HttpsRedirection=false
ConnectionStrings__Contabot=Host=127.0.0.1;Port=5432;Database=contabot;Username=contabot;Password=$DB_PASS
ENV
  chown root:contabot "$ENV_FILE"; chmod 640 "$ENV_FILE"
fi

# ── Copia de seguridad antes de actualizar ─────────────────────────────────────────────────
if [[ "$UPDATING" = 1 ]]; then
  msg "Copia de seguridad de la base de datos…"
  su postgres -c "pg_dump -Fc contabot" > "$BACKUPS/contabot-$(date +%Y%m%d-%H%M%S).dump" || true
  ls -1t "$BACKUPS"/*.dump 2>/dev/null | tail -n +6 | xargs -r rm -f
  systemctl stop contabot || true
fi

# ── Aplicación y servicio ──────────────────────────────────────────────────────────────────
rm -rf "$APP_DIR.new"; mv "$WORK/app" "$APP_DIR.new"
rm -rf "$APP_DIR"; mv "$APP_DIR.new" "$APP_DIR"
chmod +x "$APP_DIR/Contabot.Web"

cat > /etc/systemd/system/contabot.service <<UNIT
[Unit]
Description=Contabot
After=network-online.target postgresql.service
Wants=network-online.target
Requires=postgresql.service

[Service]
User=contabot
WorkingDirectory=$APP_DIR
EnvironmentFile=$ENV_FILE
ExecStart=$APP_DIR/Contabot.Web
Restart=on-failure
RestartSec=5
NoNewPrivileges=true
ProtectSystem=full
PrivateTmp=true

[Install]
WantedBy=multi-user.target
UNIT

# Comando corto para actualizar desde dentro del servidor.
cat > /usr/local/bin/contabot-update <<UPD
#!/usr/bin/env bash
exec bash -c "\$(curl --proto '=https' --tlsv1.2 -fsSL https://github.com/$REPO/releases/latest/download/install.sh)"
UPD
chmod +x /usr/local/bin/contabot-update

if [[ -z "${CONTABOT_NO_SYSTEMD:-}" ]]; then
  systemctl daemon-reload
  systemctl enable --now contabot >/dev/null
fi

IP="$(hostname -I 2>/dev/null | awk '{print $1}')"
if [[ "$UPDATING" = 1 ]]; then msg "Contabot actualizado ($VERSION)."; else msg "Contabot instalado ($VERSION)."; fi
echo "    Abre: http://${IP:-localhost}:$PORT" # NOSONAR (LAN, HTTP intencional)
echo "    Actualizar:  contabot-update      Estado:  systemctl status contabot"
