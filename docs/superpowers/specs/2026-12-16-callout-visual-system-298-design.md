# Sistem visual callout Pengaturan untuk Ayo Jama'ah 2.9.8 Fix8

Status: disetujui pada 16 Desember 2026

Baseline source: `c3e1f96d1edfdae1d8efe50426d15e72e2518e0e`

Target rilis: 2.9.8 Fix8

## Tujuan

Callout di Pengaturan sekarang memakai beberapa kombinasi warna latar, border, dan radius yang berbeda. Perbedaan antara callout informasi, callout status, dan callout tindakan masih masuk akal. Namun, latar, border mode pill, dan radius belum mengikuti aturan yang sama.

Perubahan ini menyatukan callout dalam satu bahasa visual:

- callout informasi memakai gaya netral;
- callout status dan tindakan memakai aksen kiri;
- banner sukses dan peringatan tetap memakai warna semantik.

Tujuan ini tidak mencakup perubahan layout, perilaku pengingat, pemulihan lockscreen, installer, atau updater.

Pembaruan 16 Desember 2026: setelah uji PC, kotak **Status uji dan pemulihan** yang semula berukuran tetap 96 DIP dengan `ScrollViewer` internal tidak lagi memakai scrollbar sendiri. Kotak memakai tinggi minimum 120 DIP dan tumbuh bila pesan sangat panjang, sehingga pesan biasa muat tanpa gulir dan roda mouse di atasnya tetap menggulir halaman Pengaturan.

## Keputusan produk

Pengguna melihat dua keluarga callout:

| Keluarga | Peran | Latar | Border |
| --- | --- | --- | --- |
| Informasi | Penjelasan statis tanpa status langsung | `CalloutBackgroundBrush` | Netral 1 px di semua sisi |
| Status/tindakan | Status saat ini, hasil uji, atau tindakan pemulihan | `CalloutBackgroundBrush` | Aksen kiri 3 px |

Banner hasil yang sudah ada tetap memakai warna semantik:

- `DoneBanner` memakai `SuccessTextBrush`;
- `WarnBox` memakai `WarningTextBrush`.

Warna aksen hanya memperkuat hierarki. Makna callout tetap berasal dari judul, isi, status aksesibilitas, dan tindakan yang tersedia.

## Pendekatan yang dipertimbangkan

### Semua callout memakai satu gaya

Pendekatan ini paling seragam, tetapi menghilangkan perbedaan visual antara keterangan statis dan status atau tindakan yang perlu diperhatikan pengguna.

### Dua keluarga semantik

Kotak informasi memakai border netral. Kotak status dan tindakan memakai aksen kiri. Mode Windows tetap merupakan status ringkas, bukan keluarga visual tersendiri.

### Hanya memperbaiki penyimpangan

Perubahan minimum ini dapat memperbaiki beberapa perbedaan, tetapi tidak membuat aturan callout dapat dipakai lagi pada perubahan berikutnya.

Pendekatan dua keluarga semantik dipilih karena konsisten dengan mockup yang telah disetujui, mempertahankan hierarki yang berguna, dan menyentuh layout seminimal mungkin.

## Perubahan produksi

### Style bersama

Tiga style `Border` ditambahkan ke `Application.Resources` di `src/PrayerAutomation.UI/App.xaml`:

```xml
<Style x:Key="InfoCallout" TargetType="{x:Type Border}">
    <Setter Property="Background" Value="{DynamicResource CalloutBackgroundBrush}" />
    <Setter Property="BorderBrush" Value="{DynamicResource AppBorderBrush}" />
    <Setter Property="BorderThickness" Value="1" />
</Style>

<Style x:Key="StatusCallout" TargetType="{x:Type Border}">
    <Setter Property="Background" Value="{DynamicResource CalloutBackgroundBrush}" />
    <Setter Property="BorderBrush" Value="{DynamicResource AccentBrush}" />
    <Setter Property="BorderThickness" Value="3,0,0,0" />
</Style>

<Style x:Key="WarningStatusCallout" TargetType="{x:Type Border}"
       BasedOn="{StaticResource StatusCallout}">
    <Setter Property="BorderBrush" Value="{DynamicResource WarningTextBrush}" />
</Style>
```

Style tidak mengatur `CornerRadius`, `Padding`, `Margin`, `Width`, atau `Height`. Atribut lokal tersebut tetap dipertahankan agar radius, padding, dan tata letak tidak berubah tanpa alasan.

### Pemetaan elemen

| Elemen | Style | Perubahan |
| --- | --- | --- |
| `ReminderPreviewCallout` | `InfoCallout` | Latar menjadi `CalloutBackgroundBrush`; border netral 1 px |
| `LockScreenHistoryCallout` | `InfoCallout` | Style inline digantikan style bersama |
| `LockScreenModePill` | `StatusCallout` atau `WarningStatusCallout` | Latar callout dan aksen kiri 3 px |
| Kotak status uji dan pemulihan | `StatusCallout` | Style inline digantikan style bersama |
| Kotak **Layar kunci tidak sesuai mode?** | `StatusCallout` | Style inline digantikan style bersama |
| `ModePill` di `LockScreenModeRepairWindow` | `StatusCallout` | Mode Windows kini tampil sama dengan Pengaturan |

Kotak status uji dan pemulihan diberi nama `LockScreenStatusCallout`. Kotak perbaikan diberi nama `LockScreenRepairCallout`. Nama tersebut dipakai oleh regression test WPF.

### Pergantian tema dan kebijakan

`MainWindow.xaml.cs` tidak lagi menetapkan `LockScreenModePill.BorderBrush` langsung dari `FindResource`. Brush lama dapat tertinggal setelah tema berubah karena penugasan tersebut menyimpan objek brush tertentu.

Logika baru memilih style berdasarkan status kebijakan:

```csharp
LockScreenModePill.Style = (Style)FindResource(
    safety.ManagedByPolicy ? "WarningStatusCallout" : "StatusCallout");
```

`DynamicResource` di dalam style mengikuti tema aktif. Perubahan ini memperbaiki tampilan border tanpa mengubah keputusan safety, consent, atau recovery.

## Pengujian

### FormTypographySmoke

`FormTypographySmoke` memeriksa visual tree WPF sebenarnya pada seluruh delapan tema:

1. `ReminderPreviewCallout` dan `LockScreenHistoryCallout` memakai latar callout, border netral, dan `BorderThickness` 1 px.
2. `LockScreenModePill`, `LockScreenStatusCallout`, `LockScreenRepairCallout`, dan mode pill jendela perbaikan memakai latar callout dan `BorderThickness` 3,0,0,0.
3. Mode pill yang dikelola kebijakan memakai warning brush.
4. Pemulihan kondisi normal mengembalikan brush aksen.
5. Mengganti tema saat warning aktif atau normal tidak menyisakan brush dari tema sebelumnya.
6. Kontras teks utama dan muted terhadap latar callout tetap memenuhi batas yang disepakati.

Pemeriksaan XAML sebagai string boleh tetap dipakai sebagai penjaga wiring. Bukti visual utama harus berasal dari elemen WPF yang sudah dirender.

### Perilaku smoke yang tetap berlaku

- `WidgetLayoutSmoke` tetap memeriksa posisi, kepemilikan, isi, dan pemotongan callout pengingat.
- `AdditionalReminderSmoke` tetap memeriksa bahwa pratinjau tidak menyimpan pengaturan atau mengubah jadwal.
- `LockScreenRestorePolicySmoke` tetap memeriksa wiring dan batas recovery.
- `SingleInstanceSmoke` tidak dibangun atau dijalankan.

## Dokumentasi

Setelah implementasi dan bukti tersedia, dokumen berikut disinkronkan:

- `docs/CHANGELOG.md`;
- `docs/release-notes/2.9.8.md`;
- `docs/UI_ACCEPTANCE_ID.md`;
- `docs/VERIFICATION_ID.md` setelah bukti runtime benar-benar ada.

Dokumen verifikasi tidak boleh menyatakan bahwa test Windows lulus jika test hanya dikompilasi di Android atau Debian proot.

## Kriteria penerimaan

Perubahan dianggap memenuhi kriteria bila:

1. Semua callout informasi memakai latar callout dan border netral 1 px.
2. Semua callout status/tindakan memakai latar callout dan aksen kiri 3 px.
3. Mode Windows di Pengaturan dan jendela perbaikan memiliki visual yang sama.
4. Pergantian tema langsung memperbarui warna border mode pill.
5. Kondisi yang dikelola kebijakan memakai warning brush dan kembali ke brush aksen setelah kondisi normal.
6. Tidak ada teks, tombol, atau callout yang terpotong pada Windows 10 build 19041 atau Windows 11, x64 maupun x86.
7. Tema terang dan gelap tetap terbaca pada DPI 100%, 125%, dan 150% serta monitor dengan DPI berbeda.
8. Perilaku pengingat, lockscreen safety, recovery, installer, dan updater tidak berubah.

## Batas release

Perubahan ini adalah bagian Fix8 untuk versi 2.9.8. Versi produk tetap `2.9.8`.

Setelah perubahan disetujui:

1. Source boundary 2.9.8 berakhir pada commit Fix8 baru setelah `c3e1f96`.
2. Branch `release/2.9.8` dikirim melalui PR, lalu di-merge ke `master`.
3. Tag `v2.9.8` dan GitHub Release dibuat dari merge commit 2.9.8.
4. Branch `fix/settings-taskbar-298` diperbarui berdasarkan commit `master` yang sudah berisi Fix8 final.
5. Empat commit Fix9 tetap berada di atas baseline Fix8 tanpa cherry-pick manual.
6. Fix9 melakukan bump versi terpisah ke 2.9.9 dan memiliki PR, tag, serta release sendiri.

Tidak ada push, tag, release, atau PR sebelum pengguna meminta penerbitan secara eksplisit dan audit publikasi selesai.
