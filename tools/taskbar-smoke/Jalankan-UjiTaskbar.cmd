@echo off
setlocal EnableExtensions
cd /d "%~dp0"
if not exist "TaskbarVisualSmoke.exe" (
  echo TaskbarVisualSmoke.exe tidak ditemukan. Ekstrak seluruh isi ZIP terlebih dahulu.
  pause
  exit /b 1
)
set "NO_PAUSE="
for %%A in (%*) do (
  if /I "%%~A"=="--no-pause" set "NO_PAUSE=1"
)
TaskbarVisualSmoke.exe %*
set "CODE=%ERRORLEVEL%"
echo.
if not "%CODE%"=="0" echo Uji selesai dengan kode %CODE%. Periksa laporan untuk detail.
if not defined NO_PAUSE pause
exit /b %CODE%
