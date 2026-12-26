# Uji otomatis fix35c: visibilitas panel sebagai anak taskbar, menu klik kanan, taskbar penuh, keluar aplikasi.
param(
    [string]$AppPath = "",
    [int]$SettleSeconds = 90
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
    [DllImport("user32.dll")] public static extern bool IsChild(IntPtr parent, IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(POINT p);
    [DllImport("user32.dll")] public static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] public static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] public static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extraInfo);
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extraInfo);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SHAppBarMessage(uint message, ref APPBARDATA data);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] public struct APPBARDATA {
        public int cbSize; public IntPtr hWnd; public uint uCallbackMessage; public uint uEdge;
        public RECT rc; public IntPtr lParam;
    }
    private static string Clean(string s) {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ');
    }
    private static string ClassOf(IntPtr h) {
        if (h == IntPtr.Zero) return "";
        var c = new StringBuilder(256); GetClassName(h, c, 256); return Clean(c.ToString());
    }
    private static string TitleOf(IntPtr h) {
        if (h == IntPtr.Zero) return "";
        var t = new StringBuilder(256); GetWindowText(h, t, 256); return Clean(t.ToString());
    }
    private static int CloakedOf(IntPtr h) {
        try { int value; if (DwmGetWindowAttribute(h, 14, out value, 4) == 0) return value; } catch { }
        return 0;
    }
    private static string Describe(IntPtr h, bool child, bool inTaskbar, uint targetPid) {
        RECT r; GetWindowRect(h, out r);
        int w = r.Right - r.Left, ht = r.Bottom - r.Top;
        if (w <= 0 || ht <= 0) return "";
        uint pid; GetWindowThreadProcessId(h, out pid);
        IntPtr parent = GetParent(h);
        IntPtr prev = GetWindow(h, 3);
        POINT center = new POINT { X = r.Left + w / 2, Y = r.Top + ht / 2 };
        IntPtr hit = WindowFromPoint(center);
        uint hitPid = 0;
        if (hit != IntPtr.Zero) GetWindowThreadProcessId(hit, out hitPid);
        bool hitSelf = hit == h || IsChild(h, hit);
        return string.Format("{0}|{1}|{2}|{3},{4},{5},{6}|{7}|{8}|{9}|{10}|{11}|{12}|{13}|{14}|{15}|{16}|{17}|{18}",
            h.ToInt64(), TitleOf(h), ClassOf(h), r.Left, r.Top, w, ht,
            IsWindowVisible(h) ? 1 : 0, CloakedOf(h), pid, parent.ToInt64(), ClassOf(parent),
            ClassOf(prev), hit.ToInt64(), ClassOf(hit), hitPid, hitSelf ? 1 : 0,
            child ? 1 : 0, inTaskbar ? 1 : 0);
    }
    private static bool IsMarker(string title, string cls) {
        return title.IndexOf("PrayerAutomation.TaskbarCountdown", StringComparison.OrdinalIgnoreCase) >= 0 ||
            cls.IndexOf("PrayerAutomation.TaskbarCountdown", StringComparison.OrdinalIgnoreCase) >= 0;
    }
    public static string[] Snapshot(uint pid) {
        var rows = new List<string>();
        var seen = new HashSet<long>();
        Action<IntPtr, bool, bool> add = (h, child, inTaskbar) => {
            if (!seen.Add(h.ToInt64())) return;
            string row = Describe(h, child, inTaskbar, pid);
            if (row.Length > 0) rows.Add(row);
        };
        EnumWindows((h, l) => {
            string cls = ClassOf(h);
            uint p; GetWindowThreadProcessId(h, out p);
            bool taskbarHost = cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd";
            if (p == pid) {
                add(h, false, false);
                EnumChildWindows(h, (ch, l2) => {
                    uint cp; GetWindowThreadProcessId(ch, out cp);
                    if (cp == pid) add(ch, true, false);
                    return true;
                }, IntPtr.Zero);
            }
            if (taskbarHost) {
                EnumChildWindows(h, (ch, l2) => {
                    uint cp; GetWindowThreadProcessId(ch, out cp);
                    string title = TitleOf(ch);
                    string ccls = ClassOf(ch);
                    if (cp == pid || IsMarker(title, ccls)) add(ch, true, true);
                    return true;
                }, IntPtr.Zero);
            }
            return true;
        }, IntPtr.Zero);
        return rows.ToArray();
    }
    public static string[] MenuSnapshot() {
        var rows = new List<string>();
        var explorerPids = new HashSet<uint>();
        try {
            foreach (var proc in System.Diagnostics.Process.GetProcessesByName("explorer"))
                explorerPids.Add((uint)proc.Id);
        } catch { }
        int screenW = GetSystemMetrics(0), screenH = GetSystemMetrics(1);
        EnumWindows((h, l) => {
            if (!IsWindowVisible(h)) return true;
            string cls = ClassOf(h);
            bool classicMenu = cls == "#32768";
            bool popupish = cls.IndexOf("Xaml", StringComparison.OrdinalIgnoreCase) >= 0 ||
                cls.IndexOf("Popup", StringComparison.OrdinalIgnoreCase) >= 0 ||
                cls.IndexOf("Menu", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!classicMenu && !popupish) return true;
            RECT r; GetWindowRect(h, out r);
            int w = r.Right - r.Left, ht = r.Bottom - r.Top;
            if (w <= 0 || ht <= 0) return true;
            uint p; GetWindowThreadProcessId(h, out p);
            // Popup menu XAML milik shell (explorer) atau menu klasik; jendela XAML penuh
            // milik proses lain bukan menu taskbar dan tidak dihitung.
            if (!classicMenu && !explorerPids.Contains(p)) return true;
            if (!classicMenu && w >= screenW - 8 && ht >= screenH - 8) return true;
            rows.Add(string.Format("{0}|{1}|{2}|{3},{4},{5},{6}", h.ToInt64(), cls, p, r.Left, r.Top, w, ht));
            return true;
        }, IntPtr.Zero);
        return rows.ToArray();
    }
    public static bool IsTaskbarAutoHide() {
        try {
            var data = new APPBARDATA();
            data.cbSize = Marshal.SizeOf(typeof(APPBARDATA));
            IntPtr result = SHAppBarMessage(0x00000004, ref data);
            return (result.ToInt64() & 0x1) != 0;
        } catch { return false; }
    }
    public static string CursorPosition() {
        POINT p;
        if (!GetCursorPos(out p)) return "none";
        return p.X + "," + p.Y;
    }
    public static string RootClassAtPoint(int x, int y) {
        POINT p = new POINT { X = x, Y = y };
        IntPtr hit = WindowFromPoint(p);
        if (hit == IntPtr.Zero) return "";
        IntPtr root = GetAncestor(hit, 2);
        if (root == IntPtr.Zero) root = hit;
        return ClassOf(root);
    }
    public static void RightClick() {
        mouse_event(0x0008, 0, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
        mouse_event(0x0010, 0, 0, 0, UIntPtr.Zero);
    }
    public static void SendEscape() {
        keybd_event(0x1B, 0, 0, UIntPtr.Zero);
        System.Threading.Thread.Sleep(40);
        keybd_event(0x1B, 0, 2, UIntPtr.Zero);
    }
    public static string[] TaskbarInventory() {
        var rows = new List<string>();
        EnumWindows((h, l) => {
            string cls = ClassOf(h);
            if (cls != "Shell_TrayWnd" && cls != "Shell_SecondaryTrayWnd") return true;
            RECT r; GetWindowRect(h, out r);
            rows.Add(string.Format("HOST|{0}|{1}|{2},{3},{4},{5}|visible={6}", h.ToInt64(), cls, r.Left, r.Top,
                r.Right - r.Left, r.Bottom - r.Top, IsWindowVisible(h) ? 1 : 0));
            EnumChildWindows(h, (ch, l2) => {
                RECT cr; GetWindowRect(ch, out cr);
                uint cp; GetWindowThreadProcessId(ch, out cp);
                rows.Add(string.Format("CHILD|{0}|{1}|{2},{3},{4},{5}|pid={6}|visible={7}|title={8}",
                    ch.ToInt64(), ClassOf(ch), cr.Left, cr.Top, cr.Right - cr.Left, cr.Bottom - cr.Top,
                    cp, IsWindowVisible(ch) ? 1 : 0, TitleOf(ch)));
                return true;
            }, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
        return rows.ToArray();
    }
}
"@

# Tangkapan layar dan Screen.Bounds harus memakai piksel fisik pada skala tampilan >100%.
try { [void][WinProbe]::SetProcessDPIAware() } catch { }

function Get-ScriptDirectory {
    $dir = $PSScriptRoot
    if ([string]::IsNullOrWhiteSpace($dir) -and -not [string]::IsNullOrWhiteSpace($PSCommandPath)) {
        try { $dir = Split-Path -Parent $PSCommandPath } catch { }
    }
    if ([string]::IsNullOrWhiteSpace($dir)) {
        try { $dir = (Get-Location).Path } catch { $dir = "." }
    }
    return $dir
}

$scriptDir = Get-ScriptDirectory

function Test-CandidatePath([string]$path) {
    if ([string]::IsNullOrWhiteSpace($path)) { return $false }
    try { return (Test-Path -LiteralPath $path -ErrorAction SilentlyContinue) } catch { return $false }
}

function Find-AppPath {
    if (Test-CandidatePath $AppPath) {
        return (Resolve-Path -LiteralPath $AppPath).Path
    }
    $here = $scriptDir
    $candidates = New-Object System.Collections.Generic.List[string]
    if (-not [string]::IsNullOrWhiteSpace($here)) {
        $candidates.Add((Join-Path $here "AyoJamaah.exe"))
        $parent = Split-Path $here -Parent
        if (-not [string]::IsNullOrWhiteSpace($parent)) {
            $candidates.Add((Join-Path $parent "AyoJamaah.exe"))
            $grand = Split-Path $parent -Parent
            if (-not [string]::IsNullOrWhiteSpace($grand)) {
                $candidates.Add((Join-Path $grand "AyoJamaah.exe"))
            }
        }
    }
    $cwd = (Get-Location).Path
    if (-not [string]::IsNullOrWhiteSpace($cwd)) { $candidates.Add((Join-Path $cwd "AyoJamaah.exe")) }
    foreach ($candidate in $candidates) {
        if (Test-CandidatePath $candidate) {
            return (Resolve-Path -LiteralPath $candidate).Path
        }
    }
    return ""
}

$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$reportRoot = [Environment]::GetFolderPath("Desktop")
if ([string]::IsNullOrWhiteSpace($reportRoot)) { $reportRoot = $scriptDir }
$reportDir = Join-Path $reportRoot "Laporan-Fix35d-$stamp"
try {
    New-Item -ItemType Directory -Path $reportDir -Force | Out-Null
} catch {
    $reportDir = Join-Path $scriptDir "Laporan-Fix35d-$stamp"
    New-Item -ItemType Directory -Path $reportDir -Force | Out-Null
}
$timelinePath = Join-Path $reportDir "timeline.csv"
$detailPath = Join-Path $reportDir "panel-detail.csv"
$menuDetailPath = Join-Path $reportDir "menu-detail.csv"
$summaryPath = Join-Path $reportDir "ringkasan.txt"
$diagPath = Join-Path $reportDir "diagnostik.txt"
$logSource = Join-Path $env:LOCALAPPDATA "PrayerAutomation\prayer_automation.log"
$summary = New-Object System.Collections.Generic.List[string]
Set-Content -Path $timelinePath -Encoding UTF8 -Value "waktu_ms,fase,proses_ada,jumlah_panel,panel_terlihat,judul_panel,rect_panel,menu_ada,hit_sendiri"
Set-Content -Path $detailPath -Encoding UTF8 -Value "waktu_ms,fase,row"
Set-Content -Path $menuDetailPath -Encoding UTF8 -Value "waktu_ms,fase,rows"
$script:lastMenuSignature = $null

$script:phase = "persiapan"
$script:watch = [System.Diagnostics.Stopwatch]::StartNew()

function ConvertTo-CsvField([string]$value) {
    if ($null -eq $value) { return '""' }
    if ($value -match '[,"\r\n]') {
        return '"' + ($value -replace '"', '""') + '"'
    }
    return $value
}

function Get-RowField([string]$row, [int]$index) {
    if ([string]::IsNullOrEmpty($row)) { return "" }
    $parts = $row -split '\|'
    if ($index -lt $parts.Count) { return $parts[$index] }
    return ""
}

function Get-PanelRows($pidValue) {
    if (-not $pidValue) { return @() }
    $rows = @([WinProbe]::Snapshot([uint32]$pidValue))
    return @($rows | Where-Object {
        # Kolom pipe-delimited dari WinProbe.Describe: 0=hwnd,1=title,2=class,3=rect(l,t,w,h),
        # 4=visible,5=cloaked,6=pid,7=parent,8=parentClass,9=prevClass,10=hit,11=hitClass,
        # 12=hitPid,13=hitSelf,14=child,15=inTaskbar.
        $inTaskbar = Get-RowField $_ 15
        $class = Get-RowField $_ 2
        $title = Get-RowField $_ 1
        ($inTaskbar -eq "1") -or ($class -match "PrayerAutomation\.TaskbarCountdown") -or
            ($title -match "PrayerAutomation\.TaskbarCountdown")
    })
}

function Get-VisiblePanelRows($panelRows) {
    return @($panelRows | Where-Object {
        (Get-RowField $_ 4) -eq "1" -and (Get-RowField $_ 5) -eq "0"
    })
}

function Record-Sample {
    $proc = Get-Process -Name "AyoJamaah" -ErrorAction SilentlyContinue | Select-Object -First 1
    $panelRows = @()
    if ($proc) { $panelRows = @(Get-PanelRows $proc.Id) }
    $visibleRows = @(Get-VisiblePanelRows $panelRows)
    $visible = $visibleRows.Count -gt 0
    $titles = ($visibleRows | ForEach-Object { Get-RowField $_ 1 }) -join ";"
    $rects = ($visibleRows | ForEach-Object { Get-RowField $_ 3 }) -join ";"
    $hitSelf = @($visibleRows | Where-Object { (Get-RowField $_ 13) -eq "1" }).Count -gt 0
    $menus = @([WinProbe]::MenuSnapshot())
    $menuVisible = $menus.Count -gt 0
    $menuSignature = ($menus -join " || ")
    if ($menuSignature -ne $script:lastMenuSignature) {
        $script:lastMenuSignature = $menuSignature
        Add-Content -Path $menuDetailPath -Encoding UTF8 -Value ("{0},{1},{2}" -f `
            $script:watch.ElapsedMilliseconds, $script:phase, (ConvertTo-CsvField $menuSignature))
    }
    $ms = $script:watch.ElapsedMilliseconds
    Add-Content -Path $timelinePath -Encoding UTF8 -Value ("{0},{1},{2},{3},{4},{5},{6},{7},{8}" -f `
        $ms, $script:phase, [bool]$proc, $panelRows.Count, $visible, (ConvertTo-CsvField $titles), (ConvertTo-CsvField $rects), $menuVisible, $hitSelf)
    foreach ($row in $panelRows) {
        Add-Content -Path $detailPath -Encoding UTF8 -Value ("{0},{1},{2}" -f $ms, $script:phase, (ConvertTo-CsvField $row))
    }
    return [pscustomobject]@{ Running = [bool]$proc; Visible = $visible; Count = $panelRows.Count;
        Rects = $rects; Title = $titles; Menu = $menuVisible; HitSelf = $hitSelf;
        Rows = $panelRows; VisibleRows = $visibleRows }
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

function Wait-TaskbarAutoHideOff {
    if (-not [WinProbe]::IsTaskbarAutoHide()) {
        $summary.Add("Auto-hide taskbar: tidak aktif.")
        return
    }
    $summary.Add("Auto-hide taskbar aktif. Skrip menunggu sampai opsi 'Sembunyikan taskbar secara otomatis' dimatikan sementara.")
    Write-Host "Auto-hide taskbar aktif. Matikan sementara opsi 'Sembunyikan taskbar secara otomatis' di Pengaturan Taskbar." -ForegroundColor Yellow
    Write-Host "Skrip menunggu sampai auto-hide mati; jendela PowerShell boleh tetap terbuka." -ForegroundColor Yellow
    $deadline = (Get-Date).AddSeconds(180)
    while ((Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 500
        if (-not [WinProbe]::IsTaskbarAutoHide()) {
            Start-Sleep -Milliseconds 800
            $summary.Add("Auto-hide taskbar dimatikan; pengujian dilanjutkan.")
            return
        }
    }
    $summary.Add("CATATAN: auto-hide taskbar masih aktif setelah 180 detik; langkah taskbar penuh dan menu bisa tidak terbaca.")
}

function Describe-PanelSample($sample, [string]$label) {
    if (-not $sample) { return }
    $visibleCount = @($sample | Where-Object { $_.Visible }).Count
    $hitCount = @($sample | Where-Object { $_.Visible -and $_.HitSelf }).Count
    $menuCount = @($sample | Where-Object { $_.Menu }).Count
    $last = $sample | Select-Object -Last 1
    $summary.Add("$label`: panel terlihat di $visibleCount dari $($sample.Count) sampel; menu terdeteksi di $menuCount sampel; panel kena klik di titik tengah pada $hitCount sampel terlihat.")
    if ($last -and $last.Visible) {
        $summary.Add("  sampel terakhir: rect=$($last.Rects) hitSendiri=$($last.HitSelf) menu=$($last.Menu)")
    } elseif ($last) {
        $lastDetail = ($last.Rows | Select-Object -First 3) -join " || "
        $summary.Add("  sampel terakhir tidak terlihat; detail panel: $lastDetail")
    }
}

try {
    $proc = Get-Process -Name "AyoJamaah" -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $proc) {
        $exe = Find-AppPath
        if ([string]::IsNullOrWhiteSpace($exe)) {
            throw "AyoJamaah.exe tidak ditemukan di folder skrip ($scriptDir), folder induknya, atau folder kerja. Jalankan skrip dari folder yang berisi AyoJamaah.exe atau isi parameter -AppPath."
        }
        $env:AYOJAMAAH_TRACE = "1"
        Start-Process -FilePath $exe -WorkingDirectory (Split-Path -Parent $exe) | Out-Null
        $summary.Add("Aplikasi dimulai oleh skrip dengan AYOJAMAAH_TRACE=1: $exe")
    } else {
        $summary.Add("Aplikasi sudah berjalan sebelum skrip dimulai; log trace penuh hanya aktif bila AYOJAMAAH_TRACE=1 diset saat aplikasi dibuka.")
    }

    Wait-TaskbarAutoHideOff

    Write-Host "Menunggu panel Ayo Jama'ah muncul di taskbar (maksimal $SettleSeconds detik; peluncuran pertama bisa 15-30 detik)..." -ForegroundColor Yellow
    $ready = $false
    $waitWatch = [System.Diagnostics.Stopwatch]::StartNew()
    $startDeadline = (Get-Date).AddSeconds($SettleSeconds)
    $lastNotice = -10
    while ((Get-Date) -lt $startDeadline) {
        $sample = Record-Sample
        if ($sample.Visible) { $ready = $true; break }
        $elapsedSec = [int]$waitWatch.Elapsed.TotalSeconds
        if (($elapsedSec - $lastNotice) -ge 5) {
            $lastNotice = $elapsedSec
            Write-Host "  masih menunggu panel ($elapsedSec detik)..."
        }
        Start-Sleep -Milliseconds 200
    }
    if ($ready) {
        $summary.Add("Panel terlihat saat awal: True (rect=$($sample.Rects) hitSendiri=$($sample.HitSelf))")
    } else {
        $inventory = @([WinProbe]::TaskbarInventory())
        Set-Content -Path $diagPath -Value $inventory -Encoding UTF8
        $summary.Add("Panel terlihat saat awal: False. Daftar anak taskbar disimpan di diagnostik.txt.")
        $summary.Add("Proses AyoJamaah ada: $([bool](Get-Process -Name "AyoJamaah" -ErrorAction SilentlyContinue))")
        throw "Panel taskbar tidak terlihat dalam $SettleSeconds detik. Pastikan widget taskbar aktif, lalu jalankan ulang skrip."
    }

    Wait-Enter "Langkah 1: buka pengaturan StartAllBack (atau atur taskbar) sampai ikon dan tombol memenuhi taskbar. Tutup jendela pengaturan, lalu tekan Enter."
    $full = Watch-Seconds 6 "taskbar-penuh"
    Save-Screenshot "1-taskbar-penuh.png"
    Describe-PanelSample $full "Langkah 1 taskbar penuh"

    $cursorPoint = "none"
    $cursorRoot = ""
    while ($true) {
        Wait-Enter "Langkah 2: arahkan mouse ke area kosong taskbar (jangan klik), lalu tekan Enter di jendela ini. Skrip akan mengklik kanan sendiri di posisi mouse."
        $cursorPoint = [WinProbe]::CursorPosition()
        $cursorParts = $cursorPoint -split ','
        if ($cursorParts.Count -eq 2) {
            $cursorRoot = [WinProbe]::RootClassAtPoint([int]$cursorParts[0], [int]$cursorParts[1])
            if ($cursorRoot -eq "Shell_TrayWnd" -or $cursorRoot -eq "Shell_SecondaryTrayWnd") { break }
            Write-Host "Posisi mouse ada di jendela '$cursorRoot', bukan taskbar. Letakkan mouse di area kosong taskbar lalu ulangi." -ForegroundColor Yellow
        } else {
            Write-Host "Posisi mouse tidak terbaca. Letakkan mouse di area kosong taskbar lalu ulangi." -ForegroundColor Yellow
        }
    }
    Start-Sleep -Milliseconds 250
    [WinProbe]::RightClick()
    $summary.Add("Klik kanan otomatis dikirim di posisi mouse $cursorPoint (root=$cursorRoot).")
    Start-Sleep -Milliseconds 500
    $menuOpen = Watch-Seconds 4 "menu-terbuka"
    Save-Screenshot "2-menu-terbuka.png"
    $menuLast = $menuOpen | Select-Object -Last 1
    Describe-PanelSample $menuOpen "Langkah 2a menu terbuka"
    if (-not ($menuOpen | Where-Object { $_.Menu })) {
        $summary.Add("Catatan: jendela menu #32768/popup tidak terdeteksi otomatis; periksa tangkapan layar 2-menu-terbuka.png.")
    }
    if ($menuLast -and $menuLast.Visible -and -not $menuLast.HitSelf) {
        $summary.Add("CATATAN: panel masih terlihat tetapi tertutup jendela lain di titik tengah (masalah z-order).")
    }

    Start-Sleep -Milliseconds 200
    [WinProbe]::SendEscape()
    $summary.Add("Menu klik kanan ditutup otomatis oleh skrip (Esc) setelah perekaman; tidak perlu menekan Enter saat menu terbuka.")
    Start-Sleep -Milliseconds 400
    $menuClosed = Watch-Seconds 4 "menu-ditutup"
    Save-Screenshot "3-menu-ditutup.png"
    $menuClosedLast = $menuClosed | Select-Object -Last 1
    Describe-PanelSample $menuClosed "Langkah 2b menu ditutup"
    if ($menuLast -and $menuLast.Visible -and -not ($menuClosedLast -and $menuClosedLast.Visible)) {
        $summary.Add("CATATAN: panel hilang setelah menu ditutup; lihat timeline dan log.")
    }
    if ($menuClosedLast -and $menuClosedLast.Visible -and -not $menuClosedLast.HitSelf) {
        $summary.Add("CATATAN: panel terlihat setelah menu ditutup tetapi tertutup jendela lain di titik tengah (masalah z-order).")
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
    try {
        $diagLines = New-Object System.Collections.Generic.List[string]
        $diagLines.Add("AutoHideTaskbar=$([WinProbe]::IsTaskbarAutoHide()) Cursor=$([WinProbe]::CursorPosition())")
        $diagLines.Add("")
        $diagLines.Add("== Anak jendela taskbar ==")
        foreach ($line in [WinProbe]::TaskbarInventory()) { $diagLines.Add($line) }
        $diagLines.Add("")
        $diagLines.Add("== Menu #32768/popup yang terlihat saat akhir ==")
        foreach ($line in [WinProbe]::MenuSnapshot()) { $diagLines.Add($line) }
        $procNow = Get-Process -Name "AyoJamaah" -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($procNow) {
            $diagLines.Add("")
            $diagLines.Add("== Jendela proses AyoJamaah ==")
            foreach ($row in [WinProbe]::Snapshot([uint32]$procNow.Id)) { $diagLines.Add($row) }
        }
        Set-Content -Path $diagPath -Value $diagLines -Encoding UTF8
    } catch {
        $summary.Add("Catatan: diagnostik.txt gagal ditulis: $($_.Exception.Message)")
    }
    try {
        if (Test-Path -LiteralPath $logSource -ErrorAction SilentlyContinue) {
            Copy-Item -LiteralPath $logSource -Destination (Join-Path $reportDir "prayer_automation.log") -Force
        } else {
            $summary.Add("Log aplikasi tidak ditemukan di $logSource")
        }
    } catch {
        $summary.Add("Catatan: gagal menyalin log aplikasi dari $logSource`: $($_.Exception.Message)")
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
