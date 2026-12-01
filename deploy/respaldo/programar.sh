#!/bin/sh
# Ejecuta respaldar.sh una vez al día a la hora SGDI_RESPALDO_HORA (HH:MM, zona TZ). Sin cron: un ciclo simple que
# sobrevive a reinicios del contenedor. Para un respaldo inmediato:  docker compose ... exec respaldo respaldar.sh
set -u
HORA="${SGDI_RESPALDO_HORA:-02:30}"
echo "Respaldos programados todos los días a las $HORA ($(date +%Z))."
while true; do
  ahora=$(date +%s)
  objetivo=$(date -d "$(date +%Y-%m-%d) $HORA" +%s)
  [ "$objetivo" -le "$ahora" ] && objetivo=$((objetivo + 86400))
  sleep $((objetivo - ahora))
  /usr/local/bin/respaldar.sh || echo "El respaldo falló (ver /marca/ultimo.json)."
done
