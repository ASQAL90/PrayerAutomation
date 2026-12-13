@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Cek-GambarLockScreen-v5.ps1"
echo.
echo Tekan tombol apa saja untuk menutup.
pause >nul
