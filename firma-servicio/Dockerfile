# Servicio interno de firma digital de SGDI (DSS 6.5.1 de la Comisión Europea, LGPL-2.1).
FROM maven:3.9-eclipse-temurin-21 AS compilar
WORKDIR /src
COPY pom.xml .
RUN mvn -q -B dependency:go-offline
COPY src ./src
RUN mvn -q -B -o package -DskipTests

FROM eclipse-temurin:21-jre
RUN useradd --system --uid 10001 firma && mkdir -p /datos && chown firma /datos
WORKDIR /app
COPY --from=compilar /src/target/firma-servicio.jar /app/
COPY --from=compilar /src/target/lib /app/lib
USER firma
VOLUME ["/datos"]
EXPOSE 8095
ENV SGDI_FIRMA_PUERTO=8095 SGDI_FIRMA_DATOS=/datos
# Las direcciones de OCSP, CRL y TSA del BCCR se recuerdan 10 minutos y solo por IPv4: el DNS de Docker falla de vez en
# cuando y cada consulta fallida dejaba la validación esperando varios segundos.
ENTRYPOINT ["java", "-XX:MaxRAMPercentage=70", "-Dsun.net.inetaddr.ttl=600", "-Dsun.net.inetaddr.negative.ttl=2", "-Djava.net.preferIPv4Stack=true", "-jar", "/app/firma-servicio.jar"]
