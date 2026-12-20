# Pone en marcha la sección de sesiones y actas: restaura dotnet-ef, compila, genera la migración «ActasSesiones»
# (solo la primera vez) y corre las pruebas de actas y acuerdos.
#   .\herramientas\actas-sesiones.ps1
$ErrorActionPreference = 'Continue'
$env:DOTNET_ROOT = 'C:\proyectos\herramientas\dotnet'
$env:PATH = "C:\proyectos\herramientas\dotnet;$env:PATH"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Set-Location (Join-Path $PSScriptRoot '..\backend')

Write-Host '== Herramientas' -ForegroundColor Cyan
dotnet tool restore
if ($LASTEXITCODE -ne 0) { throw 'No se pudo restaurar dotnet-ef.' }

Write-Host '== Compilación' -ForegroundColor Cyan
dotnet build Sgdi.slnx -c Debug
if ($LASTEXITCODE -ne 0) { throw 'La compilación falló: copie los errores y envíelos.' }

$migraciones = 'src\Sgdi.Infraestructura\Datos\Migraciones'
if (-not (Get-ChildItem $migraciones -Filter '*_ActasSesiones.cs')) {
  Write-Host '== Migración ActasSesiones' -ForegroundColor Cyan
  dotnet ef migrations add ActasSesiones --project src\Sgdi.Infraestructura --startup-project src\Sgdi.Api --output-dir Datos\Migraciones --no-build
  if ($LASTEXITCODE -ne 0) { throw 'No se pudo generar la migración.' }
} else {
  Write-Host '(La migración ActasSesiones ya existe.)' -ForegroundColor Yellow
}

Write-Host '== Pruebas' -ForegroundColor Cyan
dotnet test tests\Sgdi.Pruebas --filter "FullyQualifiedName~PruebasActas|FullyQualifiedName~PruebasAcuerdos"
if ($LASTEXITCODE -ne 0) { throw 'Hay pruebas que fallan: copie la salida y envíela.' }
Write-Host 'Listo: la migración se aplica sola al arrancar la API (Database.MigrateAsync).' -ForegroundColor Green
