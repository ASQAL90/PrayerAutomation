#Requires -Version 5.1
<#
.SYNOPSIS
    Read-only probe for Windows taskbar auto-hide host and panel window state.

.DESCRIPTION
    Samples Shell_TrayWnd and Shell_SecondaryTrayWnd every 100 ms and records
    visibility, native style, window/client bounds, DPI, monitor intersection,
    DWM cloaking, and any non-Explorer child windows (the Ayo Jama'ah embedded
    panel). It also records top-level windows of the AyoJamaah or
    TaskbarVisualSmoke process so an overlay fallback is visible in the report.
    It reads only three taskbar keys from the user config and appends
    taskbar-only INFO lines from the application log while sampling.
    The probe only reads state. It never moves, resizes, shows, hides, or
    closes any window. It does not change taskbar settings, the registry,
    configuration, or existing files; it only writes its new report file.
#>
[CmdletBinding()]
param(
    [int]$DurationSeconds = 90,
    [int]$IntervalMs = 100,
    [string]$OutputDirectory = $PSScriptRoot
)

$ErrorActionPreference = 'Stop'
$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $OutputDirectory = (Get-Location).Path
}
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$reportPath = Join-Path $OutputDirectory ('hasil-taskbar-autohide-' + $stamp + '.txt')

$nativeSource = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class TaskbarAutoHideProbe
{
    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder text, int capacity);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int capacity);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern IntPtr GetParent(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint command);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out RECT value, int size);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int index);

    [DllImport("user32.dll")]
    private static extern int GetWindowRgn(IntPtr hWnd, IntPtr region);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);

    [DllImport("gdi32.dll")]
    private static extern int GetRgnBox(IntPtr region, out RECT rect);

    private const long WsVisible = 0x10000000L;

    private static long GetWindowLongValue(IntPtr hWnd, int index)
    {
        if (IntPtr.Size == 8)
        {
            return GetWindowLongPtr64(hWnd, index).ToInt64();
        }
        return (long)unchecked((uint)GetWindowLong32(hWnd, index));
    }

    private static string ClassName(IntPtr hWnd)
    {
        StringBuilder text = new StringBuilder(256);
        return GetClassName(hWnd, text, text.Capacity) > 0 ? text.ToString() : "";
    }

    private static string WindowText(IntPtr hWnd)
    {
        StringBuilder text = new StringBuilder(512);
        if (GetWindowText(hWnd, text, text.Capacity) <= 0)
        {
            return "";
        }
        return text.ToString().Replace("\r", " ").Replace("\n", " ");
    }

    private static uint ProcessId(IntPtr hWnd)
    {
        uint processId;
        GetWindowThreadProcessId(hWnd, out processId);
        return processId;
    }

    private static string ProcessName(uint processId, Dictionary<uint, string> cache)
    {
        string name;
        if (cache.TryGetValue(processId, out name))
        {
            return name;
        }
        name = "?";
        try
        {
            name = Process.GetProcessById((int)processId).ProcessName;
        }
        catch
        {
        }
        cache[processId] = name;
        return name;
    }

    private static bool IsWatchedProcess(string processName)
    {
        if (string.IsNullOrEmpty(processName))
        {
            return false;
        }
        string value = processName.ToLowerInvariant();
        return value.Contains("ayojamaah") || value.Contains("taskbarvisualsmoke") ||
            value.Contains("prayerautomation");
    }

    private static string RectText(RECT rect)
    {
        return string.Format("({0},{1})-({2},{3}) {4}x{5}",
            rect.Left, rect.Top, rect.Right, rect.Bottom,
            Math.Max(0, rect.Right - rect.Left), Math.Max(0, rect.Bottom - rect.Top));
    }

    private static string HexHandle(IntPtr handle)
    {
        return "0x" + handle.ToInt64().ToString("X");
    }

    private static string StyleText(IntPtr hWnd)
    {
        long style = GetWindowLongValue(hWnd, -16);
        long extended = GetWindowLongValue(hWnd, -20);
        return string.Format("style=0x{0:X8} exstyle=0x{1:X8}",
            style & 0xFFFFFFFFL, extended & 0xFFFFFFFFL);
    }

    private static string RegionText(IntPtr hWnd)
    {
        IntPtr region = CreateRectRgn(0, 0, 0, 0);
        if (region == IntPtr.Zero)
        {
            return "region=create-failed";
        }
        try
        {
            int type = GetWindowRgn(hWnd, region);
            RECT box;
            int boxType = GetRgnBox(region, out box);
            return string.Format("regionType={0} regionBoxType={1} regionBox={2}",
                type, boxType, boxType == 0 ? "-" : RectText(box));
        }
        finally
        {
            DeleteObject(region);
        }
    }

    private static string CloakedText(IntPtr hWnd)
    {
        int cloaked;
        int result = DwmGetWindowAttribute(hWnd, 14, out cloaked, sizeof(int));
        return result == 0 ? cloaked.ToString() : "err(" + result.ToString() + ")";
    }

    private static string FrameText(IntPtr hWnd)
    {
        RECT frame;
        int result = DwmGetWindowAttribute(hWnd, 9, out frame, Marshal.SizeOf(typeof(RECT)));
        return result == 0 ? RectText(frame) : "err(" + result.ToString() + ")";
    }

    private static void AppendChild(StringBuilder report, IntPtr child, IntPtr host,
        RECT hostRect, Dictionary<uint, string> processes)
    {
        uint processId = ProcessId(child);
        long style = GetWindowLongValue(child, -16);
        long extended = GetWindowLongValue(child, -20);
        RECT rect;
        RECT client;
        bool hasRect = GetWindowRect(child, out rect);
        bool hasClient = GetClientRect(child, out client);
        bool insideHost = false;
        if (hasRect)
        {
            insideHost = rect.Left >= hostRect.Left && rect.Top >= hostRect.Top &&
                rect.Right <= hostRect.Right && rect.Bottom <= hostRect.Bottom;
        }
        uint dpi = 0;
        try
        {
            dpi = GetDpiForWindow(child);
        }
        catch
        {
        }
        report.AppendLine(string.Format(
            "  CHILD hwnd={0} pid={1}({2}) class={3} title={4} isWindow={5} isVisible={6} wsVisible={7} {8} dpi={9} parent={10} parentIsHost={11} rect={12} client={13} insideHost={14} cloaked={15} {16}",
            HexHandle(child), processId, ProcessName(processId, processes), ClassName(child),
            WindowText(child), IsWindow(child) ? 1 : 0, IsWindowVisible(child) ? 1 : 0,
            (style & WsVisible) != 0 ? 1 : 0, StyleText(child), dpi, HexHandle(GetParent(child)),
            GetParent(child) == host ? 1 : 0, hasRect ? RectText(rect) : "err",
            hasClient ? RectText(client) : "err", insideHost ? 1 : 0, CloakedText(child), RegionText(child)));
        GC.KeepAlive(extended);
    }

    private static void AppendHost(StringBuilder report, IntPtr host, Dictionary<uint, string> processes)
    {
        uint processId = ProcessId(host);
        long style = GetWindowLongValue(host, -16);
        long extended = GetWindowLongValue(host, -20);
        RECT rect;
        RECT client;
        bool hasRect = GetWindowRect(host, out rect);
        bool hasClient = GetClientRect(host, out client);
        int width = hasRect ? Math.Max(0, rect.Right - rect.Left) : 0;
        int height = hasRect ? Math.Max(0, rect.Bottom - rect.Top) : 0;
        uint dpi = 0;
        try
        {
            dpi = GetDpiForWindow(host);
        }
        catch
        {
        }

        MONITORINFO monitor = new MONITORINFO();
        monitor.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
        IntPtr monitorHandle = MonitorFromWindow(host, 2);
        bool hasMonitor = monitorHandle != IntPtr.Zero && GetMonitorInfo(monitorHandle, ref monitor);
        int intersectWidth = 0;
        int intersectHeight = 0;
        bool onMonitor = false;
        if (hasMonitor && hasRect)
        {
            intersectWidth = Math.Max(0, Math.Min(rect.Right, monitor.rcMonitor.Right) -
                Math.Max(rect.Left, monitor.rcMonitor.Left));
            intersectHeight = Math.Max(0, Math.Min(rect.Bottom, monitor.rcMonitor.Bottom) -
                Math.Max(rect.Top, monitor.rcMonitor.Top));
            onMonitor = width > 0 && height > 0 && intersectWidth >= width - 1 &&
                intersectHeight >= height - 1;
        }

        report.AppendLine(string.Format(
            "HOST class={0} hwnd={1} pid={2}({3}) isWindow={4} isVisible={5} wsVisible={6} {7} dpi={8} owner={9} rect={10} client={11} dwmFrame={12} cloaked={13} monitor={14} visibleOnMonitor={15}x{16} onMonitor={17}",
            ClassName(host), HexHandle(host), processId, ProcessName(processId, processes),
            IsWindow(host) ? 1 : 0, IsWindowVisible(host) ? 1 : 0,
            (style & WsVisible) != 0 ? 1 : 0, StyleText(host), dpi,
            HexHandle(GetWindow(host, 4)), hasRect ? RectText(rect) : "err",
            hasClient ? RectText(client) : "err", FrameText(host), CloakedText(host),
            hasMonitor ? RectText(monitor.rcMonitor) : "err",
            intersectWidth, intersectHeight, onMonitor ? 1 : 0));
        GC.KeepAlive(extended);

        EnumWindowsProc childCallback = delegate(IntPtr child, IntPtr lParam)
        {
            uint childProcess = ProcessId(child);
            if (childProcess != processId)
            {
                AppendChild(report, child, host, rect, processes);
            }
            return true;
        };
        EnumChildWindows(host, childCallback, IntPtr.Zero);
        GC.KeepAlive(childCallback);
    }

    private static void AppendAppWindow(StringBuilder report, IntPtr window, Dictionary<uint, string> processes)
    {
        uint processId = ProcessId(window);
        long style = GetWindowLongValue(window, -16);
        RECT rect;
        RECT client;
        bool hasRect = GetWindowRect(window, out rect);
        bool hasClient = GetClientRect(window, out client);
        report.AppendLine(string.Format(
            "APPWIN proc={0} pid={1} hwnd={2} class={3} title={4} isVisible={5} wsVisible={6} {7} owner={8} rect={9} client={10} cloaked={11}",
            ProcessName(processId, processes), processId, HexHandle(window), ClassName(window),
            WindowText(window), IsWindowVisible(window) ? 1 : 0,
            (style & WsVisible) != 0 ? 1 : 0, StyleText(window),
            HexHandle(GetWindow(window, 4)), hasRect ? RectText(rect) : "err",
            hasClient ? RectText(client) : "err", CloakedText(window)));
    }

    public static string Snapshot()
    {
        List<IntPtr> hosts = new List<IntPtr>();
        List<IntPtr> appWindows = new List<IntPtr>();
        Dictionary<uint, string> processes = new Dictionary<uint, string>();

        EnumWindowsProc topCallback = delegate(IntPtr window, IntPtr lParam)
        {
            string className = ClassName(window);
            if (className == "Shell_TrayWnd" || className == "Shell_SecondaryTrayWnd")
            {
                hosts.Add(window);
                return true;
            }
            uint processId = ProcessId(window);
            string processName = ProcessName(processId, processes);
            string title = WindowText(window);
            if (IsWatchedProcess(processName) ||
                title.IndexOf("PrayerAutomation.Taskbar", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                appWindows.Add(window);
            }
            return true;
        };
        EnumWindows(topCallback, IntPtr.Zero);
        GC.KeepAlive(topCallback);

        hosts.Sort(delegate(IntPtr first, IntPtr second)
        {
            string firstClass = ClassName(first);
            string secondClass = ClassName(second);
            int firstRank = firstClass == "Shell_TrayWnd" ? 0 : 1;
            int secondRank = secondClass == "Shell_TrayWnd" ? 0 : 1;
            if (firstRank != secondRank)
            {
                return firstRank.CompareTo(secondRank);
            }
            RECT firstRect;
            RECT secondRect;
            GetWindowRect(first, out firstRect);
            GetWindowRect(second, out secondRect);
            int compare = firstRect.Left.CompareTo(secondRect.Left);
            if (compare != 0)
            {
                return compare;
            }
            compare = firstRect.Top.CompareTo(secondRect.Top);
            if (compare != 0)
            {
                return compare;
            }
            return first.ToInt64().CompareTo(second.ToInt64());
        });
        appWindows.Sort(delegate(IntPtr first, IntPtr second)
        {
            int compare = ProcessId(first).CompareTo(ProcessId(second));
            if (compare != 0)
            {
                return compare;
            }
            compare = string.CompareOrdinal(ClassName(first), ClassName(second));
            if (compare != 0)
            {
                return compare;
            }
            compare = string.CompareOrdinal(WindowText(first), WindowText(second));
            if (compare != 0)
            {
                return compare;
            }
            return first.ToInt64().CompareTo(second.ToInt64());
        });

        StringBuilder report = new StringBuilder();
        if (hosts.Count == 0)
        {
            report.AppendLine("HOST: tidak ditemukan jendela Shell_TrayWnd atau Shell_SecondaryTrayWnd");
        }
        foreach (IntPtr host in hosts)
        {
            AppendHost(report, host, processes);
        }
        if (appWindows.Count == 0)
        {
            report.AppendLine("APPWIN: tidak ditemukan jendela proses AyoJamaah atau TaskbarVisualSmoke");
        }
        foreach (IntPtr appWindow in appWindows)
        {
            AppendAppWindow(report, appWindow, processes);
        }
        return report.ToString().TrimEnd('\n');
    }
}
'@

Add-Type -TypeDefinition $nativeSource -Language CSharp

$utf8 = New-Object System.Text.UTF8Encoding($false)
$writer = New-Object System.IO.StreamWriter($reportPath, $false, $utf8)
$writer.AutoFlush = $true

function Write-ReportLine {
    param([string]$Text)
    $writer.WriteLine($Text)
    Write-Host $Text
}

$script:TaskbarLogPattern = ' INFO \[taskbar\.'
$script:LogState = @{ Path = ''; Offset = 0L; Remainder = '' }

function Open-ReadShared {
    param([string]$Path)
    return [System.IO.File]::Open($Path, [System.IO.FileMode]::Open,
        [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
}

function Get-AppProcessSummary {
    $process = Get-Process -Name 'AyoJamaah' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $process) {
        $process = Get-Process | Where-Object { $_.ProcessName -like 'AyoJamaah*' } |
            Select-Object -First 1
    }
    if ($null -eq $process) {
        return 'Aplikasi AyoJamaah: proses tidak ditemukan'
    }
    $version = '(tidak terbaca)'
    try { $version = $process.MainModule.FileVersionInfo.FileVersion } catch { }
    return 'Aplikasi AyoJamaah: pid=' + $process.Id + ' versi=' + $version
}

function Get-WidgetConfigLines {
    $configPath = Join-Path $env:APPDATA 'PrayerAutomation\config.json'
    if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) {
        return @('Config widget: berkas tidak ditemukan; nilai bawaan aplikasi dipakai.')
    }
    try {
        $config = Get-Content -LiteralPath $configPath -Raw -Encoding UTF8 -ErrorAction Stop |
            ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        return @('Config widget: gagal dibaca: ' + $_.Exception.Message)
    }
    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('Config widget (hanya tiga kunci taskbar):')
    foreach ($name in @('taskbar_widget', 'taskbar_widget_host_mode', 'taskbar_widget_monitor_mode')) {
        $property = $config.PSObject.Properties[$name]
        if ($null -eq $property) {
            $lines.Add('  ' + $name + '=(tidak tersimpan; bawaan)')
        }
        else {
            $lines.Add('  ' + $name + '=' + [string]$property.Value)
        }
    }
    return $lines.ToArray()
}

function Get-TaskbarLogTail {
    param([string]$Path, [int]$MaxLines = 40, [int]$MaxBytes = 262144)
    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return @('Log aplikasi: berkas belum ada: %LOCALAPPDATA%\PrayerAutomation\prayer_automation.log')
    }
    try {
        $stream = Open-ReadShared -Path $Path
        try {
            $length = [int][Math]::Min([long]$MaxBytes, $stream.Length)
            if ($stream.Length -gt $length) {
                [void]$stream.Seek($stream.Length - $length, [System.IO.SeekOrigin]::Begin)
            }
            $buffer = New-Object byte[] $length
            $read = 0
            while ($read -lt $length) {
                $count = $stream.Read($buffer, $read, $length - $read)
                if ($count -le 0) { break }
                $read += $count
            }
        }
        finally { $stream.Dispose() }
        $text = $utf8.GetString($buffer, 0, $read)
        $taskbarLines = New-Object System.Collections.Generic.List[string]
        foreach ($line in ($text -split "`n")) {
            $clean = $line.TrimEnd("`r")
            if ($clean -match $script:TaskbarLogPattern) { $taskbarLines.Add($clean) }
        }
        $start = [Math]::Max(0, $taskbarLines.Count - $MaxLines)
        $result = New-Object System.Collections.Generic.List[string]
        $result.Add('Log aplikasi (hanya baris INFO taskbar; ' +
            ($taskbarLines.Count - $start) + ' dari ' + $taskbarLines.Count + ' baris):')
        for ($index = $start; $index -lt $taskbarLines.Count; $index++) {
            $result.Add('  LOG-LAMA ' + $taskbarLines[$index])
        }
        return $result.ToArray()
    }
    catch {
        return @('Log aplikasi: gagal dibaca: ' + $_.Exception.Message)
    }
}

function Initialize-LogFollow {
    param([string]$Path)
    $offset = 0L
    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        try { $offset = (New-Object System.IO.FileInfo($Path)).Length } catch { $offset = 0L }
    }
    $script:LogState = @{ Path = $Path; Offset = $offset; Remainder = '' }
}

function Read-TaskbarLogNewLines {
    $path = [string]$script:LogState.Path
    if ([string]::IsNullOrEmpty($path) -or
        -not (Test-Path -LiteralPath $path -PathType Leaf)) { return @() }
    try {
        $stream = Open-ReadShared -Path $path
        try {
            $length = $stream.Length
            if ($length -lt [long]$script:LogState.Offset) {
                $script:LogState.Offset = 0L
                $script:LogState.Remainder = ''
            }
            $count = [int]($length - [long]$script:LogState.Offset)
            if ($count -le 0) { return @() }
            [void]$stream.Seek([long]$script:LogState.Offset, [System.IO.SeekOrigin]::Begin)
            $buffer = New-Object byte[] $count
            $read = 0
            while ($read -lt $count) {
                $got = $stream.Read($buffer, $read, $count - $read)
                if ($got -le 0) { break }
                $read += $got
            }
            $script:LogState.Offset = [long]$script:LogState.Offset + $read
        }
        finally { $stream.Dispose() }
        $text = $utf8.GetString($buffer, 0, $read)
        $combined = [string]$script:LogState.Remainder + $text
        $result = New-Object System.Collections.Generic.List[string]
        $start = 0
        while ($true) {
            $newline = $combined.IndexOf("`n", $start)
            if ($newline -lt 0) { break }
            $clean = $combined.Substring($start, $newline - $start).TrimEnd("`r")
            if ($clean -match $script:TaskbarLogPattern) { $result.Add($clean) }
            $start = $newline + 1
        }
        $script:LogState.Remainder = $combined.Substring($start)
        return $result.ToArray()
    }
    catch {
        return @()
    }
}

$logPath = Join-Path $env:LOCALAPPDATA 'PrayerAutomation\prayer_automation.log'

try {
    Write-ReportLine ('Waktu mulai: ' + (Get-Date).ToString('yyyy-MM-dd HH:mm:ss.fff zzz'))
    Write-ReportLine ('Windows: ' + [System.Environment]::OSVersion.VersionString)
    Write-ReportLine ('PowerShell: ' + $PSVersionTable.PSVersion.ToString())
    Write-ReportLine (Get-AppProcessSummary)
    Write-ReportLine 'Probe ini hanya membaca keadaan jendela, konfigurasi widget, dan log taskbar. Yang ditulis hanya berkas laporan baru di folder ini.'
    foreach ($line in (Get-WidgetConfigLines)) { Write-ReportLine $line }
    foreach ($line in (Get-TaskbarLogTail -Path $logPath)) { Write-ReportLine $line }
    Initialize-LogFollow -Path $logPath
    Write-ReportLine ('Durasi: ' + $DurationSeconds + ' dtk, interval sampel: ' + $IntervalMs + ' ms')
    Write-ReportLine 'Mulai memantau...'

    $started = Get-Date
    $lastSnapshot = $null
    $lastHeartbeat = $started
    while (((Get-Date) - $started).TotalSeconds -lt $DurationSeconds) {
        $now = Get-Date
        foreach ($line in (Read-TaskbarLogNewLines)) {
            Write-ReportLine ('LOG ' + $line)
        }
        $snapshot = [TaskbarAutoHideProbe]::Snapshot()
        if ($snapshot -ne $lastSnapshot) {
            Write-ReportLine ('[' + $now.ToString('HH:mm:ss.fff') + '] PERUBAHAN')
            foreach ($line in ($snapshot -split "`n")) {
                Write-ReportLine ('  ' + $line)
            }
            $lastSnapshot = $snapshot
            $lastHeartbeat = $now
        }
        elseif (($now - $lastHeartbeat).TotalSeconds -ge 5) {
            Write-ReportLine ('[' + $now.ToString('HH:mm:ss.fff') + '] masih memantau...')
            $lastHeartbeat = $now
        }
        Start-Sleep -Milliseconds $IntervalMs
    }
    foreach ($line in (Read-TaskbarLogNewLines)) {
        Write-ReportLine ('LOG ' + $line)
    }
    $leftover = ([string]$script:LogState.Remainder).TrimEnd("`r")
    if ($leftover.Length -gt 0 -and $leftover -match $script:TaskbarLogPattern) {
        Write-ReportLine ('LOG ' + $leftover)
    }
    Write-ReportLine ('[' + (Get-Date).ToString('HH:mm:ss.fff') + '] SELESAI')
}
finally {
    $writer.Dispose()
}

Write-Host ''
Write-Host ('Laporan disimpan: ' + $reportPath)
