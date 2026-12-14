#!/usr/bin/env bash
# Crea un contenedor LXC en Proxmox VE con Contabot instalado (o lo actualiza).
#   Crear:        bash -c "$(curl -fsSL https://github.com/wxberroa/contabot/releases/latest/download/proxmox-lxc.sh)"
#   Actualizar:   CTID=105 bash -c "$(curl -fsSL https://github.com/wxberroa/contabot/releases/latest/download/proxmox-lxc.sh)" update
# Variables opcionales: CTID, CT_NAME=contabot, CORES=2, RAM=1024, DISK=8, STORAGE, BRIDGE=vmbr0, CONTABOT_VERSION.
set -euo pipefail

REPO="wxberroa/contabot"
INSTALL_URL="https://github.com/$REPO/releases/latest/download/install.sh"

msg()  { printf '\033[1;32m==>\033[0m %s\n' "$*"; }
fail() { printf '\033[1;31mError:\033[0m %s\n' "$*" >&2; exit 1; }

command -v pct >/dev/null && command -v pveam >/dev/null || fail "Ejecútalo en el host de Proxmox VE."
[[ "$(id -u)" = 0 ]] || fail "Ejecútalo como root."

# ── Actualizar un contenedor existente ─────────────────────────────────────────────────────
if [[ "${1:-}" = "update" ]]; then
  [[ -n "${CTID:-}" ]] || fail "Indica el contenedor: CTID=105 … update"
  pct status "$CTID" | grep -q running || fail "El contenedor $CTID no está en marcha."
  pct exec "$CTID" -- bash -c "curl --proto '=https' --tlsv1.2 -fsSL $INSTALL_URL | CONTABOT_VERSION='${CONTABOT_VERSION:-}' bash"
  exit 0
fi

CTID="${CTID:-$(pvesh get /cluster/nextid)}"
CT_NAME="${CT_NAME:-contabot}"
CORES="${CORES:-2}"
RAM="${RAM:-1024}"
DISK="${DISK:-8}"
BRIDGE="${BRIDGE:-vmbr0}"

# Almacenamiento: el primero que admita discos de contenedor (si no se indica).
STORAGE="${STORAGE:-$(pvesm status --content rootdir | awk 'NR>1 {print $1; exit}')}"
[[ -n "$STORAGE" ]] || fail "No hay almacenamiento para contenedores. Indica STORAGE=…"

# Plantilla Debian más reciente.
msg "Buscando plantilla de Debian…"
pveam update >/dev/null
TEMPLATE="$(pveam available --section system | awk '/debian-1[0-9]-standard/ {print $2}' | sort -V | tail -n1)"
[[ -n "$TEMPLATE" ]] || fail "No se encontró plantilla de Debian."
TPL_STORAGE="$(pvesm status --content vztmpl | awk 'NR>1 {print $1; exit}')"
pveam list "$TPL_STORAGE" | grep -q "$TEMPLATE" || { msg "Descargando $TEMPLATE…"; pveam download "$TPL_STORAGE" "$TEMPLATE" >/dev/null; }

msg "Creando el contenedor $CTID ($CT_NAME)…"
pct create "$CTID" "$TPL_STORAGE:vztmpl/$TEMPLATE" \
  --hostname "$CT_NAME" --cores "$CORES" --memory "$RAM" --swap 512 \
  --rootfs "$STORAGE:$DISK" --net0 "name=eth0,bridge=$BRIDGE,ip=dhcp" \
  --unprivileged 1 --features nesting=0 --onboot 1 --ostype debian \
  --description "Contabot — finanzas del hogar (https://github.com/$REPO)" >/dev/null
pct start "$CTID"

msg "Esperando red…"
for _ in $(seq 1 30); do
  pct exec "$CTID" -- getent hosts github.com >/dev/null 2>&1 && break
  sleep 2
done
pct exec "$CTID" -- getent hosts github.com >/dev/null 2>&1 || fail "El contenedor no tiene salida a Internet."

pct exec "$CTID" -- bash -c "apt-get update -qq && apt-get install -y -qq curl ca-certificates >/dev/null"
pct exec "$CTID" -- bash -c "curl --proto '=https' --tlsv1.2 -fsSL $INSTALL_URL | CONTABOT_VERSION='${CONTABOT_VERSION:-}' bash"

IP="$(pct exec "$CTID" -- hostname -I | awk '{print $1}')"
msg "Listo. Contabot en http://$IP:8080 (contenedor $CTID)." # NOSONAR (LAN, HTTP intencional)
echo "    Actualizar: dentro del contenedor, 'contabot-update'; o desde el host: CTID=$CTID <este script> update"
