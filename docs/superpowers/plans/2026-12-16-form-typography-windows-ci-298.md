# FormTypographySmoke deterministik dan CI Windows Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Membuat `FormTypographySmoke` deterministik, menjalankan seluruh suite di GitHub Actions Windows, dan memperoleh RED yang hanya berisi 31 kegagalan kontrak callout sebelum source produksi diubah.

**Architecture:** Smoke memakai `MainWindow` dengan constructor berdependensi yang diinjeksi dan fixture `LockScreenSafetyInfo` sintetis. Assertion legacy diselaraskan dengan perilaku produksi 2.9.8 tanpa mengurai registry Windows, lalu job Windows CI membangun Rust dan WPF, menjalankan seluruh smoke, serta menyimpan `results.json` dan screenshot sebagai artefak.

**Tech Stack:** C# 14, .NET 10, WPF/XAML, GitHub Actions `windows-latest`, Rust 2024, `x86_64-pc-windows-msvc`

**Spec:** `docs/superpowers/specs/2026-12-16-form-typography-windows-ci-design.md`

## Global Constraints

- Baseline commit adalah `f293298ee9c630d2d95b802ee09f25563d640904`.
- Plan ini hanya mengubah harness, project smoke, dan workflow CI. Source produksi callout tidak boleh berubah sebelum RED CI bersih diterima.
- Seluruh `FormTypographySmoke` harus berjalan. Mode callout-only dan pengabaian assertion legacy tidak diperbolehkan.
- Smoke tidak boleh memanggil `LockScreenSafetyProbe.Inspect`, membaca registry lockscreen, atau menjalankan operasi lockscreen native.
- `tests/SingleInstanceSmoke` tidak dibangun atau dijalankan.
- Asset `sedang_sholat.png` tetap embedded di `AyoJamaah.dll`; output smoke tidak boleh membawa salinan PNG loose.
- Target Rust lokal tetap `x86_64-pc-windows-gnu`; CI memakai `x86_64-pc-windows-msvc`.
- Output build, artifact CI, log, screenshot, dan hasil unduhan berada di luar repository.
- Tidak ada push, branch remote, PR, tag, atau release tanpa audit GitHub dan izin eksplisit pengguna.
- RED yang diterima harus berisi tepat 31 kegagalan callout. 숨unan, filter kategori, dan assertion yang sengaja dilewati tidak diperbolehkan.
- Setelah RED diterima, implementasi produksi dan GREEN mengikuti `docs/superpowers/plans/2026-12-16-callout-visual-system-298.md` mulai Task 2.

## Review Focus

| Prioritas | Kondisi yang harus diuji | Perilaku yang diharapkan | Test pemilik |
| --- | --- | --- | --- |
| 1 | Runner Windows tidak memiliki mode lockscreen, registry, atau jurnal milik pengguna. | Smoke tetap menghasilkan hasil yang sama dan tidak memanggil probe native. | Task 1: `CreateSyntheticWindow` dan fixture safety |
| 2 | Consent dicentang tetapi belum disimpan. | Tombol uji tetap dapat dijelaskan; durasi mengikuti centang; eksekusi uji tetap memerlukan consent tersimpan. | Task 1: `VerifyLockScreenControls` dan `LockScreenSettingsGate.CanRunLiveTest` |
| 3 | Teks status, heading, mode pill, atau label termasuk elemen visual lain. | Pemeriksaan paragraf hanya menyeleksi `TextBlock` ber-style `FormHelpText`. | Task 1: filter `FormHelpText` |
| 4 | Pengatur waktu memakai `TextBlock` berisi `:` di antara dua input. | Separator tidak diperlakukan sebagai label field dan tidak menghasilkan gap negatif. | Task 1: `VerifyFormSpacing` |
| 5 | Smoke gagal pada runner CI. | `results.json` dan screenshot tetap diunggah agar bukti RED tidak hilang. | Task 3: upload artifact `if: always()` |

## Klasifikasi RED yang Diterima

RED CI harus berisi 31 kegagalan dan tidak boleh berisi kategori lain:

| Kategori kegagalan | Jumlah |
| --- | ---: |
| `repair-window mode pill border must match the active theme resource` | 8 |
| `repair-window mode pill border thickness must be 3,0,0,0` | 8 |
| `reminder callout background must match the active theme resource` | 3 |
| `settings mode pill background must match the active theme resource` | 3 |
| `settings mode pill border must match the active theme resource` | 7 |
| `A theme change must update the policy warning border without another safety refresh` | 1 |
| `A theme change must update the normal accent border without another safety refresh` | 1 |
| **Total** | **31** |

Exception, reflection error, setup failure, kegagalan legacy, dan kategori callout lain tidak boleh ada.

## File map

| File | Tanggung jawab |
| --- | --- |
| `tests/FormTypographySmoke/Program.cs` | Fixture safety sintetis, assertion legacy yang selaras dengan produksi, dan laporan kegagalan lengkap |
| `tests/FormTypographySmoke/FormTypographySmoke.csproj` | Target Rust yang dapat diganti, linkage `prayer_core.dll`, dan penghapusan asset PNG loose |
| `.github/workflows/ci.yml` | Job Windows untuk build dan run seluruh `FormTypographySmoke` |
| `docs/superpowers/specs/2026-12-16-form-typography-windows-ci-design.md` | Keputusan desain harness dan CI yang disetujui |
| `docs/superpowers/plans/2026-12-16-form-typography-windows-ci-298.md` | Rencana implementasi dan gerbang RED/GREEN |

---

### Task 1: Jadikan smoke deterministik dan selaraskan assertion legacy

**Files:**
- Modify: `tests/FormTypographySmoke/Program.cs:43-269`
- Modify: `tests/FormTypographySmoke/Program.cs:272-343`
- Modify: `tests/FormTypographySmoke/Program.cs:345-429`
- Modify: `tests/FormTypographySmoke/Program.cs:694-800`

**Interfaces:**
- Consumes: constructor `MainWindow(AppSettings, Action<AppSettings>, Action<bool, bool>, Func<bool>, Func<LockScreenSafetyInfo>?)`.
- Consumes: record internal `LockScreenSafetyInfo` dengan 11 parameter dan enum internal `LockScreenBackgroundMode`.
- Consumes: `LockScreenSettingsGate.CanRunLiveTest(bool savedConsent, bool managedByPolicy, bool canChangeTemporarily, bool inProgress)`.
- Produces: `CreateSyntheticWindow(Type windowType, Type settingsType, object settings, SyntheticSafetyHolder holder)` untuk window utama dan window policy.
- Produces: `CreateSyntheticSafety(Type safetyType, object pictureMode, bool managedByPolicy, bool canChangeTemporarily)` untuk fixture normal, policy, dan fail-closed.
- Extends: `SyntheticSafetyHolder.Current` sebagai sumber safety yang dapat diganti tanpa membuat probe native.

- [x] **Step 1: Gunakan bukti PC sebagai baseline RED legacy**

Gunakan `results.json` Windows yang sudah ada di:

```text
/storage/emulated/0/Download/AyoJamaah-2.9.8-fix8-red-binary-test/evidence/form-typography-fab19f6455c045a2af036fa3f621e587/results.json
```

Pastikan baseline tetap berisi 52 kegagalan: 31 callout dan 21 legacy. Jangan mengubah source produksi pada langkah ini.

- [x] **Step 2: Tambahkan factory window dengan safety sintetis**

Ubah `tests/FormTypographySmoke/Program.cs` agar memakai signature berikut:

```csharp
private static Window CreateSyntheticWindow(Type windowType, Type settingsType, object settings,
    SyntheticSafetyHolder holder)
private static object CreateSyntheticSafety(Type safetyType, object pictureMode,
    bool managedByPolicy, bool canChangeTemporarily)
```

`CreateSyntheticWindow` harus:

1. membuat `Action<AppSettings>` tanpa menulis settings;
2. membuat `Action<bool, bool>` dan `Func<bool>` tanpa mengubah startup Windows;
3. membuat `Func<LockScreenSafetyInfo>` dari `holder.Current` memakai expression tree, karena tipe produknya internal;
4. memilih constructor lima argumen secara eksplisit;
5. mengembalikan `MainWindow` tanpa menampilkan jendela.

Gunakan `CreateSyntheticSafety` dengan nilai berikut:

| Fixture | `ManagedByPolicy` | `CanChangeTemporarily` | `ModeDetail` |
| --- | --- | --- | --- |
| Normal dan didukung | `false` | `true` | `Synthetic detail: no native lock-screen operation was performed.` |
| Normal dan tidak didukung | `false` | `false` | `Synthetic detail: temporary image changes are not allowed.` |
| Dikelola kebijakan | `true` | `false` | `Synthetic detail: policy manages the lock-screen state.` |

`Message` tetap berupa string sintetis yang menyatakan probe native tidak dijalankan. `ModeHeadline` tetap diisi, tetapi assertion UI memakai `ModeDetail` karena produksi menampilkannya di `LockScreenSafetyText`.

- [x] **Step 3: Ganti inspeksi native di window utama**

Di alur `Main`, ganti constructor satu-argumen dan pemanggilan `LockScreenSafetyProbe.Inspect` dengan window sintetis yang didukung.

Setelah `RefreshLockScreenSafety`, assertion wajib:

- `LockScreenSafetyText.Text` sama dengan `ModeDetail` fixture;
- `LockScreenSafetyModeText.Text` sama dengan `Picture (gambar)`;
- status awal tidak mengulang detail fixture;
- `SetLockScreenStatus("Synthetic scheduler status: no native operation performed.")` mengganti status tanpa menghapus detail fixture;
- `managedByPolicy` untuk pemeriksaan theme berasal dari fixture normal, bukan registry PC.

Tambahkan pemeriksaan pelengkap bahwa `tests/FormTypographySmoke/Program.cs` tidak lagi menyebut `LockScreenSafetyProbe`.

- [x] **Step 4: Selaraskan assertion consent dengan produksi saat ini**

Ubah `VerifyLockScreenControls` agar memeriksa keadaan berikut pada fixture yang didukung:

| Keadaan | Consent | Durasi | Tombol uji | Bersihkan riwayat | Kembalikan |
| --- | --- | --- | --- | --- | --- |
| Sebelum consent | tidak dicentang | nonaktif | aktif | aktif | aktif |
| Dicentang, belum disimpan | dicentang | aktif | aktif | aktif | aktif |
| Consent tersimpan | dicentang dan tersimpan | aktif | aktif | aktif | aktif |
| Centang dibersihkan | tidak dicentang | nonaktif | aktif | aktif | aktif |
| Perubahan tidak diizinkan | tidak dicentang | nonaktif | nonaktif | aktif | aktif |

Gunakan `LockScreenSettingsGate.CanRunLiveTest` melalui refleksi untuk membuktikan gate eksekusi:

- consent tersimpan, profil didukung, tanpa policy, dan tidak sedang berjalan menghasilkan `true`;
- consent belum tersimpan menghasilkan `false`;
- kondisi terkelola kebijakan, perubahan tidak diizinkan, atau pekerjaan sedang berjalan menghasilkan `false`.

Assertion ini menjaga perbedaan antara status tombol dan izin menjalankan gambar.

- [x] **Step 5: Cari callout status lewat leluhur Border**

Ganti pemeriksaan parent langsung `LockScreenStatus` dengan pencarian `Ancestors(statusText).OfType<Border>().FirstOrDefault()`. Assertion tetap demanding border status memiliki `BorderThickness.Left > 0`.

- [x] **Step 6: Batasi pemeriksa paragraf pada style `FormHelpText`**

Ganti seleksi `descriptions` agar hanya mengambil `TextBlock` yang:

```csharp
ReferenceEquals(text.Style, window.TryFindResource("FormHelpText"))
```

Pertahankan pemeriksaan tipografi, panjang maksimal 300 karakter, margin, dan containment. Tambahkan margin produksi berikut ke `IsAllowedDescriptionMargin`:

```text
0, 0,0,0,6, 0,0,0,8, 0,0,10,0, 0,2,0,0, 0,3,0,0,
0,4,0,0, 0,4,0,2, 0,4,0,6, 0,5,0,0, 0,6,0,0, 0,8,0,0,
2,4,2,0, 3,0,3,0, 3,0,3,4, 3,4,3,8, 3,8,3,0, 3,10,3,2,
3,12,3,8, 5,0,0,0, 6,4,6,2
```

Ganti marker koreksi dari `Koreksi tiap waktu` menjadi `Atur selisih tiap waktu`, sesuai text produksi saat ini.

- [x] **Step 7: Abaikan separator jam saat menghitung gap**

Di `VerifyFormSpacing`, jangan perlakukan `TextBlock` yang `Text.Trim()` bernilai `:` sebagai label field. Aturan lain tetap berlaku: jarak label ke input minimal 10 DIP, jarak antar-input sekelompok minimal 4 DIP, dan jarak label bertumpuk ke input minimal 8 DIP.

- [x] **Step 8: Perbarui pemeriksaan copy ke text produksi saat ini**

Ganti assertion copy lama sebagai berikut:

1. pratinjau gambar lock screen harus memuat `Pratinjau gambar saat waktu sholat (klik untuk memperbesar)` dan `Gambar 16:9`;
2. auto-lock tetap memuat `Kunci Windows saat lima waktu sholat` dan `tidak mengubah gambar layar kunci`;
3. durasi tetap memuat `1–60 menit`, `nilai awal 15 menit`, `dibatasi oleh waktu sholat berikutnya`, dan `berlaku untuk gambar berikutnya`;
4. fail-closed dijaga melalui fixture yang menyatakan `CanChangeTemporarily=false`, bukan melalui kalimat lama yang sudah tidak ada;
5. tooltip `LockScreenModeRepairButton` tetap memuat `Memeriksa status lebih dulu` dan `tidak mengganti mode diam-diam`.

- [x] **Step 9: Cetak seluruh kegagalan pada laporan konsol**

Ganti `Failures.Distinct().Take(15)` dengan seluruh `Failures.Distinct()`. `results.json` tetap menjadi sumber utama, tetapi log CI harus memperlihatkan seluruh 31 kegagalan RED tanpa membatasinya ke 15 item.

- [x] **Step 10: Kompilasi harness di Debian proot**

Jalankan dari root repository:

```bash
export PATH=/opt/dotnet:/opt/cargo/bin:$PATH
export CARGO_HOME=/opt/cargo
export RUSTUP_HOME=/opt/rustup

cargo build --release --locked --target x86_64-pc-windows-gnu --package prayer-core

dotnet build tests/FormTypographySmoke/FormTypographySmoke.csproj -c Release \
  -p:EnableWindowsTargeting=true -p:SkipRustBuild=true -m:1 -nodeReuse:false \
  -p:UseSharedCompilation=false -p:BuildInParallel=false
```

Hasil yang diharapkan: build berhasil dan `0 Error(s)`. Kompilasi ini tidak membuktikan runtime WPF.

- [x] **Step 11: Commit perubahan harness**

```bash
git add tests/FormTypographySmoke/Program.cs
git diff --staged --check
git commit -m "test(ui): make typography smoke deterministic"
```

---

### Task 2: Bersihkan output smoke dan dukung target Rust Windows

**Files:**
- Modify: `tests/FormTypographySmoke/FormTypographySmoke.csproj:3-15`

**Interfaces:**
- Consumes: properti MSBuild global `RustTarget`.
- Produces: default lokal `RustTarget=x86_64-pc-windows-gnu` dan override CI `RustTarget=x86_64-pc-windows-msvc`.
- Produces: output smoke tanpa `sedang_sholat.png` loose.

- [x] **Step 1: Tambahkan properti target Rust**

Tambahkan ke `PropertyGroup`:

```xml
<RustTarget Condition="'$(RustTarget)' == ''">x86_64-pc-windows-gnu</RustTarget>
```

- [x] **Step 2: Ikuti target Rust pada linkage `prayer_core.dll`**

Ganti include hard-coded menjadi:

```xml
<None Include="../../target/$(RustTarget)/release/prayer_core.dll" Link="prayer_core.dll" CopyToOutputDirectory="PreserveNewest" />
```

- [x] **Step 3: Hapus asset PNG loose**

Hapus baris:

```xml
<None Include="../../sedang_sholat.png" Link="sedang_sholat.png" CopyToOutputDirectory="PreserveNewest" />
```

Jangan mengubah `EmbeddedResource` di `src/PrayerAutomation.UI/PrayerAutomation.UI.csproj`.

- [x] **Step 4: Publikasikan smoke ke folder luar repository dan periksa hasilnya**

Dari Debian proot:

```bash
SMOKE_OUT=/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-ci/smoke-output
rm -rf "$SMOKE_OUT"
dotnet publish tests/FormTypographySmoke/FormTypographySmoke.csproj -c Release \
  -p:EnableWindowsTargeting=true -p:SkipRustBuild=true -p:RustTarget=x86_64-pc-windows-gnu \
  -o "$SMOKE_OUT"
```

Hasil yang diharapkan:

- publish berhasil;
- `prayer_core.dll` ada di output;
- `find "$SMOKE_OUT" -iname 'sedang_sholat.png'` tidak menghasilkan berkas;
- asset embedded di `AyoJamaah.dll` tidak berubah.

- [x] **Step 5: Commit perubahan project smoke**

```bash
git add tests/FormTypographySmoke/FormTypographySmoke.csproj
git diff --staged --check
git commit -m "test(ui): prepare typography smoke for Windows CI"
```

---

### Task 3: Tambahkan job Windows penuh ke CI

**Files:**
- Modify: `.github/workflows/ci.yml:1-45`

**Interfaces:**
- Consumes: action `actions/checkout` dan `actions/setup-dotnet` yang sudah dipin di workflow.
- Consumes: action `dtolnay/rust-toolchain` dengan target `x86_64-pc-windows-msvc`.
- Consumes: `actions/upload-artifact` versi yang sudah dipin di `.github/workflows/release.yml`.
- Produces: job `form-typography-windows` dan artifact `form-typography-windows`.

- [x] **Step 1: Tambahkan job `form-typography-windows`**

Job baru harus:

1. memakai `runs-on: windows-latest`;
2. memakai checkout dan .NET SDK `10.0.x` yang sudah dipin;
3. memasang Rust stable dengan target `x86_64-pc-windows-msvc`;
4. membangun `prayer_core.dll` dengan Cargo;
5. membangun project smoke dengan target Rust MSVC;
6. menjalankan seluruh `FormTypographySmoke`;
7. mengunggah `results.json` dan screenshot dengan `if: always()`.

Gunakan langkah build berikut:

```powershell
cargo build --release --locked --target x86_64-pc-windows-msvc --package prayer-core
dotnet build tests/FormTypographySmoke/FormTypographySmoke.csproj -c Release `
  -p:RustTarget=x86_64-pc-windows-msvc -p:SkipRustBuild=true
```

- [x] **Step 2: Jalankan seluruh smoke dengan scratch di runner temp**

Gunakan `shell: pwsh`:

```powershell
$env:SMOKE_SCRATCH = Join-Path $env:RUNNER_TEMP "form-typography-smoke"
dotnet run --project tests/FormTypographySmoke/FormTypographySmoke.csproj `
  -c Release --no-build
```

Jangan menambahkan filter callout-only dan jangan memakai `continue-on-error`. Sebelum Task 2, exit `1` adalah RED yang diharapkan. Setelah Task 2, exit `0` adalah GREEN yang diharapkan.

- [x] **Step 3: Unggah bukti meski job gagal**

Tambahkan langkah `actions/upload-artifact` yang dipin ke commit:

```text
cf430e030ddbb5b0abf93d22962f4752f3646cd9
```

Gunakan:

```yaml
if: always()
name: form-typography-windows
path: |
  ${{ runner.temp }}\form-typography-smoke\**\results.json
  ${{ runner.temp }}\form-typography-smoke\**\*.png
if-no-files-found: warn
```

- [x] **Step 4: Validasi sintaks workflow dan diff**

```bash
git diff --check
git diff -- .github/workflows/ci.yml
```

Periksa bahwa action tetap memakai SHA yang dipin, job tidak membangun `SingleInstanceSmoke`, dan tidak ada `continue-on-error` pada langkah smoke.

- [x] **Step 5: Commit workflow CI**

```bash
git add .github/workflows/ci.yml
git diff --staged --check
git commit -m "ci: run full typography smoke on Windows"
```

---

### Task 4: Verifikasi lokal dan siapkan gerbang RED remote

**Files:**
- Modify: none in repository
- Build output outside repository: `/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-ci/`
- CI evidence outside repository: `/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-ci/ci-red/`

**Interfaces:**
- Consumes: tiga commit harness, project smoke, dan CI dari Task 1 sampai Task 3.
- Produces: build yang terkompilasi dan audit publikasi sebelum push.
- Produces: branch remote test-only setelah izin eksplisit pengguna.

- [ ] **Step 1: Periksa status dan diff lokal**

```bash
git status --short --branch
git log -5 --oneline
git diff c3e1f96 -- src/PrayerAutomation.UI
git diff --check
```

Hasil yang diharapkan:

- `git diff c3e1f96 -- src/PrayerAutomation.UI` kosong;
- tidak ada `bin/`, `obj/`, `target/`, screenshot, atau artifact yang staged;
- hanya perubahan test dan CI yang akan dibawa ke branch RED.

- [ ] **Step 2: Kompilasi ulang dengan toolchain yang dipakai CI**

Di Debian proot, build target GNU hanya menjadi bukti kompilasi lokal. Hasil runtime WPF diambil dari runner Windows pada Task 5.

```bash
cargo build --release --locked --target x86_64-pc-windows-gnu --package prayer-core
dotnet build tests/FormTypographySmoke/FormTypographySmoke.csproj -c Release \
  -p:EnableWindowsTargeting=true -p:SkipRustBuild=true -m:1 -nodeReuse:false
```

- [ ] **Step 3: Jalankan audit GitHub**

Jalankan skill `github-publish-audit` untuk branch test-only dan lapsorkan objek, lokasi, status, serta bukti. Status yang tidak dapat diverifikasi harus tetap `not verified`.

Audit tidak melakukan push dan tidak memberi izin otomatis.

- [ ] **Step 4: Minta izin push secara eksplisit**

Tanyakan kepada pengguna apakah branch test-only berikut boleh didorong ke remote:

```text
test/2.9.8-fix8-ci-red
```

Dibandingkan baseline `f293298`, branch hanya berisi perubahan harness, project smoke, workflow, dan dokumen desain/plan. Tidak ada perubahan source callout di produksi, tag, release, atau PR.

Jangan membuat atau mendorong branch remote sebelum pengguna menjawab.

- [ ] **Step 5: Buat dan dorong branch setelah izin**

```bash
git switch -c test/2.9.8-fix8-ci-red
git push -u origin test/2.9.8-fix8-ci-red
```

Workflow `CI` harus mulai secara otomatis dari event push.

---

### Task 5: Terima RED CI yang bersih dan serahkan ke implementasi produksi

**Files:**
- Modify: none in repository
- CI evidence outside repository: `/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-ci/ci-red/`

**Interfaces:**
- Consumes: workflow `CI`, artifact `form-typography-windows`, dan `results.json` dari branch RED.
- Produces: keputusan diterima atau ditolak untuk Task 2 pada plan callout.
- Consumes next: `docs/superpowers/plans/2026-12-16-callout-visual-system-298.md` Task 2.

- [ ] **Step 1: Temukan run CI branch RED**

```bash
gh run list --workflow CI --branch test/2.9.8-fix8-ci-red --limit 5
```

Pilih run dari commit HEAD branch RED. Status job `form-typography-windows` harus gagal karena 31 assertion callout, bukan karena build, setup, atau exception.

- [ ] **Step 2: Unduh artifact ke luar repository**

```bash
CI_RED=/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-ci/ci-red
RUN_ID=123456789
rm -rf "$CI_RED"
mkdir -p "$CI_RED"
gh run download "$RUN_ID" --name form-typography-windows --dir "$CI_RED"
```

Ganti `RUN_ID` dengan angka run CI yang dipilih pada langkah sebelumnya.

- [ ] **Step 3: Validasi `results.json` dan kategori kegagalan**

Jalankan pemeriksaan berikut:

```python
import json
from pathlib import Path

root = Path("/data/data/com.termux/files/home/AyoJamaah-build-2.9.8-fix8-ci/ci-red")
reports = list(root.rglob("results.json"))
assert len(reports) == 1, reports
report = json.loads(reports[0].read_text(encoding="utf-8"))
failures = report["failures"]

expected = {
    "repair-window mode pill border must match the active theme resource": 8,
    "repair-window mode pill border thickness must be 3,0,0,0": 8,
    "reminder callout background must match the active theme resource": 3,
    "settings mode pill background must match the active theme resource": 3,
    "settings mode pill border must match the active theme resource": 7,
    "A theme change must update the policy warning border without another safety refresh": 1,
    "A theme change must update the normal accent border without another safety refresh": 1,
}
actual = {}
for failure in failures:
    matched = [name for name in expected if name in failure]
    assert len(matched) == 1, failure
    actual[matched[0]] = actual.get(matched[0], 0) + 1

assert report["complete"] is False
assert report["isolated_startup"] is True
assert report["main_app_run"] is False
assert len(failures) == 31, len(failures)
assert actual == expected, actual
assert len(list(root.rglob("*.png"))) > 0
print("CLEAN_RED_ACCEPTED failures=31 screenshots=" + str(len(list(root.rglob("*.png")))))
```

- [ ] **Step 4: Tolak RED bila salah satu syarat gagal**

Jika jumlah, kategori, exception, setup, atau screenshot tidak sesuai:

1. jangan ubah source produksi;
2. simpan log run dan artifact di luar repository;
3. perbaiki hanya harness atau workflow;
4. ulang build, commit, audit, izin push, dan validasi RED.

- [ ] **Step 5: Cegah perubahan produksi yang tersembunyi**

Setelah RED diterima, jalankan:

```bash
git diff c3e1f96 -- src/PrayerAutomation.UI
```

Hasil yang diharapkan tetap kosong sebelum Task 2 pada plan callout dimulai.

- [ ] **Step 6: Lanjutkan ke Task 2 pada plan callout**

Implementasikan Task 2 pada `docs/superpowers/plans/2026-12-16-callout-visual-system-298.md`. Setelah source callout berubah, minta izin remote bila commit GREEN belum tercakup izin push sebelumnya, lalu jalankan job `form-typography-windows` yang sama. GREEN diterima hanya bila:

- job exit `0`;
- `results.json` menunjukkan `complete=true`;
- `failures=[]`;
- `isolated_startup=true`;
- `main_app_run=false`;
- screenshot tetap tersedia.

PC pengguna tetap diperlukan untuk acceptance lockscreen, mixed-DPI, File Explorer, serta installer upgrade dan uninstall.

---

## Bukti yang boleh diklaim setelah plan ini selesai

| Bukti | Klaim yang boleh dibuat |
| --- | --- |
| Build Debian proot | Harness dan project smoke berhasil dikompilasi; target Rust dan linkage dapat ditemukan |
| GitHub Actions Windows RED | Seluruh smoke berjalan pada Windows dan menghasilkan tepat 31 kegagalan callout |
| GitHub Actions Windows GREEN | Setelah Task 2 pada plan callout, seluruh smoke exit `0` dengan `failures=[]` |
| Android/Termux tanpa Windows runtime | Tidak ada klaim visual WPF, lockscreen runtime, mixed-DPI, Explorer, atau installer |
