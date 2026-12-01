#!/bin/sh
# Respaldo de SGDI: base de datos (pg_dump formato custom) y archivos cifrados (tar.gz), en una carpeta por fecha.
# - Los archivos ya están cifrados con la KEK; la base guarda las claves envueltas de cada versión: SIN LA KEK EL
#   RESPALDO NO SIRVE. Guarde la KEK en una bóveda, separada de los respaldos.
# - Con SGDI_RESPALDO_CLAVE, el paquete se cifra además con AES-256 (openssl, PBKDF2) antes de salir del servidor.
# - Deja el resultado en /marca/ultimo.json (lo muestra «Preparación para producción») y borra los respaldos
#   de más de SGDI_RESPALDO_DIAS días.
set -eu
# La contraseña puede llegar como PGPASSWORD o como SGDI_DB_CLAVE (el mismo .env del despliegue).
export PGPASSWORD="${PGPASSWORD:-${SGDI_DB_CLAVE:-}}"
DIAS="${SGDI_RESPALDO_DIAS:-14}"
FECHA=$(date -u +%Y%m%dT%H%M%SZ)
DESTINO="/respaldos/$FECHA"
TMP="$DESTINO.parcial"
MARCA=/marca/ultimo.json

marca() { # $1 ok (true/false) $2 mensaje $3 bytes
  printf '{"fecha":"%s","ok":%s,"base":"%s","archivos":"%s","bytes":%s,"mensaje":"%s"}\n' \
    "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$1" "$FECHA/base.dump${CIFRADO:-}" "$FECHA/archivos.tar.gz${CIFRADO:-}" "${3:-null}" "$2" > "$MARCA.tmp"
  mv "$MARCA.tmp" "$MARCA"
}
trap 'marca false "Interrumpido o con error; revise el registro del contenedor."; rm -rf "$TMP"' EXIT

mkdir -p "$TMP"
echo "[$FECHA] Respaldando la base de datos…"
pg_dump --format=custom --compress=6 --no-owner --file="$TMP/base.dump"
pg_restore --list "$TMP/base.dump" > /dev/null   # comprueba que el volcado se puede leer
echo "[$FECHA] Respaldando los archivos cifrados…"
tar -C /datos -czf "$TMP/archivos.tar.gz" archivos

CIFRADO=""
if [ -n "${SGDI_RESPALDO_CLAVE:-}" ]; then
  for f in base.dump archivos.tar.gz; do
    openssl enc -aes-256-cbc -pbkdf2 -iter 600000 -salt -pass env:SGDI_RESPALDO_CLAVE -in "$TMP/$f" -out "$TMP/$f.enc"
    rm "$TMP/$f"
  done
  CIFRADO=".enc"
fi
( cd "$TMP" && sha256sum * > SHA256SUMS )
mv "$TMP" "$DESTINO"

BYTES=$(du -sb "$DESTINO" | cut -f1)
find /respaldos -mindepth 1 -maxdepth 1 -type d -name '20*Z' -mtime +"$DIAS" -exec rm -rf {} +
trap - EXIT
marca true "Correcto" "$BYTES"
echo "[$FECHA] Listo: $DESTINO ($BYTES bytes)."
