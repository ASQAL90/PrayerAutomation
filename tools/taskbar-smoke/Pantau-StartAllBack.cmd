@echo off
setlocal EnableExtensions
cd /d "%~dp0"
if not exist "TaskbarVisualSmoke.exe" (
  echo TaskbarVisualSmoke.exe tidak ditemukan. Ekstrak seluruh isi ZIP terlebih dahulu.
  pause
  exit /b 1
)
echo.
echo Mode pengamatan StartAllBack berjalan 120 detik tanpa mengirim tombol dan tanpa memasang panel.
echo Tampilkan taskbar pada posisi penuh (atas, kiri, kanan, atau bawah), tahan sekitar 3 detik, lalu jauhkan kursor.
echo Bila widget Ayo Jama'ah terlihat, klik Detail secara manual sekali.
echo Ulangi untuk posisi atau mode taskbar lain selama pengamatan.
echo.
TaskbarVisualSmoke.exe --startallback --seconds 120
set "CODE=%ERRORLEVEL%"
echo.
echo Jika laporan dibuat, buka laporan.html atau laporan.json dari folder hasil-uji-taskbar secara manual.
if not "%CODE%"=="0" echo Pengamatan StartAllBack berakhir dengan kode %CODE%. Periksa laporan untuk detail.
pause
exit /b %CODE%
