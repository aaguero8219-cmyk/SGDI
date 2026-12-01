#!/bin/sh
# Vigilancia básica de SGDI para el cron del servidor (cada 5 minutos):
#   */5 * * * * /opt/sgdi/deploy/monitoreo/vigilar.sh >> /var/log/sgdi-vigilar.log 2>&1
# Revisa: salud de la API y la base (/salud por HTTPS), vencimiento del certificado, espacio en disco, contenedores
# caídos y antigüedad del último respaldo. Si algo falla, avisa a SGDI_ALERTA_URL (webhook de Teams, Slack o similar,
# recibe JSON {"text": "..."}) y, si existe el comando «mail», a SGDI_ALERTA_CORREO. Solo avisa al cambiar de estado.
set -u
DIR=$(cd "$(dirname "$0")/.." && pwd)
[ -f "$DIR/.env.prod" ] && . "$DIR/.env.prod"
DOMINIO="${SGDI_DOMINIO:?Defina SGDI_DOMINIO}"
ESTADO=/var/tmp/sgdi-vigilar.estado
COMPOSE="docker compose -f $DIR/compose.prod.yaml --env-file $DIR/.env.prod"
problemas=""
falla() { problemas="${problemas}- $1\n"; }

# 1. Salud de punta a punta (proxy → web → API → base).
codigo=$(curl -s -o /dev/null -w '%{http_code}' --max-time 15 "https://$DOMINIO/salud" || echo 000)
[ "$codigo" = "200" ] || falla "La verificación de salud respondió $codigo."

# 2. Certificado: avisa con 14 días de anticipación.
vence=$(echo | openssl s_client -servername "$DOMINIO" -connect "$DOMINIO:443" 2>/dev/null | openssl x509 -noout -enddate 2>/dev/null | cut -d= -f2)
if [ -n "$vence" ]; then
  dias=$(( ($(date -d "$vence" +%s) - $(date +%s)) / 86400 ))
  [ "$dias" -ge 14 ] || falla "El certificado HTTPS vence en $dias días."
else
  falla "No se pudo leer el certificado HTTPS."
fi

# 3. Espacio en disco del almacenamiento de Docker (y de los respaldos, si están en otra ruta).
for ruta in /var/lib/docker "${SGDI_RESPALDOS_DIR:-}"; do
  [ -n "$ruta" ] && [ -d "$ruta" ] || continue
  uso=$(df -P "$ruta" | awk 'NR==2 {gsub("%","",$5); print $5}')
  [ "$uso" -lt 85 ] || falla "El disco de $ruta está al $uso %."
done

# 4. Contenedores que no están corriendo o están enfermos.
caidos=$($COMPOSE ps --format '{{.Service}} {{.State}} {{.Health}}' 2>/dev/null | awk '$2 != "running" || $3 == "unhealthy" {print $1}' | tr '\n' ' ')
[ -z "$caidos" ] || falla "Contenedores con problemas: $caidos"

# 5. Respaldo de las últimas 26 horas.
marca=$($COMPOSE exec -T api cat /respaldos/ultimo.json 2>/dev/null || true)
if [ -z "$marca" ]; then
  falla "No hay registro de respaldos."
else
  echo "$marca" | grep -q '"ok":true' || falla "El último respaldo falló."
  fecha=$(echo "$marca" | sed -n 's/.*"fecha":"\([^"]*\)".*/\1/p')
  [ -n "$fecha" ] && [ $(( $(date +%s) - $(date -d "$fecha" +%s) )) -lt 93600 ] || falla "El último respaldo tiene más de 26 horas."
fi

# Aviso solo al cambiar de estado (evita repetir cada 5 minutos).
anterior=$(cat "$ESTADO" 2>/dev/null || echo "")
actual=$(printf "%b" "$problemas" | sha256sum | cut -c1-16)
[ "$actual" = "$anterior" ] && exit 0
echo "$actual" > "$ESTADO"
if [ -n "$problemas" ]; then texto="SGDI ($DOMINIO) necesita atención:\n$problemas"; else texto="SGDI ($DOMINIO) volvió a la normalidad."; fi
echo "$(date -Is) $(printf "%b" "$texto" | tr '\n' ' ')"
if [ -n "${SGDI_ALERTA_URL:-}" ]; then
  cuerpo=$(printf "%b" "$texto" | sed 's/\\/\\\\/g; s/"/\\"/g' | awk '{printf "%s\\n", $0}')
  curl -s --max-time 15 -H 'Content-Type: application/json' -d "{\"text\":\"$cuerpo\"}" "$SGDI_ALERTA_URL" > /dev/null || true
fi
if [ -n "${SGDI_ALERTA_CORREO:-}" ] && command -v mail > /dev/null; then
  printf "%b" "$texto" | mail -s "SGDI: estado del servidor" "$SGDI_ALERTA_CORREO" || true
fi
