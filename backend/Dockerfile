# API del SGDI (.NET 11). Imagen final sin SDK, usuario sin privilegios.
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS compilar
WORKDIR /src
COPY global.json Directory.Build.props Directory.Packages.props .editorconfig ./
COPY src/Sgdi.Dominio/Sgdi.Dominio.csproj src/Sgdi.Dominio/
COPY src/Sgdi.Infraestructura/Sgdi.Infraestructura.csproj src/Sgdi.Infraestructura/
COPY src/Sgdi.Api/Sgdi.Api.csproj src/Sgdi.Api/
RUN dotnet restore src/Sgdi.Api/Sgdi.Api.csproj
COPY src/ src/
RUN dotnet publish src/Sgdi.Api/Sgdi.Api.csproj -c Release -o /app --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0 AS final
WORKDIR /app
ENV ASPNETCORE_URLS=http://+:8080 \
    DOTNET_CLI_TELEMETRY_OPTOUT=1
# OCR para la búsqueda de contenido: imágenes y PDF escaneados (Tesseract español/inglés + Poppler).
RUN apt-get update \
 && apt-get install -y --no-install-recommends tesseract-ocr tesseract-ocr-spa tesseract-ocr-eng poppler-utils curl \
 && rm -rf /var/lib/apt/lists/*
COPY --from=compilar /app .
# Carpeta de archivos cifrados (o punto de montaje del NAS) propiedad del usuario sin privilegios.
RUN mkdir -p /datos/archivos && chown $APP_UID /datos/archivos && chmod 700 /datos/archivos
USER $APP_UID
EXPOSE 8080
# Salud: GET /salud (lo consulta el orquestador o el balanceador).
HEALTHCHECK --interval=30s --timeout=5s --start-period=60s --retries=3 CMD curl -fsS http://localhost:8080/salud || exit 1
ENTRYPOINT ["dotnet", "Sgdi.Api.dll"]
