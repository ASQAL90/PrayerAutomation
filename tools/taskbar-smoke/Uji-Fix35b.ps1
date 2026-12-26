# Uji otomatis fix35b: panel taskbar saat menu klik kanan, taskbar penuh StartAllBack, dan keluar aplikasi.
param(
    [string]$AppPath = "",
    [int]$SettleSeconds = 20
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class WinProbe {
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    private static string Describe(IntPtr h, bool child) {
        RECT r; GetWindowRect(h, out r);
        int w = r.Right - r.Left, ht = r.Bottom - r.Top;
        if (w <= 0 || ht <= 0) return "";
        var t = new StringBuilder(256); GetWindowText(h, t, 256);
        var c = new StringBuilder(256); GetClassName(h, c, 256);
        return string.Format("{0}|{1}|{2}|{3},{4},{5},{6}|{7}", h.ToInt64(), t, c, r.Left, r.Top, w, ht, child ? 1 : 0);
    }
    public static string[] Snapshot(uint pid) {
        var rows = new List<string>();
        EnumWindows((h, l) => {
            uint p; GetWindowThreadProcessId(h, out p);
            if (p == pid && IsWindowVisible(h)) {
                string top = Describe(h, false);
                if (top.Length > 0) rows.Add(top);
                EnumChildWindows(h, (ch, l2) => {
                    uint cp; GetWindowThreadProcessId(ch, out cp);
                    if (cp == pid && IsWindowVisible(ch)) {
                        string child = Describe(ch, true);
                        if (child.Length > 0) rows.Add(child);
                    }
                    return true;
                }, IntPtr.Zero);
            }
            return true;
        }, IntPtr.Zero);
        return rows.ToArray();
    }
}
"@

function Find-AppPath {
    if ($AppPath -and (Test-Path $AppPath)) { return (Resolve-Path $AppPath).Path }
    $here = $PSScriptRoot
    $candidates = @(
        (Join-Path $here "AyoJamaah.exe"),
        (Join-Path (Split-Path $here -Parent) "AyoJamaah.exe"),
        (Join-Path (Split-Path (Split-Path $here -Parent) -Parent) "AyoJamaah.exe"),
        (Join-Path (Get-Location) "AyoJamaah.exe")
    )
    foreach ($candidate in $candidates) { if (Test-Path $candidate) { return (Resolve-Path $candidate).Path } }
    return ""
}

$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$reportDir = Join-Path ([Environment]::GetFolderPath("Desktop")) "Laporan-Fix35b-$stamp"
New-Item -ItemType Directory -Path $reportDir | Out-Null
$timelinePath = Join-Path $reportDir "timeline.csv"
$summaryPath = Join-Path $reportDir "ringkasan.txt"
$logSource = Join-Path $env:LOCALAPPDATA "PrayerAutomation\prayer_automation.log"
$summary = New-Object System.Collections.Generic.List[string]
Add-Content -Path $timelinePath -Value "waktu_ms,fase,proses_ada,jumlah_panel,panel_terlihat,judul_panel,rect_panel"

$script:phase = "persiapan"
$script:watch = [System.Diagnostics.Stopwatch]::StartNew()

function Get-PanelRows($pidValue) {
    if (-not $pidValue) { return @() }
    $rows = [WinProbe]::Snapshot([uint32]$pidValue)
    return $rows | Where-Object { $_ -match "PrayerAutomation\.TaskbarCountdown" }
}

function Record-Sample {
    $proc = Get-Process -Name "AyoJamaah" -ErrorAction SilentlyContinue | Select-Object -First 1
    $panelRows = @()
    if ($proc) { $panelRows = @(Get-PanelRows $proc.Id) }
    $visible = $panelRows.Count -gt 0
    $titles = ($panelRows | ForEach-Object { ($_ -split '\|')[1] }) -join ";"
    $rects = ($panelRows | ForEach-Object { ($_ -split '\|')[3] }) -join ";"
    Add-Content -Path $timelinePath -Value ("{0},{1},{2},{3},{4},{5},{6}" -f `
        $script:watch.ElapsedMilliseconds, $script:phase, [bool]$proc, $panelRows.Count, $visible, $titles, $rects)
    return [pscustomobject]@{ Running = [bool]$proc; Visible = $visible; Count = $panelRows.Count; Rects = $rects; Title = $titles }
}

function Watch-Seconds([double]$seconds, [string]$phaseName) {
    $script:phase = $phaseName
    $deadline = $script:watch.Elapsed.TotalSeconds + $seconds
    $samples = New-Object System.Collections.Generic.List[object]
    while ($script:watch.Elapsed.TotalSeconds -lt $deadline) {
        $samples.Add((Record-Sample))
        Start-Sleep -Milliseconds 100
    }
    return $samples
}

function Save-Screenshot([string]$name) {
    try {
        $bounds = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
        $bitmap = New-Object System.Drawing.Bitmap $bounds.Width, $bounds.Height
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        $graphics.CopyFromScreen($bounds.Location, [System.Drawing.Point]::Empty, $bounds.Size)
        $bitmap.Save((Join-Path $reportDir $name), [System.Drawing.Imaging.ImageFormat]::Png)
        $graphics.Dispose(); $bitmap.Dispose()
    } catch {
        $summary.Add("Catatan: tangkapan layar $name gagal dibuat: $($_.Exception.Message)")
    }
}

function Wait-Enter([string]$prompt) {
    Write-Host ""
    Write-Host $prompt -ForegroundColor Cyan
    [void](Read-Host "Tekan Enter setelah selesai")
}

try {
    $proc = Get-Process -Name "AyoJamaah" -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $proc) {
        $exe = Find-AppPath
        if (-not $exe) { throw "AyoJamaah.exe tidak ditemukan di folder ini. Jalankan skrip dari folder yang berisi AyoJamaah.exe atau isi parameter -AppPath." }
        $env:AYOJAMAAH_TRACE = "1"
        Start-Process -FilePath $exe | Out-Null
        $summary.Add("Aplikasi dimulai oleh skrip dengan AYOJAMAAH_TRACE=1: $exe")
    } else {
        $summary.Add("Aplikasi sudah berjalan sebelum skrip dimulai; log trace penuh hanya aktif bila AYOJAMAAH_TRACE=1 diset saat aplikasi dibuka.")
    }

    Write-Host "Pastikan widget Ayo Jama'ah terlihat di taskbar." -ForegroundColor Yellow
    $ready = $false
    $startDeadline = (Get-Date).AddSeconds($SettleSeconds)
    while ((Get-Date) -lt $startDeadline) {
        $sample = Record-Sample
        if ($sample.Visible) { $ready = $true; break }
        Start-Sleep -Milliseconds 200
    }
    $summary.Add("Panel terlihat saat awal: $ready")
    if (-not $ready) {
        throw "Panel taskbar tidak terlihat dalam $SettleSeconds detik. Pastikan widget taskbar aktif, lalu jalankan ulang skrip."
    }

    Wait-Enter "Langkah 1: buka pengaturan StartAllBack dan aktifkan mode taskbar penuh (ikon dan tombol memenuhi taskbar). Biarkan jendela pengaturan tertutup."
    $full = Watch-Seconds 6 "taskbar-penuh"
    Save-Screenshot "1-taskbar-penuh.png"
    $summary.Add("Langkah 1 taskbar penuh: panel terlihat di $((@($full | Where-Object { $_.Visible })).Count) dari $($full.Count) sampel.")
    if (-not ($full | Select-Object -Last 1).Visible) { $summary.Add("Catatan: panel tersembunyi pada akhir langkah taskbar penuh (boleh saja bila taskbar memang tidak muat).") }

    Wait-Enter "Langkah 2: klik kanan area kosong taskbar sehingga menu klik kanan terbuka. Jangan menutup menu dulu."
    $menuOpen = Watch-Seconds 4 "menu-terbuka"
    Save-Screenshot "2-menu-terbuka.png"
    $script:phase = "menu-terbuka"
    $menuLast = $menuOpen | Select-Object -Last 1
    $summary.Add("Langkah 2 menu terbuka: panel terlihat di $((@($menuOpen | Where-Object { $_.Visible })).Count) dari $($menuOpen.Count) sampel; sampel terakhir terlihat=$($menuLast.Visible).")

    Wait-Enter "Sekarang tutup menu klik kanan (klik area kosong atau tekan Esc), lalu tekan Enter di sini."
    $menuClosed = Watch-Seconds 4 "menu-ditutup"
    Save-Screenshot "3-menu-ditutup.png"
    $menuClosedLast = $menuClosed | Select-Object -Last 1
    $summary.Add("Langkah 2 menu ditutup: panel terlihat di $((@($menuClosed | Where-Object { $_.Visible })).Count) dari $($menuClosed.Count) sampel; sampel terakhir terlihat=$($menuClosedLast.Visible).")
    if ($menuLast.Visible -and -not $menuClosedLast.Visible) {
        $summary.Add("CATATAN: panel hilang setelah menu ditutup; lihat timeline dan log.")
    }

    if (Get-Process -Name "AyoJamaah" -ErrorAction SilentlyContinue) {
        Wait-Enter "Langkah 3: tutup Ayo Jama'ah lewat menu tray (Keluar) atau tombol tutup jendela utama. Setelah aplikasi terlihat menutup, tekan Enter; bila masih menggantung, tekan Enter setelah menunggu sekitar 10 detik."
    }
    $exitWatch = [System.Diagnostics.Stopwatch]::StartNew()
    $script:phase = "keluar-aplikasi"
    $gone = $false
    while ($exitWatch.Elapsed.TotalSeconds -lt 12) {
        $sample = Record-Sample
        if (-not $sample.Running) { $gone = $true; break }
        Start-Sleep -Milliseconds 100
    }
    $exitMs = [int]$exitWatch.ElapsedMilliseconds
    $summary.Add("Langkah 3 keluar aplikasi: proses hilang=$gone dalam $exitMs ms (ambang 8000 ms).")
    if (-not $gone) {
        $summary.Add("CATATAN: proses masih ada setelah 12 detik. Periksa Task Manager; skrip tidak mengakhiri paksa.")
    } elseif ($exitMs -gt 8000) {
        $summary.Add("CATATAN: proses hilang tetapi lebih lambat dari 8 detik.")
    }

    Save-Screenshot "4-setelah-keluar.png"
} catch {
    $summary.Add("GAGAL: $($_.Exception.Message)")
    Write-Host $_.Exception.Message -ForegroundColor Red
} finally {
    if (Test-Path $logSource) {
        Copy-Item -Path $logSource -Destination (Join-Path $reportDir "prayer_automation.log") -Force
    } else {
        $summary.Add("Log aplikasi tidak ditemukan di $logSource")
    }
    $summary | Set-Content -Path $summaryPath -Encoding UTF8
    try {
        $zipPath = "$reportDir.zip"
        Compress-Archive -Path (Join-Path $reportDir "*") -DestinationPath $zipPath -Force
        Write-Host ""
        Write-Host "Selesai. Laporan: $zipPath" -ForegroundColor Green
        Write-Host "Folder laporan: $reportDir"
    } catch {
        Write-Host "Selesai. Folder laporan: $reportDir"
    }
    Write-Host "Ringkasan:"
    $summary | ForEach-Object { Write-Host "  $_" }
}
