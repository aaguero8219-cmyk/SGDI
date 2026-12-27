# Respaldos de SGDI: misma versión de PostgreSQL que la base (pg_dump/pg_restore compatibles) más openssl para cifrar.
FROM postgres:17-alpine
RUN apk add --no-cache openssl tar gzip coreutils
COPY respaldar.sh restaurar.sh programar.sh probar-restauracion.sh /usr/local/bin/
RUN chmod +x /usr/local/bin/respaldar.sh /usr/local/bin/restaurar.sh /usr/local/bin/programar.sh /usr/local/bin/probar-restauracion.sh
ENTRYPOINT ["/usr/local/bin/programar.sh"]
