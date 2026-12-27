#!/bin/sh
# Prueba de restauración de SGDI (una vez al mes, después del respaldo; o a mano). NO toca la base ni los archivos reales:
#  1. Comprueba las huellas del último respaldo y lo descifra si va cifrado.
#  2. Lo restaura en una base APARTE (sgdi_restauracion, en el mismo servidor PostgreSQL) y extrae los archivos en
#     /restauracion/archivos (un volumen propio).
#  3. Deja /marca/restauracion.json con lo hecho. La API lo ve, descifra una muestra de documentos de esa copia, compara
#     sus huellas SHA-256, emite el acta y borra la base y los archivos de prueba.
# Uso a mano:  docker exec <contenedor-respaldo> sh /usr/local/bin/probar-restauracion.sh [carpeta-del-respaldo]
set -eu
export PGPASSWORD="${PGPASSWORD:-${SGDI_DB_CLAVE:-}}"
BASE_PRUEBA="${SGDI_RESTAURACION_BASE:-sgdi_restauracion}"
DESTINO=/restauracion
MARCA=/marca/restauracion.json
INICIO=$(date -u +%Y-%m-%dT%H:%M:%SZ)
RESPALDO="${1:-$(ls -1 /respaldos 2>/dev/null | grep -E '^20.*Z$' | sort | tail -n 1)}"

marca() { # $1 ok $2 mensaje
  printf '{"fecha":"%s","inicio":"%s","ok":%s,"respaldo":"%s","base":"%s","archivos":"%s","mensaje":"%s"}\n' \
    "$(date -u +%Y-%m-%dT%H:%M:%SZ)" "$INICIO" "$1" "$RESPALDO" "$BASE_PRUEBA" "$DESTINO/archivos" "$2" > "$MARCA.tmp"
  mv "$MARCA.tmp" "$MARCA"
}
trap 'marca false "La restauracion de prueba se interrumpio o fallo; revise el registro del contenedor de respaldos."; rm -rf "$DESTINO/tmp"' EXIT

[ -n "$RESPALDO" ] && [ -d "/respaldos/$RESPALDO" ] || { trap - EXIT; marca false "No hay respaldos que probar."; exit 2; }
[ -d "$DESTINO" ] || { trap - EXIT; marca false "Falta el volumen /restauracion en el contenedor de respaldos."; exit 4; }
ORIGEN="/respaldos/$RESPALDO"
echo "[$INICIO] Prueba de restauracion de $RESPALDO"
( cd "$ORIGEN" && sha256sum -c SHA256SUMS )
rm -rf "$DESTINO/tmp" "$DESTINO/archivos"
mkdir -p "$DESTINO/tmp"
for f in base.dump archivos.tar.gz; do
  if [ -f "$ORIGEN/$f.enc" ]; then
    [ -n "${SGDI_RESPALDO_CLAVE:-}" ] || { echo "El respaldo esta cifrado: defina SGDI_RESPALDO_CLAVE."; exit 3; }
    openssl enc -d -aes-256-cbc -pbkdf2 -iter 600000 -pass env:SGDI_RESPALDO_CLAVE -in "$ORIGEN/$f.enc" -out "$DESTINO/tmp/$f"
  else
    cp "$ORIGEN/$f" "$DESTINO/tmp/$f"
  fi
done

echo "Restaurando la base en $BASE_PRUEBA (aparte de la real)..."
dropdb --if-exists --force "$BASE_PRUEBA"
createdb "$BASE_PRUEBA"
pg_restore --no-owner --exit-on-error --dbname="$BASE_PRUEBA" "$DESTINO/tmp/base.dump"
echo "Extrayendo los archivos en $DESTINO/archivos..."
tar -C "$DESTINO" -xzf "$DESTINO/tmp/archivos.tar.gz"
# La API (otro usuario, sin privilegios) lee la copia y la borra al terminar.
chmod a+rwx "$DESTINO" && chmod -R a+rwX "$DESTINO/archivos"
rm -rf "$DESTINO/tmp"
trap - EXIT
marca true "Restaurado; falta que la API verifique la muestra."
echo "Listo: la API verifica la muestra y emite el acta."
