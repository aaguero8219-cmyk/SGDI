#!/bin/sh
# Ejecuta respaldar.sh una vez al día a la hora SGDI_RESPALDO_HORA (HH:MM, zona TZ). Sin cron: un ciclo simple que
# sobrevive a reinicios del contenedor. Para un respaldo inmediato:  docker compose ... exec respaldo respaldar.sh
# El día SGDI_RESTAURACION_DIA de cada mes (1 por omisión; 0 la apaga), después del respaldo, corre la prueba de
# restauración (probar-restauracion.sh): restaura en una base aparte para comprobar que el respaldo sirve.
set -u
HORA="${SGDI_RESPALDO_HORA:-02:30}"
echo "Respaldos programados todos los días a las $HORA ($(date +%Z))."
while true; do
  ahora=$(date +%s)
  objetivo=$(date -d "$(date +%Y-%m-%d) $HORA" +%s)
  [ "$objetivo" -le "$ahora" ] && objetivo=$((objetivo + 86400))
  sleep $((objetivo - ahora))
  if sh /usr/local/bin/respaldar.sh; then
    DIA="${SGDI_RESTAURACION_DIA:-1}"
    if [ "$DIA" != "0" ] && [ "$(date +%-d)" = "$DIA" ]; then
      sh /usr/local/bin/probar-restauracion.sh || echo "La prueba de restauración falló (ver /marca/restauracion.json)."
    fi
  else
    echo "El respaldo falló (ver /marca/ultimo.json)."
  fi
done
