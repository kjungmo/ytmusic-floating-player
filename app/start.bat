@echo off
setlocal
set "APP_DIR=%~dp0"
set "ROOT_DIR=%~dp0.."

if not exist "%APP_DIR%YtmFloatingPlayer.exe" (
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%ROOT_DIR%\Build-Portable.ps1" -SkipZip
  if errorlevel 1 (
    pause
    exit /b 1
  )
)

start "YouTube Music Floating Player" "%APP_DIR%YtmFloatingPlayer.exe"
