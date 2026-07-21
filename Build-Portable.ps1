[CmdletBinding()]
param(
    [switch]$SkipZip
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$appDir = Join-Path $root "app"
$extensionDir = Join-Path $root "extension"
$distDir = Join-Path $root "dist"
$portableDir = Join-Path $distDir "ytmusic-floating-player-portable"

function Find-CSharpCompiler {
    $candidates = @(
        (Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"),
        (Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe")
    )

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate) {
            return $candidate
        }
    }

    $fromPath = Get-Command csc.exe -ErrorAction SilentlyContinue
    if ($null -ne $fromPath) {
        return $fromPath.Source
    }

    throw "Could not find csc.exe. Install .NET Framework developer tools or run this on Windows 10/11."
}

$source = Join-Path $appDir "FloatingPlayer.cs"
$manifest = Join-Path $appDir "YtmFloatingPlayer.exe.manifest"
$exe = Join-Path $appDir "YtmFloatingPlayer.exe"
$tempExe = Join-Path $appDir "YtmFloatingPlayer.new.exe"
$compiler = Find-CSharpCompiler

Remove-Item -LiteralPath $tempExe -Force -ErrorAction SilentlyContinue

& $compiler @(
    "/nologo",
    "/target:winexe",
    "/out:$tempExe",
    "/win32manifest:$manifest",
    "/reference:System.Windows.Forms.dll",
    "/reference:System.Drawing.dll",
    "/reference:System.Web.Extensions.dll",
    $source
)

if ($LASTEXITCODE -ne 0) {
    throw "C# build failed with exit code $LASTEXITCODE."
}

try {
    Move-Item -LiteralPath $tempExe -Destination $exe -Force
}
catch {
    throw "Built $tempExe, but could not replace $exe. Close the floating player and run the build again."
}

if ($SkipZip) {
    Write-Host "Built $exe"
    return
}

$portableAppDir = Join-Path $portableDir "app"
$portableExtensionDir = Join-Path $portableDir "extension"
New-Item -ItemType Directory -Force -Path $portableAppDir, $portableExtensionDir | Out-Null

Copy-Item -LiteralPath $exe -Destination (Join-Path $portableAppDir "YtmFloatingPlayer.exe") -Force
Copy-Item -LiteralPath $manifest -Destination (Join-Path $portableAppDir "YtmFloatingPlayer.exe.manifest") -Force
Copy-Item -LiteralPath (Join-Path $appDir "start.bat") -Destination (Join-Path $portableAppDir "start.bat") -Force
Copy-Item -Path (Join-Path $extensionDir "*") -Destination $portableExtensionDir -Recurse -Force
Copy-Item -LiteralPath (Join-Path $root "PORTABLE_README_KO.md") -Destination (Join-Path $portableDir "README_KO.md") -Force

$zipPath = Join-Path $distDir "ytmusic-floating-player-portable.zip"
Compress-Archive -Path (Join-Path $portableDir "*") -DestinationPath $zipPath -Force
Write-Host "Built $zipPath"
