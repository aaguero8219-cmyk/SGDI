<#
.SYNOPSIS
  Prepara los manifiestos de los complementos de Office con el dominio de la institución.
.EXAMPLE
  .\preparar.ps1 -Dominio sgdi.miinstitucion.go.cr
#>
param(
    [Parameter(Mandatory)][ValidatePattern('^[a-z0-9.-]+$')][string]$Dominio
)
$ErrorActionPreference = 'Stop'
$salida = Join-Path $PSScriptRoot 'salida'
New-Item -ItemType Directory -Force $salida | Out-Null
foreach ($app in 'outlook', 'word') {
    $xml = Get-Content -Raw -Encoding UTF8 (Join-Path $PSScriptRoot "$app\manifest.xml")
    $xml = $xml.Replace('sgdi.ejemplo.go.cr', $Dominio)
    # Identificador propio de cada institución: se deriva del dominio para que sea estable entre ejecuciones.
    $md5 = [System.Security.Cryptography.MD5]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes("$app|$Dominio"))
    $id = [guid]::new($md5).ToString()
    $xml = [regex]::Replace($xml, '<Id>[^<]+</Id>', "<Id>$id</Id>", 1)
    $destino = Join-Path $salida "$app-manifest.xml"
    [IO.File]::WriteAllText($destino, $xml, [Text.UTF8Encoding]::new($false))
    [xml](Get-Content -Raw $destino) | Out-Null   # valida que sigue siendo XML bien formado
    Write-Host "Listo: $destino (Id $id)"
}
