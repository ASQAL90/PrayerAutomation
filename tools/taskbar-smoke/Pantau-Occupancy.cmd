@echo off
setlocal EnableExtensions
cd /d "%~dp0"
if not exist "TaskbarVisualSmoke.exe" (
  echo TaskbarVisualSmoke.exe tidak ditemukan. Ekstrak seluruh isi ZIP terlebih dahulu.
  pause
  exit /b 1
)
echo.
echo Mode pengamatan ruang terpakai taskbar berjalan 60 detik tanpa mengirim tombol dan tanpa memasang panel.
echo Tampilkan taskbar Layar utama, tahan sekitar 3 detik, lalu jauhkan kursor.
echo Ulangi untuk taskbar layar sekunder. Pada sembunyi otomatis, tampilkan satu taskbar saja.
echo.
TaskbarVisualSmoke.exe --occupancy --seconds 60
set "CODE=%ERRORLEVEL%"
echo.
echo Jika laporan dibuat, buka laporan.html atau laporan.json dari folder hasil-uji-taskbar secara manual.
if not "%CODE%"=="0" echo Pengamatan ruang terpakai berakhir dengan kode %CODE%. Periksa laporan untuk detail.
pause
exit /b %CODE%
