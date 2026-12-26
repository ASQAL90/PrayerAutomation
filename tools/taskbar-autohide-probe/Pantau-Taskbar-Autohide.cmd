@echo off
setlocal
chcp 65001 >nul
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Pantau-Taskbar-Autohide.ps1" %*
echo.
echo Tekan tombol apa saja untuk menutup.
pause >nul
