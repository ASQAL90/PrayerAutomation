# Diagnostik fix35e: bandingkan inventaris semantik taskbar StartAllBack pada tiga kondisi:
# A) taskbar belum penuh, B) taskbar penuh sampai widget kita hilang,
# C) widget muncul kembali dan menutupi tombol aplikasi.
# Tidak memerlukan build baru.
param(
    [int]$SamplesPerPhase = 2,
    [int]$IntervalMs = 700
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName System.Windows.Forms
try { Add-Type -AssemblyName UIAutomationClient } catch { }
try { Add-Type -AssemblyName UIAutomationTypes } catch { }
try { Add-Type -AssemblyName Accessibility } catch { }
Add-Type @"
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
public static class DiagProbe {
    public delegate bool EnumProc(IntPtr hWnd, IntPtr lParam);
    public delegate bool EnumPropProc(IntPtr hWnd, IntPtr lpszString, IntPtr hData, IntPtr lParam);
    [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumProc cb, IntPtr l);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] public static extern IntPtr GetParent(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder sb, int n);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr GetPropW(IntPtr h, string name);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int EnumPropsExW(IntPtr h, EnumPropProc cb, IntPtr l);
    [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attribute, out int value, int size);
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
    [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint dwId,
        ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object ppvObject);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    private static string Clean(string s) {
        if (string.IsNullOrEmpty(s)) return "";
        return s.Replace('|', '/').Replace('\r', ' ').Replace('\n', ' ');
    }
    public static string ClassOf(IntPtr h) {
        if (h == IntPtr.Zero) return "";
        var c = new StringBuilder(256); GetClassName(h, c, 256); return Clean(c.ToString());
    }
    public static string TitleOf(IntPtr h) {
        if (h == IntPtr.Zero) return "";
        var t = new StringBuilder(256); GetWindowText(h, t, 256); return Clean(t.ToString());
    }
    private static int CloakedOf(IntPtr h) {
        try { int value; if (DwmGetWindowAttribute(h, 14, out value, 4) == 0) return value; } catch { }
        return 0;
    }
    private static int DepthOf(IntPtr h, IntPtr host) {
        int depth = 0;
        IntPtr p = h;
        while (p != IntPtr.Zero && p != host && depth < 32) {
            p = GetParent(p);
            depth++;
        }
        return depth;
    }
    public static IntPtr[] TaskbarHosts() {
        var list = new List<IntPtr>();
        EnumWindows((h, l) => {
            string cls = ClassOf(h);
            if (cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") list.Add(h);
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
    public static string[] PropLines(IntPtr h) {
        var lines = new List<string>();
        string cls = ClassOf(h);
        uint pid; GetWindowThreadProcessId(h, out pid);
        RECT r; GetWindowRect(h, out r);
        lines.Add(string.Format("WINDOW {0} class={1} pid={2} rect={3},{4},{5},{6} visible={7}", h.ToInt64(),
            cls, pid, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top, IsWindowVisible(h) ? 1 : 0));
        foreach (string name in new[] { "TaskListRect", "CenterShift" }) {
            IntPtr v = GetPropW(h, name);
            if (v != IntPtr.Zero)
                lines.Add(string.Format("  PROP {0}=0x{1:X16}", name, v.ToInt64()));
        }
        try {
            EnumPropsExW(h, (hw, namePtr, data, lp) => {
                try {
                    string name = namePtr == IntPtr.Zero ? "" : Marshal.PtrToStringUni(namePtr) ?? "";
                    lines.Add(string.Format("  ALLPROP {0}=0x{1:X16}", Clean(name), data.ToInt64()));
                } catch { }
                return true;
            }, IntPtr.Zero);
        } catch { }
        return lines.ToArray();
    }
    public static string[] Inventory(IntPtr host) {
        var rows = new List<string>();
        RECT hr; GetWindowRect(host, out hr);
        uint hpid; GetWindowThreadProcessId(host, out hpid);
        rows.Add(string.Format("HOST {0} class={1} pid={2} rect={3},{4},{5},{6} visible={7}",
            host.ToInt64(), ClassOf(host), hpid, hr.Left, hr.Top, hr.Right - hr.Left, hr.Bottom - hr.Top,
            IsWindowVisible(host) ? 1 : 0));
        EnumChildWindows(host, (ch, l) => {
            RECT cr; GetWindowRect(ch, out cr);
            uint cp; GetWindowThreadProcessId(ch, out cp);
            rows.Add(string.Format("CHILD depth={0} hwnd={1} parent={2} class={3} pid={4} rect={5},{6},{7},{8} visible={9} cloaked={10} title={11}",
                DepthOf(ch, host), ch.ToInt64(), GetParent(ch).ToInt64(), ClassOf(ch), cp,
                cr.Left, cr.Top, cr.Right - cr.Left, cr.Bottom - cr.Top,
                IsWindowVisible(ch) ? 1 : 0, CloakedOf(ch), TitleOf(ch)));
            return true;
        }, IntPtr.Zero);
        return rows.ToArray();
    }
    private static bool ContainsAny(string value, string[] needles) {
        foreach (string n in needles)
            if (value.IndexOf(n, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }
    public static IntPtr[] PropCandidateChildren(IntPtr host) {
        var list = new List<IntPtr>();
        string[] needles = { "TaskList", "TaskSw", "ReBar", "Tray", "Start", "SIB", "Xaml", "Composition" };
        EnumChildWindows(host, (ch, l) => {
            if (ContainsAny(ClassOf(ch), needles)) list.Add(ch);
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
    public static IntPtr[] MsaaCandidateChildren(IntPtr host) {
        var list = new List<IntPtr>();
        string[] needles = { "TaskList", "TaskSw", "ReBar", "Restore", "Start", "SIB" };
        list.Add(host);
        EnumChildWindows(host, (ch, l) => {
            if (ContainsAny(ClassOf(ch), needles)) list.Add(ch);
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
    public static string[] MsaaRows(IntPtr hwnd) {
        var rows = new List<string>();
        string cls = ClassOf(hwnd);
        try {
            Guid iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
            object acc = null;
            int hr = AccessibleObjectFromWindow(hwnd, 0xFFFFFFFC, ref iid, out acc);
            if (hr != 0 || acc == null) {
                rows.Add(string.Format("{0}|{1}|ERROR|hr=0x{2:X8}", hwnd.ToInt64(), cls, hr));
                return rows.ToArray();
            }
            Type t = acc.GetType();
            object countObj = t.InvokeMember("accChildCount", System.Reflection.BindingFlags.GetProperty, null, acc, null);
            int count = Convert.ToInt32(countObj);
            rows.Add(string.Format("{0}|{1}|count={2}", hwnd.ToInt64(), cls, count));
            int limit = Math.Min(count, 300);
            for (int i = 1; i <= limit; i++) {
                string role = "", state = "", loc = "", name = "", action = "";
                try { object r = t.InvokeMember("accRole", System.Reflection.BindingFlags.GetProperty, null, acc, new object[] { i }); role = Convert.ToString(r); } catch (Exception e) { role = "ERR:" + e.GetType().Name; }
                try { object st = t.InvokeMember("accState", System.Reflection.BindingFlags.GetProperty, null, acc, new object[] { i }); state = Convert.ToString(st); } catch (Exception e) { state = "ERR:" + e.GetType().Name; }
                try { object[] a = new object[] { 0, 0, 0, 0, i }; t.InvokeMember("accLocation", System.Reflection.BindingFlags.InvokeMethod, null, acc, a); loc = string.Format("{0},{1},{2},{3}", a[0], a[1], a[2], a[3]); } catch (Exception e) { loc = "ERR:" + e.GetType().Name; }
                try { object n = t.InvokeMember("accName", System.Reflection.BindingFlags.GetProperty, null, acc, new object[] { i }); if (n != null) { name = Clean(n.ToString()); if (name.Length > 60) name = name.Substring(0, 60); } } catch { }
                try { object d = t.InvokeMember("accDefaultAction", System.Reflection.BindingFlags.GetProperty, null, acc, new object[] { i }); if (d != null) action = Clean(d.ToString()); } catch { }
                rows.Add(string.Format("{0}|{1}|i={2}|role={3}|state={4}|rect={5}|name={6}|action={7}", hwnd.ToInt64(), cls, i, role, state, loc, name, action));
            }
        } catch (Exception ex) { rows.Add(string.Format("{0}|{1}|EXCEPTION|{2}", hwnd.ToInt64(), cls, Clean(ex.Message))); }
        return rows.ToArray();
    }
    public static string[] MsaaRowsSta(IntPtr hwnd) {
        string[] result = null;
        Exception error = null;
        var thread = new System.Threading.Thread(() => {
            try { result = MsaaRows(hwnd); }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (result != null) return result;
        return new[] { string.Format("{0}|{1}|STA-ERROR|{2}", hwnd.ToInt64(), ClassOf(hwnd),
            Clean(error == null ? "" : error.Message)) };
    }
    public static string[] PanelRows() {
        var rows = new List<string>();
        var pids = new HashSet<uint>();
        try {
            foreach (var proc in System.Diagnostics.Process.GetProcessesByName("AyoJamaah"))
                pids.Add((uint)proc.Id);
        } catch { }
        if (pids.Count == 0) return rows.ToArray();
        Action<IntPtr, bool> add = (h, child) => {
            RECT r; GetWindowRect(h, out r);
            int w = r.Right - r.Left, ht = r.Bottom - r.Top;
            if (w <= 0 || ht <= 0) return;
            uint p; GetWindowThreadProcessId(h, out p);
            rows.Add(string.Format("{0}|{1}|{2}|{3},{4},{5},{6}|visible={7}|parent={8}",
                child ? "CHILD" : "TOP", h.ToInt64(), ClassOf(h), r.Left, r.Top, w, ht,
                IsWindowVisible(h) ? 1 : 0, GetParent(h).ToInt64()));
        };
        EnumWindows((h, l) => {
            uint p; GetWindowThreadProcessId(h, out p);
            if (pids.Contains(p)) add(h, false);
            string cls = ClassOf(h);
            if (cls == "Shell_TrayWnd" || cls == "Shell_SecondaryTrayWnd") {
                EnumChildWindows(h, (ch, l2) => {
                    uint cp; GetWindowThreadProcessId(ch, out cp);
                    if (pids.Contains(cp)) add(ch, true);
                    return true;
                }, IntPtr.Zero);
            }
            return true;
        }, IntPtr.Zero);
        return rows.ToArray();
    }
}
"@

# Tangkapan layar dan rect harus memakai piksel fisik pada skala tampilan >100%.
try { [void][DiagProbe]::SetProcessDPIAware() } catch { }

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

function ConvertTo-CsvField([string]$value) {
    if ($null -eq $value) { return '""' }
    if ($value -match '[,"\r\n]') { return '"' + ($value -replace '"', '""') + '"' }
    return $value
}

$scriptDir = Get-ScriptDirectory
$stamp = Get-Date -Format "yyyyMMdd-HHmmss"
$reportRoot = [Environment]::GetFolderPath("Desktop")
if ([string]::IsNullOrWhiteSpace($reportRoot)) { $reportRoot = $scriptDir }
$reportDir = Join-Path $reportRoot "Laporan-Diag35e-$stamp"
try {
    New-Item -ItemType Directory -Path $reportDir -Force | Out-Null
} catch {
    $reportDir = Join-Path $scriptDir "Laporan-Diag35e-$stamp"
    New-Item -ItemType Directory -Path $reportDir -Force | Out-Null
}
$inventoryPath = Join-Path $reportDir "inventaris.txt"
$propsPath = Join-Path $reportDir "props.txt"
$uiaPath = Join-Path $reportDir "uia.csv"
$msaaTextPath = Join-Path $reportDir "msaa.txt"
$panelPath = Join-Path $reportDir "panel.csv"
$settingsPath = Join-Path $reportDir "setelan.txt"
$summaryPath = Join-Path $reportDir "ringkasan.txt"

Set-Content -Path $inventoryPath -Encoding UTF8 -Value "Diagnostik fix35e - inventaris jendela taskbar"
Set-Content -Path $propsPath -Encoding UTF8 -Value "Diagnostik fix35e - properti jendela"
Set-Content -Path $uiaPath -Encoding UTF8 -Value "fase,sampel,procId,controlType,className,automationId,nameLength,offscreen,left,top,width,height,inBand"
Set-Content -Path $msaaTextPath -Encoding UTF8 -Value "Diagnostik fix35e - anak MSAA"
Set-Content -Path $panelPath -Encoding UTF8 -Value "fase,sampel,row"

$summary = New-Object System.Collections.Generic.List[string]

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

function Write-Settings {
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add("Waktu: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
    try {
        $al = Get-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced" -ErrorAction SilentlyContinue
        if ($al) { $lines.Add("TaskbarAl=$($al.TaskbarAl)") }
    } catch { }
    foreach ($key in @("HKCU:\Software\StartIsBack", "HKCU:\Software\StartAllBack")) {
        try {
            if (Test-Path $key) {
                $lines.Add("")
                $lines.Add("== $key ==")
                $item = Get-ItemProperty -Path $key -ErrorAction Stop
                foreach ($p in $item.PSObject.Properties) {
                    if ($p.Name -like "PS*") { continue }
                    $lines.Add("$($p.Name)=$($p.Value)")
                }
            }
        } catch { }
    }
    Set-Content -Path $settingsPath -Encoding UTF8 -Value $lines
}

function Write-Uia([string]$phase, [int]$sampleIndex, [IntPtr]$hostHandle) {
    try {
        $root = [System.Windows.Automation.AutomationElement]::FromHandle($hostHandle)
        if (-not $root) { return }
        $all = $root.FindAll([System.Windows.Automation.TreeScope]::Subtree,
            [System.Windows.Automation.Condition]::TrueCondition)
        $count = 0
        foreach ($el in $all) {
            if ($count -ge 600) { break }
            try {
                $c = $el.Current
                $r = $c.BoundingRectangle
                if ($r.IsEmpty) { $left = 0; $top = 0; $w = 0; $ht = 0; $inBand = 0 }
                else {
                    $left = [int]$r.Left; $top = [int]$r.Top
                    $w = [int]$r.Width; $ht = [int]$r.Height
                    $inBand = if ($top -lt 120 -and ($top + $ht) -gt 0) { 1 } else { 0 }
                }
                $name = if ([string]::IsNullOrEmpty($c.Name)) { 0 } else { $c.Name.Length }
                $ct = if ($c.ControlType) { $c.ControlType.ProgrammaticName } else { "" }
                $clsName = if ($null -eq $c.ClassName) { "" } else { [string]$c.ClassName }
                $autoId = if ($null -eq $c.AutomationId) { "" } else { [string]$c.AutomationId }
                $line = "{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11},{12}" -f `
                    $phase, $sampleIndex, $c.ProcessId, (ConvertTo-CsvField $ct),
                    (ConvertTo-CsvField $clsName), (ConvertTo-CsvField $autoId),
                    $name, [int]$c.IsOffscreen, $left, $top, $w, $ht, $inBand
                Add-Content -Path $uiaPath -Encoding UTF8 -Value $line
                $count++
            } catch { continue }
        }
    } catch {
        Add-Content -Path $uiaPath -Encoding UTF8 -Value ("{0},{1},0,ERROR,{2},,0,0,0,0,0,0,0" -f `
            $phase, $sampleIndex, (ConvertTo-CsvField $_.Exception.Message))
    }
}

function Write-MsaaText([string]$phase, [int]$sampleIndex, [IntPtr[]]$taskbarHosts) {
    Add-Content -Path $msaaTextPath -Encoding UTF8 -Value ""
    Add-Content -Path $msaaTextPath -Encoding UTF8 -Value "== FASE $phase SAMPEL $sampleIndex =="
    foreach ($taskbarHost in $taskbarHosts) {
        foreach ($hwnd in [DiagProbe]::MsaaCandidateChildren($taskbarHost)) {
            foreach ($line in [DiagProbe]::MsaaRowsSta($hwnd)) {
                Add-Content -Path $msaaTextPath -Encoding UTF8 -Value $line
            }
        }
    }
}

function Take-Sample([string]$phase, [int]$sampleIndex) {
    $taskbarHosts = [DiagProbe]::TaskbarHosts()
    Add-Content -Path $inventoryPath -Encoding UTF8 -Value ""
    Add-Content -Path $inventoryPath -Encoding UTF8 -Value "== FASE $phase SAMPEL $sampleIndex =="
    Add-Content -Path $propsPath -Encoding UTF8 -Value ""
    Add-Content -Path $propsPath -Encoding UTF8 -Value "== FASE $phase SAMPEL $sampleIndex =="
    foreach ($taskbarHost in $taskbarHosts) {
        foreach ($line in [DiagProbe]::Inventory($taskbarHost)) {
            Add-Content -Path $inventoryPath -Encoding UTF8 -Value $line
        }
        foreach ($line in [DiagProbe]::PropLines($taskbarHost)) {
            Add-Content -Path $propsPath -Encoding UTF8 -Value $line
        }
        $childHandles = [DiagProbe]::PropCandidateChildren($taskbarHost)
        foreach ($ch in $childHandles) {
            foreach ($line in [DiagProbe]::PropLines($ch)) {
                Add-Content -Path $propsPath -Encoding UTF8 -Value $line
            }
        }
        Write-Uia $phase $sampleIndex $taskbarHost
    }
    Write-MsaaText $phase $sampleIndex $taskbarHosts
    $panelRows = @([DiagProbe]::PanelRows())
    foreach ($row in $panelRows) {
        Add-Content -Path $panelPath -Encoding UTF8 -Value ("{0},{1},{2}" -f $phase, $sampleIndex, (ConvertTo-CsvField $row))
    }
    return $panelRows
}

function Record-Phase([string]$phase, [string]$label, [string]$screenshotName) {
    $visibleCount = 0
    $rects = New-Object System.Collections.Generic.List[string]
    for ($sampleIndex = 1; $sampleIndex -le $SamplesPerPhase; $sampleIndex++) {
        $rows = @(Take-Sample $phase $sampleIndex)
        foreach ($row in $rows) {
            if ($row -notmatch '^CHILD\|') { continue }
            if ($row -notmatch '\|visible=1\|') { continue }
            if ($row -notmatch 'AyoJamaah|PrayerAutomation') { continue }
            $visibleCount++
            if ($row -match '\|(\d+,\d+,\d+,\d+)\|') {
                $rects.Add($Matches[1])
            } else {
                $rects.Add("?")
            }
        }
        Start-Sleep -Milliseconds $IntervalMs
    }
    Save-Screenshot $screenshotName
    $uniqueRects = ($rects | Select-Object -Unique) -join ";"
    $summary.Add("$label : panel taskbar terlihat di $visibleCount dari $SamplesPerPhase sampel; rect=$uniqueRects")
}

try {
    $hosts = [DiagProbe]::TaskbarHosts()
    $summary.Add("Waktu: $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
    $summary.Add("Host taskbar ditemukan: $($hosts.Count)")
    if ($hosts.Count -eq 0) { throw "Shell_TrayWnd tidak ditemukan." }
    $summary.Add("Setiap fase direkam $SamplesPerPhase sampel setiap $IntervalMs ms.")
    Write-Settings

    Write-Host ""
    Write-Host "Diagnostik tiga kondisi taskbar StartAllBack." -ForegroundColor Cyan
    Write-Host "Jangan tutup atau ubah jendela selama tiap fase direkam (sekitar 2 detik)." -ForegroundColor Cyan
    Write-Host "Ayo Jama'ah harus tetap berjalan selama seluruh proses." -ForegroundColor Cyan

    Write-Host ""
    Write-Host "KONDISI A - taskbar BELUM penuh." -ForegroundColor Yellow
    Write-Host "Pastikan widget Ayo Jama'ah terlihat di celah kosong dan belum menutupi tombol." -ForegroundColor Yellow
    [void](Read-Host "Tekan Enter untuk merekam Kondisi A")
    Start-Sleep -Milliseconds 300
    Record-Phase "A-belum-penuh" "Kondisi A belum penuh" "1-belum-penuh.png"

    Write-Host ""
    Write-Host "KONDISI B - taskbar PENUH sampai widget kita HILANG." -ForegroundColor Yellow
    Write-Host "Buka jendela/aplikasi satu per satu sampai taskbar penuh dan widget Ayo Jama'ah hilang." -ForegroundColor Yellow
    [void](Read-Host "Tekan Enter untuk merekam Kondisi B")
    Start-Sleep -Milliseconds 300
    Record-Phase "B-penuh-widget-hilang" "Kondisi B penuh widget hilang" "2-penuh-widget-hilang.png"

    Write-Host ""
    Write-Host "KONDISI C - widget MUNCUL KEMBALI dan menutupi tombol StartAllBack." -ForegroundColor Yellow
    Write-Host "Buka 1-2 jendela lagi sampai widget Ayo Jama'ah muncul kembali di atas tombol aplikasi." -ForegroundColor Yellow
    Write-Host "Bila kondisi ini tidak bisa direproduksi, tekan Enter saja; hasilnya akan dicatat." -ForegroundColor Yellow
    [void](Read-Host "Tekan Enter untuk merekam Kondisi C")
    Start-Sleep -Milliseconds 300
    Record-Phase "C-muncul-menutupi" "Kondisi C muncul menutupi" "3-muncul-menutupi.png"

    $summary.Add("Selesai. Berkas: inventaris.txt, props.txt, uia.csv, msaa.txt, panel.csv, setelan.txt, 1-belum-penuh.png, 2-penuh-widget-hilang.png, 3-muncul-menutupi.png")
    $logSource = Join-Path $env:LOCALAPPDATA "PrayerAutomation\prayer_automation.log"
    if (Test-Path $logSource) {
        try {
            $logLines = Get-Content -Path $logSource -Tail 2500 -ErrorAction Stop
            Set-Content -Path (Join-Path $reportDir "prayer_automation.log") -Encoding UTF8 -Value $logLines
            $summary.Add("Log aplikasi disalin (2500 baris terakhir).")
        } catch {
            $summary.Add("Catatan: log aplikasi gagal disalin: $($_.Exception.Message)")
        }
    } else {
        $summary.Add("Catatan: log aplikasi tidak ditemukan di $logSource")
    }
} catch {
    $summary.Add("GAGAL: $($_.Exception.Message)")
    Write-Host $_.Exception.Message -ForegroundColor Red
} finally {
    Set-Content -Path $summaryPath -Encoding UTF8 -Value $summary
    try {
        $zipPath = Join-Path $reportRoot "Laporan-Diag35e-$stamp.zip"
        if (Test-Path $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
        Compress-Archive -Path (Join-Path $reportDir "*") -DestinationPath $zipPath -Force
        Write-Host ""
        Write-Host "Laporan tersimpan: $zipPath" -ForegroundColor Green
        Write-Host "Kirim berkas ZIP tersebut." -ForegroundColor Green
    } catch {
        Write-Host "Laporan tersimpan di folder: $reportDir" -ForegroundColor Green
        Write-Host "Zip otomatis gagal: $($_.Exception.Message)" -ForegroundColor Yellow
    }
}
