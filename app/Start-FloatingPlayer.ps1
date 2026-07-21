[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$appDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $appDir
$buildScript = Join-Path $root "Build-Portable.ps1"
$exe = Join-Path $appDir "YtmFloatingPlayer.exe"

if (-not (Test-Path -LiteralPath $exe)) {
    & $buildScript -SkipZip
}

Start-Process -FilePath $exe
