#Requires -Version 7
<#
.SYNOPSIS
  Empaqueta y firma los agentes de firma de SGDI para distribuirlos a la organización.

.DESCRIPTION
  1. Escribe firmador.json con los servidores autorizados (solo HTTPS) y la huella del certificado de firma de código.
  2. Publica el agente de Windows (un solo .exe, win-x64) y lo firma con Authenticode (signtool, SHA-256 y sello de tiempo).
  3. Arma el instalador .msi por usuario (WiX 5) y lo firma.
  4. Publica el agente de consola para Linux y macOS (x64 y arm64) en .tar.gz.
  5. Muestra la versión, la ruta y el SHA-256 que se cargan en Integraciones › Agente para la actualización automática.

  El certificado de firma de código se toma del almacén de Windows por su huella (-HuellaCertificado; puede estar en un
  token USB o HSM) y nunca se guarda en el repositorio. Sin -HuellaCertificado se genera un paquete SIN FIRMAR, que sirve
  solo para pruebas: el agente instalado no se actualizará solo.

.EXAMPLE
  ./agente/empaquetar.ps1 -Version 1.1.0 -Servidores https://sgdi.empresa.com -HuellaCertificado 0123ABCD… -Fabricante "Empresa S.A."
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [Parameter(Mandatory)][string[]]$Servidores,
    [string]$HuellaCertificado,
    [string]$Fabricante = 'SGDI',
    [string]$Tsa = 'http://timestamp.digicert.com',
    [string]$Salida = (Join-Path $PSScriptRoot 'dist'),
    # Solo el agente de Windows y su instalador (para probar rápido).
    [switch]$SoloWindows,
    # Sin incluir el runtime de .NET (los equipos deben tener instalado el .NET 11 Desktop Runtime).
    [switch]$DependeDelRuntime
)
$ErrorActionPreference = 'Stop'
foreach ($s in $Servidores) {
    if (-not ($s -match '^https://[^/]+/?$')) { throw "Servidor no válido: $s (use https://nombre, sin ruta)." }
}
$trabajo = Join-Path $Salida "trabajo-$Version"
Remove-Item $trabajo -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $trabajo, $Salida | Out-Null

# Huella SHA-256 del certificado de firma de código (la que el agente exige a sus actualizaciones).
$huellaSha256 = ''
if ($HuellaCertificado) {
    $cert = Get-ChildItem Cert:\CurrentUser\My, Cert:\LocalMachine\My | Where-Object Thumbprint -eq ($HuellaCertificado -replace '\s', '') | Select-Object -First 1
    if (-not $cert) { throw "No se encontró el certificado $HuellaCertificado en el almacén." }
    if (-not ($cert.EnhancedKeyUsageList.ObjectId -contains '1.3.6.1.5.5.7.3.3')) { throw 'El certificado no es de firma de código.' }
    $huellaSha256 = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($cert.RawData))
} else {
    Write-Warning 'Sin -HuellaCertificado: el paquete queda SIN FIRMAR (solo para pruebas).'
}
$config = [ordered]@{
    _comentario       = 'Servidores con los que el agente acepta hablar (fijados al instalar). Solo HTTPS.'
    huellaFirmaCodigo = $huellaSha256
    servidores        = @($Servidores | ForEach-Object { $_.TrimEnd('/') })
}

function Firmar([string]$archivo) {
    if (-not $HuellaCertificado) { return }
    $signtool = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\*\x64\signtool.exe" -ErrorAction SilentlyContinue | Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $signtool) { throw 'No se encontró signtool.exe (instale el Windows SDK).' }
    & $signtool.FullName sign /sha1 $HuellaCertificado /fd sha256 /tr $Tsa /td sha256 /d 'Agente de firma de SGDI' $archivo
    if ($LASTEXITCODE -ne 0) { throw "signtool falló al firmar $archivo." }
    & $signtool.FullName verify /pa /q $archivo
    if ($LASTEXITCODE -ne 0) { throw "La firma de $archivo no verifica." }
}

# ── Agente de Windows ──
$pubWin = Join-Path $trabajo 'win'
dotnet publish (Join-Path $PSScriptRoot 'SgdiFirmador/SgdiFirmador.csproj') -c Release -r win-x64 --self-contained ($DependeDelRuntime ? 'false' : 'true') `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:Version=$Version -o $pubWin
if ($LASTEXITCODE -ne 0) { throw 'Falló la publicación del agente de Windows.' }
$config | ConvertTo-Json | Set-Content (Join-Path $pubWin 'firmador.json') -Encoding utf8
Firmar (Join-Path $pubWin 'SgdiFirmador.exe')

dotnet build (Join-Path $PSScriptRoot 'instalador/SgdiFirmador.wixproj') -c Release -p:Version=$Version -p:Publicado=$pubWin `
    "-p:Fabricante=$Fabricante" -o (Join-Path $trabajo 'msi')
if ($LASTEXITCODE -ne 0) { throw 'Falló la construcción del instalador.' }
$msi = Join-Path $Salida "SgdiFirmador-$Version.msi"
Copy-Item (Join-Path $trabajo "msi/SgdiFirmador-$Version.msi") $msi -Force
Firmar $msi

# ── Agente de consola (Linux y macOS) ──
$cli = foreach ($rid in ($SoloWindows ? @() : @('linux-x64', 'linux-arm64', 'osx-x64', 'osx-arm64'))) {
    $dir = Join-Path $trabajo "cli-$rid"
    dotnet publish (Join-Path $PSScriptRoot 'SgdiFirmadorCli/SgdiFirmadorCli.csproj') -c Release -r $rid --self-contained ($DependeDelRuntime ? 'false' : 'true') `
        -p:PublishSingleFile=true -p:Version=$Version -o $dir
    if ($LASTEXITCODE -ne 0) { throw "Falló la publicación del agente de consola ($rid)." }
    $config | ConvertTo-Json | Set-Content (Join-Path $dir 'firmador.json') -Encoding utf8
    Get-ChildItem $dir -Filter *.pdb | Remove-Item
    $tgz = Join-Path $Salida "sgdi-firmador-$Version-$rid.tar.gz"
    tar -czf $tgz -C $dir .
    $tgz
}

# ── Resultado ──
$hashMsi = (Get-FileHash $msi -Algorithm SHA256).Hash
$sumas = @($msi) + $cli | ForEach-Object { "$((Get-FileHash $_ -Algorithm SHA256).Hash.ToLower())  $(Split-Path $_ -Leaf)" }
$sumas | Set-Content (Join-Path $Salida "SHA256SUMS-$Version.txt") -Encoding ascii
Remove-Item $trabajo -Recurse -Force
""
"Paquetes en $Salida"
$sumas
""
"Para la actualización automática, publique el .msi en el servidor (por ejemplo en /descargas/ de la web) y cargue en"
"Integraciones › Agente:"
"  Versión : $Version"
"  Ruta    : /descargas/SgdiFirmador-$Version.msi"
"  SHA-256 : $hashMsi"
if (-not $HuellaCertificado) { Write-Warning 'Paquete SIN FIRMAR: no lo distribuya en producción.' }
