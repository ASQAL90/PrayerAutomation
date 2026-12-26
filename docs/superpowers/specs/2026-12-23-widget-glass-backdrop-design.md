# Efek kaca widget dan Dashboard yang ikut memudar

## Tujuan

Latar belakang yang terlihat di balik widget jadwal dan panel taskbar harus buram seperti kaca, bukan hanya tembus pandang. Slider kepekatan tetap mengatur seberapa pekat latar itu, dan Dashboard jadwal ikut berubah.

## Keputusan

- Efek kaca memakai Acrylic lewat `SetWindowCompositionAttribute` dengan mode `ACCENT_ENABLE_ACRYLICBLURBEHIND`. Ini memburamkan isi yang benar-benar berada di belakang jendela.
- Syarat efek: Windows 10 build 17134 atau lebih baru dan opsi efek transparansi Windows aktif. Bila syarat tidak terpenuhi atau panggilan gagal, widget kembali ke latar tembus pandang biasa tanpa blur.
- Warisan efek hanya memakai warna latar tema. Alpha tint dibatasi paling pekat 82% agar blur tetap terlihat di slider 100%. Saat efek kaca aktif, kuas latar WPF dibuat transparan supaya tidak menutupi blur. Saat efek kaca tidak aktif, kuas latar memakai alpha persen seperti sebelumnya.
- Cakupan: widget desktop utama, widget desktop di layar tambahan, widget Detail di desktop, Dashboard jadwal taskbar, panel taskbar yang tertanam, dan panel taskbar hamparan sementara. Panel taskbar yang tertanam tetap dicoba; bila Windows menolak, ia memakai latar tembus pandang biasa.
- Dashboard jadwal taskbar mengikuti slider **Kepekatan widget taskbar**. Dashboard desktop dan widget desktop mengikuti slider **Kepekatan widget desktop**.
- Pada widget desktop, `Window.Opacity` bernilai `1` saat tampil dan `0` saat auto-hide. Slider hanya mengubah alpha satu lapisan latar. Latar widget memakai satu kuas atau bidang saja, tanpa lapisan kedua di belakang teks, sehingga seluruh bentuk memudar seragam. Saat auto-hide atau jendela disembunyikan, efek Acrylic dilepas supaya tidak ada kotak blur yang tertinggal; saat widget tampil lagi efek dipasang ulang. Dashboard taskbar tidak memakai opacity jendela untuk auto-hide.
- Selama Acrylic aktif pada widget desktop Windows 11, jendela memakai DWM rounding dan bingkai WPF disamakan dengan radius DWM (4 atau 8 DIP) sehingga kilau Acrylic terpotong mengikuti sudut tanpa kotak persegi. Region jendela GDI tidak dipakai karena tidak memotong efek `SetWindowCompositionAttribute`. Pada Windows 10 atau saat efek transparansi mati, widget memakai latar tembus pandang WPF membulat tanpa blur. Saat auto-hide, jendela Acrylic disembunyikan secara native dan ditampilkan kembali saat kursor menjauh.
- Panel taskbar memakai satu lapisan latar yang sama, jadi kepekatan rendah tidak memunculkan kotak atau salinan kedua yang bertumpuk.
- Perubahan slider hanya mengubah tampilan tanpa membangun ulang tata letak widget atau memuat ulang jadwal.
- Tidak ada perubahan pada logika penempatan taskbar, guard, histeresis, atau cakupan OS widget taskbar.

## Teks bantuan pengaturan

- Desktop: "Semakin kecil, latar widget desktop makin tembus pandang. Teks tetap pekat di atas warna tema agar mudah dibaca. Bila efek kaca Windows aktif, latar di belakangnya ikut diburamkan."
- Taskbar: "Semakin kecil, latar widget taskbar dan Dashboard jadwal makin tembus pandang. Teks tetap pekat di atas warna tema agar mudah dibaca. Bila efek kaca Windows aktif, latar di belakangnya ikut diburamkan."

## Verifikasi

- Tes logika murni untuk dukungan versi Windows, batas tint, dan penyusunan warna Acrylic.
- Assertion sumber dan tes kompilasi proyek WPF di Linux.
- Verifikasi visual dan perilaku runtime tetap `build-only visual=unverified` sampai diuji di PC Windows pengguna.

### Hasil verifikasi fix41 — 24 Desember 2026

- Pengujian di PC Windows dilakukan pada dua monitor: monitor fisik 1920×1200 @125% dan satu monitor virtual 1920×1080 @100% dari Virtual Display Driver, dengan StartAllBack legacy aktif. Widget desktop diperiksa pada kepekatan 50%: sudut kaca mengikuti pembulatan DWM tanpa kotak persegi; auto-hide menyembunyikan jendela primer secara native, widget sekunder tetap tampil, dan widget primer kembali setelah kursor menjauh.
- StartAllBack diuji dengan `TaskbarCenterIcons=0`, `1`, dan `2`, serta `TaskbarAl=0` dan `1`. Panel tampil pada setiap kombinasi, termasuk saat tombol Widgets/Weather berada di kiri (TaskbarAl=1) maupun di kanan. Taskbar primer yang diisi 11 jendela uji sampai penuh menyembunyikan panel primer, sedangkan panel taskbar sekunder tetap tampil; setelah jendela uji ditutup panel primer muncul kembali.
- Hasil tes: `TaskbarPanelLayoutSmoke` **283/283 PASS**, `TaskbarPolicySmoke` **PASS**, `PrayerUiLogicSmoke` **PASS** di Windows dengan `prayer_core.dll` x64.

### Widget mini taskbar native

- Saat taskbar native Windows 11 terlalu tipis untuk panel normal/ringkas (Small 32 px @100% atau 40 px @125%), panel memakai mode mini: horizontal satu baris berisi ikon dan teks yang bergantian tiap 5 detik antara jam sholat berikutnya (HH:mm) dan hitung mundur (HH:MM:SS); vertikal berupa ikon di atas HH / ·· / MM / ·· / SS atau HH / ·· / MM. Mode mini tidak dipakai untuk menambal celah sempit taskbar normal.

