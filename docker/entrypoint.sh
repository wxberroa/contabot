#!/bin/bash
# Arranca PostgreSQL (configurado en el primer arranque) y la app en el mismo contenedor.
set -euo pipefail

# Todo lo persistente vive bajo /data (base de datos, contraseña y claves de cookies):
# basta con mapear una carpeta externa a /data.
DATA=/data
PGDATA="$DATA/postgres"   # (la imagen base define su propio PGDATA: se sobrescribe)
SECRET="$DATA/.contabot-password"
export PGDATA
KEYS="${DataProtection__KeysPath:-$DATA/keys}"
mkdir -p "$KEYS"
chown -R app "$KEYS"


# Con una base externa (ConnectionStrings__Contabot) no se arranca la interna.
if [[ -n "${ConnectionStrings__Contabot:-}" ]]; then
  cd /app
  exec gosu app dotnet Contabot.Web.dll
fi

mkdir -p "$PGDATA"
chown postgres:postgres "$DATA" "$PGDATA"
if [[ ! -s "$PGDATA/PG_VERSION" ]]; then
  # Contraseña propia (o la de POSTGRES_PASSWORD si se define); se guarda junto a los datos.
  PW="${POSTGRES_PASSWORD:-$(head -c 24 /dev/urandom | base64 | tr -dc 'A-Za-z0-9')}"
  printf '%s' "$PW" > "$SECRET" && chown postgres:postgres "$SECRET" && chmod 600 "$SECRET"
  gosu postgres initdb -D "$PGDATA" -U contabot --auth=scram-sha-256 --pwfile="$SECRET" >/dev/null
  echo "listen_addresses = '127.0.0.1'" >> "$PGDATA/postgresql.conf"
  gosu postgres pg_ctl -D "$PGDATA" -o "-c listen_addresses=''" -w start >/dev/null
  PGPASSWORD="$PW" gosu postgres createdb -h /var/run/postgresql -U contabot contabot
  gosu postgres pg_ctl -D "$PGDATA" -m fast -w stop >/dev/null
fi

PW="$(cat "$SECRET")"
gosu postgres postgres -D "$PGDATA" &
PG=$!
until gosu postgres pg_isready -q -h 127.0.0.1 -d contabot -U contabot; do
  kill -0 "$PG" 2>/dev/null || { echo "PostgreSQL no arrancó" >&2; exit 1; }
  sleep 0.5
done

# NOSONAR: el nombre lo exige la configuración de .NET
export ConnectionStrings__Contabot="${ConnectionStrings__Contabot:-Host=127.0.0.1;Port=5432;Database=contabot;Username=contabot;Password=$PW}"
cd /app
gosu app dotnet Contabot.Web.dll &
APP=$!

stop() { kill -TERM "$APP" 2>/dev/null || true; wait "$APP" 2>/dev/null || true
         kill -INT "$PG" 2>/dev/null || true; wait "$PG" 2>/dev/null || true; }
trap 'stop; exit 0' TERM INT
# Si cualquiera de los dos muere, se apaga todo y el contenedor se reinicia.
wait -n "$APP" "$PG" || true
stop
exit 1
