#!/bin/sh
# Restaura un respaldo de SGDI (base y archivos). DESTRUCTIVO: reemplaza la base y los archivos actuales.
# Uso (con la API detenida):
#   docker compose -f deploy/compose.prod.yaml stop api
#   docker compose -f deploy/compose.prod.yaml run --rm -v sgdi_sgdi-archivos:/restaurar --entrypoint restaurar.sh respaldo 20261201T083000Z --si
#   docker compose -f deploy/compose.prod.yaml start api
# Sin «--si» solo comprueba el respaldo (huellas y que el volcado se pueda leer) sin tocar nada.
set -eu
# La contraseña puede llegar como PGPASSWORD o como SGDI_DB_CLAVE (el mismo .env del despliegue).
export PGPASSWORD="${PGPASSWORD:-${SGDI_DB_CLAVE:-}}"
[ $# -ge 1 ] || { echo "Uso: restaurar.sh <carpeta-del-respaldo> [--si]"; ls -1 /respaldos | grep -E '^20.*Z$' || true; exit 2; }
ORIGEN="/respaldos/$1"
[ -d "$ORIGEN" ] || { echo "No existe $ORIGEN"; exit 2; }
TMP=$(mktemp -d)
trap 'rm -rf "$TMP"' EXIT

echo "Comprobando huellas…"
( cd "$ORIGEN" && sha256sum -c SHA256SUMS )
for f in base.dump archivos.tar.gz; do
  if [ -f "$ORIGEN/$f.enc" ]; then
    [ -n "${SGDI_RESPALDO_CLAVE:-}" ] || { echo "El respaldo está cifrado: defina SGDI_RESPALDO_CLAVE."; exit 3; }
    openssl enc -d -aes-256-cbc -pbkdf2 -iter 600000 -pass env:SGDI_RESPALDO_CLAVE -in "$ORIGEN/$f.enc" -out "$TMP/$f"
  else
    cp "$ORIGEN/$f" "$TMP/$f"
  fi
done
pg_restore --list "$TMP/base.dump" > /dev/null
tar -tzf "$TMP/archivos.tar.gz" > /dev/null
echo "El respaldo $1 es íntegro y legible."

if [ "${2:-}" != "--si" ]; then echo "Comprobación únicamente (agregue --si para restaurar)."; exit 0; fi
echo "Restaurando la base de datos…"
pg_restore --clean --if-exists --no-owner --single-transaction --dbname="$PGDATABASE" "$TMP/base.dump"
echo "Restaurando los archivos…"
# Destino con escritura (el volumen de archivos montado en /restaurar; el de /datos/archivos es de solo lectura).
DESTINO="${SGDI_DESTINO_ARCHIVOS:-/restaurar}"
[ -d "$DESTINO" ] || { echo "Monte el volumen de archivos en $DESTINO (ver el uso arriba)."; exit 4; }
mkdir -p "$TMP/x" && tar -C "$TMP/x" -xzf "$TMP/archivos.tar.gz"
find "$DESTINO" -mindepth 1 -delete
cp -a "$TMP/x/archivos/." "$DESTINO/"
echo "Restauración completa. Inicie la API y verifique la integridad desde la ficha de algún documento."
