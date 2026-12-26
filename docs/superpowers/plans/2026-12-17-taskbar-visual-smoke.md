# Taskbar Visual Smoke Harness Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Build a repeatable Windows smoke executable that attaches the real 2.9.9 taskbar panel, runs automated geometry and interaction checks, and writes an HTML/JSON report with screenshots.

**Architecture:** A standalone WPF x64 console executable `tests/TaskbarVisualSmoke` references the UI assembly by alias and creates the internal `TaskbarCountdownPanel` through reflection with a fresh in-memory `AppSettings`. It discovers Explorer taskbar hosts and panel windows with its own Win32 probes, drives shortcuts with `SendInput`, captures screenshots through GDI, and writes a report plus a browser-launchable `laporan.html`. A `.cmd` wrapper and a CI build artifact make it usable on a Windows PC without the .NET SDK.

**Tech Stack:** C# 14 / .NET 10 (`net10.0-windows10.0.26100.0`), WPF, Win32 P/Invoke, `System.Text.Json`, GitHub Actions `windows-latest`.

**Spec:** `docs/superpowers/specs/2026-12-17-taskbar-visual-smoke-design.md`

## Global Constraints

- Harness targets Windows 10 build 19041+ and Windows 11, x64.
- Harness must not modify `config.json`, taskbar settings, Explorer files, or production application code.
- Production panel files are not changed by this plan; the harness only consumes the built UI assembly.
- No administrator rights, no DLL injection, no shell replacement support beyond failing closed with exit code 3 when no Explorer taskbar host exists.
- CI only builds and uploads the self-contained `win-x64` artifact; CI never runs visual scenarios.
- Exit codes: `0` when there is no failed check, `2` when any check fails or arguments are invalid, `3` when the environment is unsupported.
- Report status display in Indonesian: **Lulus**, **Gagal**, **Perlu dilihat**, **Dilewati**; JSON tokens are `pass`, `fail`, `needs-review`, `skipped`.
- Keep `visual=unverified` in docs until a real Windows PC report has been inspected.
- Do not push, tag, release, open a PR, or merge without an explicit request in the same turn.
- Do not run `tests/SingleInstanceSmoke`.
- Reader-facing docs updates must finish with the `human-content` skill followed by `humanizer` as the last editing step.

## Review Focus

- **Taskbar penuh or narrow:** the production API may intentionally hide or compact the panel; the harness must report **Perlu dilihat**/**Dilewati** with the status text instead of a false **Gagal** when no panel can fit.
- **Mixed DPI and multi-monitor:** physical coordinates for bounds, cursor clicks, and screenshots must match the monitor DPI; the harness enables Per-Monitor V2 before creating any window and fails clearly when that setup is unavailable.
- **User input or session interference:** a shortcut can be interrupted by the user or a secure desktop; each interaction has a timeout and `finally` releases keys, closes shell overlays, and restores the cursor.
- **Explorer restart cannot relaunch Explorer:** the restart step is opt-in and must always try to start `explorer.exe` again even after a failure, reporting a clear failure if the shell does not return.
- **Secondary taskbar status overwrites:** the status callback is global per panel; the harness checks panel windows per host and matches expected status strings from the collected message list, never from only the last message.

---

### Task 1: Project scaffold, options, report, and environment checks

**Files:**
- Create: `tests/TaskbarVisualSmoke/TaskbarVisualSmoke.csproj`
- Create: `tests/TaskbarVisualSmoke/SmokeOptions.cs`
- Create: `tests/TaskbarVisualSmoke/Report.cs`
- Create: `tests/TaskbarVisualSmoke/NativeMethods.cs`
- Create: `tests/TaskbarVisualSmoke/Program.cs`
- Commit: `docs/superpowers/specs/2026-12-17-taskbar-visual-smoke-design.md` and this plan with the first code commit.

**Interfaces:**
- Consumes: `tests/FormTypographySmoke/FormTypographySmoke.csproj` reference pattern (`ProjectReference` with `Aliases="ProductUi"`, Rust `None` include).
- Produces:
  - `internal sealed record SmokeOptions(string OutputDirectory, string? Mode, string? Monitor, bool IncludeExplorerRestart, bool NoOpen, bool NoPause);`
  - `internal static SmokeOptions Parse(string[] args, DateTime now);`
  - `internal enum CheckStatus { Pass, Fail, NeedsReview, Skipped }`
  - `internal sealed record CheckEntry(string Scenario, string Name, CheckStatus Status, string Detail, string? Screenshot);`
  - `internal sealed class SmokeReport { bool EnvironmentUnsupported; string OutputDirectory; IReadOnlyList<CheckEntry> Checks; void AddEnvironment(string); void Add(CheckEntry); void Write(); int ExitCode { get; } string HtmlPath { get; } }`
  - `internal static class NativeMethods { bool TryEnablePerMonitorV2(); bool IsPerMonitorV2(); ... }`
  - `internal static class Program { [STAThread] internal static int Main(string[] args); }`

- [ ] **Step 1: Create the smoke project file**

Use the WPF smoke project shape from `FormTypographySmoke`: `OutputType Exe`, `TargetFramework net10.0-windows10.0.26100.0`, `UseWPF true`, nullable and implicit usings enabled, `RuntimeIdentifier win-x64`, `RustTarget` default `x86_64-pc-windows-gnu`, `ProjectReference` to `src/PrayerAutomation.UI/PrayerAutomation.UI.csproj` with `<Aliases>ProductUi</Aliases>`, and `<None Include="../../target/$(RustTarget)/release/prayer_core.dll" Link="prayer_core.dll" CopyToOutputDirectory="PreserveNewest" />`.

- [ ] **Step 2: Implement argument parsing**

`SmokeOptions.Parse` accepts only these flags and values:

| Argument | Rule |
| --- | --- |
| `--out <folder>` | Non-empty path; default `hasil-uji-taskbar-{now:yyyyMMdd-HHmmss}` in current directory. |
| `--mode auto\|embedded\|overlay` | Case-insensitive; invalid value throws `ArgumentException`. |
| `--monitor primary\|all` | Case-insensitive; invalid value throws `ArgumentException`. |
| `--include-explorer-restart` | Boolean flag, default false. |
| `--no-open` | Boolean flag, default false. |
| `--no-pause` | Boolean flag, default false. |

Reject unknown flags and missing `--out`/`--mode`/`--monitor` values with `ArgumentException`; `Program` prints the message to stderr and returns `2`.

- [ ] **Step 3: Implement the report writer**

`SmokeReport` accumulates environment strings and `CheckEntry` values. `Write()` creates `OutputDirectory` and `screenshot/`, writes `laporan.json` with indented JSON and status tokens `pass`, `fail`, `needs-review`, `skipped`, and writes `laporan.html` with inline CSS, Indonesian status labels, escaped text, summary counts, and `<img src="...">` for entries that have a screenshot path. `ExitCode` is `3` when `EnvironmentUnsupported`, else `2` when any check has `Fail`, else `0`. Do not include user names or absolute user profile paths in the environment lines.

- [ ] **Step 4: Implement DPI awareness and environment metadata**

`NativeMethods` includes `SetProcessDpiAwarenessContext(new IntPtr(-4))` for Per-Monitor V2 before any WPF object is created, plus probes for the active context, `RtlGetVersion` build number, process architecture, and `EnumDisplayMonitors`/`GetMonitorInfoW` monitor rectangles and primary flags. `Program.Main` calls `TryEnablePerMonitorV2()` first, creates a WPF `Application` with `ShutdownMode.OnExplicitShutdown`, runs an async startup workflow, writes the report even when an unexpected exception occurs, and returns `report.ExitCode`.

Add environment lines for Windows version/build, x64/process bitness, DPI awareness result, and each monitor (`bounds`, `primary`, `dpi` probe). Add a check entry `DPI Per-Monitor V2` that fails with detail when enabling failed; when it fails, add a fail entry and stop before creating panel windows.

For the first deliverable, the startup workflow may only collect environment lines, write the report, and return. It must not create the panel yet.

- [ ] **Step 5: Build compile-only and commit**

Run in Debian proot with the existing `LD_PRELOAD=/tmp/noprio.so` shim:

```bash
dotnet build tests/TaskbarVisualSmoke/TaskbarVisualSmoke.csproj -c Release \
  -p:EnableWindowsTargeting=true -p:SkipRustBuild=true \
  -m:1 -nodeReuse:false -p:UseSharedCompilation=false
```

Expected: `Build succeeded.`

Check `git diff --check`, then commit the approved spec, plan, and scaffold together with message `docs(taskbar): add visual smoke harness design and plan` (include Task 1 files in the same commit only if the repo convention accepts combined docs/code commits; otherwise use `feat(taskbar): scaffold visual smoke harness`).

---

### Task 2: Host discovery, panel harness, attach checks, and screenshots

**Files:**
- Modify: `tests/TaskbarVisualSmoke/NativeMethods.cs`
- Create: `tests/TaskbarVisualSmoke/HostDiscovery.cs`
- Create: `tests/TaskbarVisualSmoke/PanelHarness.cs`
- Create: `tests/TaskbarVisualSmoke/Screenshot.cs`
- Create: `tests/TaskbarVisualSmoke/AttachChecks.cs`
- Modify: `tests/TaskbarVisualSmoke/Program.cs`

**Interfaces:**
- Consumes: Task 1 `SmokeOptions`, `SmokeReport`, `CheckEntry`, `NativeMethods.TryEnablePerMonitorV2`.
- Produces:
  - `internal sealed record TaskbarHostInfo(IntPtr Handle, string ClassName, System.Windows.Rect Bounds, bool IsPrimary, int Dpi, uint ProcessId, string OwnerExecutable);`
  - `internal static class HostDiscovery { internal static IReadOnlyList<TaskbarHostInfo> FindHosts(); internal static IReadOnlyList<TaskbarHostInfo> SelectForMonitor(IReadOnlyList<TaskbarHostInfo> hosts, string monitorMode); }`
  - `internal sealed record PanelWindow(IntPtr Handle, IntPtr Host, bool IsEmbedded, bool IsOverlay, System.Windows.Rect Bounds, uint Style, uint ExStyle, int Dpi);`
  - `internal sealed class PanelHarness : IDisposable { internal PanelHarness(string hostMode, string monitorMode, Action openDetail); internal string RendererMode { get; } internal int OpenDetailCount { get; } internal IReadOnlyList<string> StatusMessages { get; } internal void RefreshRendererMode(); internal IReadOnlyList<PanelWindow> FindPanelWindows(IReadOnlyList<TaskbarHostInfo> hosts); public void Dispose(); }`
  - `internal static class AttachChecks { internal static async Task<IReadOnlyList<CheckEntry>> RunAsync(string scenario, string mode, string monitorMode, PanelHarness panel, IReadOnlyList<TaskbarHostInfo> allHosts, IReadOnlyList<TaskbarHostInfo> selectedHosts, SmokeReport report); }`
  - `internal sealed record ScreenshotResult(string RelativePath, string? Error); internal static class Screenshot { internal static ScreenshotResult Capture(string outputDirectory, string fileName, System.Windows.Rect bounds); }`

- [ ] **Step 1: Implement independent host discovery**

Use `FindWindowExW` for classes `Shell_TrayWnd` and `Shell_SecondaryTrayWnd`; read bounds via `GetWindowRect`, visibility via `IsWindowVisible`, owner executable via `GetWindowThreadProcessId` + `OpenProcess(0x1000)` + `QueryFullProcessImageNameW` + `CloseHandle`, DPI via `GetDpiForWindow`, and monitor primary flag via `MonitorFromWindow`/`GetMonitorInfoW`. Mark `IsPrimary` from `MONITORINFOF_PRIMARY`, not from window class.

`FindHosts()` returns all valid taskbar class windows; `SelectForMonitor` returns primary hosts only for `primary`, and all hosts for `all`. The orchestrator treats a host as usable only when its owner executable file name is `explorer.exe`; if no usable host exists, add a `Host Discovery` check with `Skipped` detail `Taskbar Explorer tidak ditemukan; uji visual memerlukan taskbar Explorer.` and set `EnvironmentUnsupported = true` so `Program` writes the report and returns `3`.

- [ ] **Step 2: Implement the reflection panel harness**

Instantiate `PrayerAutomation.UI.TaskbarCountdownPanel` from `typeof(ProductUi::PrayerAutomation.UI.App).Assembly`:

- Create `PrayerAutomation.UI.AppSettings` via `Activator.CreateInstance(type, nonPublic: true)`.
- Set `TaskbarWidgetHostMode` to the requested mode and `TaskbarWidgetMonitorMode` to the requested monitor mode through reflection properties.
- Find the 4-parameter internal constructor `(AppSettings, Action, Action<string>, Func<IntPtr, TaskbarPanelSnapshot>)`; pass `openDetail` as an `Action` that increments `OpenDetailCount`, pass a `StatusMessages` collector as `Action<string>`, and pass `null` for capture.
- Store the created object and call `Dispose()` in `IDisposable.Dispose`. Never access `SettingsStore` or write any file under `%APPDATA%`.
- Read `RendererMode` via the nonpublic property on a refresh call; expose all collected status strings.

`FindPanelWindows` enumerates top-level windows of `Environment.ProcessId` with `EnumWindows` and children of each supplied host with `EnumChildWindows`. Classify:

- embedded: window is a child of the host (`GetParent(handle) == host`) and has `WS_CHILD` (`0x40000000`);
- overlay: window is not a child of the host, has `WS_POPUP` (`0x80000000`), has extended bits `WS_EX_NOACTIVATE` (`0x08000000`), `WS_EX_TOOLWINDOW` (`0x00000080`), `WS_EX_LAYERED` (`0x00080000`), and `WS_EX_NOACTIVATE` low bit (`0x00000008`), and its owner is the host or zero.

Record bounds, style, extended style, and DPI for every candidate. Ignore unrelated windows of the harness process that are not panel candidates.

- [ ] **Step 3: Implement attach checks and screenshot capture**

`AttachChecks.RunAsync` waits up to 10 seconds for at least one expected host to have a panel window, polling every 100 ms on the WPF dispatcher (`await Task.Delay(100)`), then evaluates:

- **Host set:** for `primary`, verify no panel window is attached to a non-selected host; for `all`, verify each selected host has a panel window or a documented reason.
- **Per host mode outcome:**
  - `embedded`: pass when an embedded window exists for the host; when none exists and `StatusMessages` contains `TaskbarWidgetSupport.EmbeddedUnavailableStatus` and no overlay window exists, add **Perlu dilihat** with detail `Panel di dalam taskbar tidak tersedia; pastikan sesuai matriks T09.`; overlay window in embedded mode or missing panel otherwise is `Fail`.
  - `overlay`: pass when an overlay window exists; missing is `Fail` unless status is `OverlayUnavailableStatus`, which is `Perlu dilihat` with detail.
  - `auto`: embedded passes; overlay passes only when `StatusMessages` contains `TaskbarWidgetSupport.EmbeddedFallbackStatus`; if neither exists and any status contains `Taskbar penuh` or `Taskbar sedang tidak merespons` or `menunggu posisi baru`, use **Perlu dilihat** with the actual status text; otherwise `Fail`.
- **Geometry and styles:** for each found panel window verify visible, process id equals `Environment.ProcessId`, embedded parent/child relationship and `WS_CHILD` set with `WS_POPUP` clear, region type `2` or `3` for embedded, bounds inside host with 1 px tolerance, overlay ownership/style bits, and `GetDpiForWindow(panel) == GetDpiForWindow(host)`. Report each host as a separate `CheckEntry` with host class/bounds/DPI in the detail, never only a scenario-wide boolean.
- **Status messages:** check that status strings do not contain `TaskbarWidgetSupport.MissingHostStatus` while hosts exist, and that unexpected error strings (`Panel taskbar belum dapat ditampilkan`) fail. Compare against the full `StatusMessages` collection, not `StatusMessages.Last()`.
- **Screenshot:** capture the host bounds (or virtual screen if host capture fails) into `screenshot/{index:00}-{scenario}-{hostClass}.png` and add a **Perlu dilihat** entry named `Tampilan panel di taskbar` with detail `Periksa screenshot: panel tidak terpotong, tidak menutupi ikon, dan kontras wajar.`

`Screenshot.Capture` uses `System.Drawing.Graphics.CopyFromScreen` into a `Format32bppArgb` bitmap and saves PNG; clamp bounds to the virtual screen (`SystemInformation.VirtualScreen`); return an error detail instead of throwing.

- [ ] **Step 4: Wire scenarios into Program**

Default scenario list when args do not limit them:

- `mode` list: `["auto", "embedded", "overlay"]`;
- `monitor` list: `["primary"]` plus `["all"]` only when `HostDiscovery.FindHosts()` has more than one usable host.

For each `(mode, monitor)` pair, create a `PanelHarness`, run `AttachChecks.RunAsync`, dispose the harness, and continue. Add a scenario separator entry or include the scenario name in every `CheckEntry`. Write the report at the end and open `HtmlPath` with `Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })` unless `NoOpen`; wrap browser launch in `try/catch` and ignore browser launch failure without changing exit code.

- [ ] **Step 5: Build compile-only and commit**

Run the same proot compile-only build from Task 1; expected `Build succeeded.` Check `git diff --check`. Commit with message `feat(taskbar): probe hosts and check embedded panel placement` (or similar).

---

### Task 3: Input simulation, shortcuts, click check, and cleanup

**Files:**
- Modify: `tests/TaskbarVisualSmoke/NativeMethods.cs`
- Create: `tests/TaskbarVisualSmoke/InteractionChecks.cs`
- Modify: `tests/TaskbarVisualSmoke/Program.cs`
- Modify: `tests/TaskbarVisualSmoke/Report.cs` (only if screenshot counters need an index helper)

**Interfaces:**
- Consumes: Task 2 `PanelHarness`, `PanelWindow`, `AttachChecks`, `Screenshot`, `NativeMethods`.
- Produces:
  - `internal static class InteractionChecks { internal static async Task<IReadOnlyList<CheckEntry>> RunAsync(string scenario, PanelHarness panel, IReadOnlyList<TaskbarHostInfo> hosts, string outputDirectory); }`
  - Native helpers: `SendKey(ushort vk, bool keyDown)`, `SendShortcut(params ushort[] keys)`-style sequence helper, `SetCursorPos(int x, int y)`, `GetCursorPos(out int x, out int y)`, `GetForegroundWindow()`.

- [ ] **Step 1: Implement input helpers with failure detection**

Use `SendInput` with `INPUT_KEYBOARD` and `INPUT_MOUSE` structs; return false when `SendInput` returns fewer events than requested. Use `KEYEVENTF_KEYUP` for key releases. For mouse click use `SetCursorPos` then `SendInput` left down/up; capture original cursor position at start and restore in `finally`. Before scenarios, `Program` prints the warning:

`PERINGATAN: uji ini akan mensimulasikan Win+D, Win+S, Win+Tab, tombol Start, dan Peek. Jangan menyentuh keyboard atau mouse. Tekan Enter untuk mulai (5 detik).`

Wait 3 seconds (or let Ctrl+C abort) before creating the first panel; this text is fixed and does not use `human-content` because it is a test-harness console message.

- [ ] **Step 2: Implement `WaitForVisiblePanelAsync` and shortcut checks**

Run checks in this order, each with screenshots saved through `Screenshot.Capture` and each result as `CheckEntry`:

1. `Win+D buka`: send Win+D, wait 600 ms, screenshot `win-d-buka`, verify every expected host panel is still visible and inside host after up to 2 seconds.
2. `Win+D tutup`: send Win+D again, wait up to 2 seconds for panel visibility to recover, screenshot `win-d-tutup`; fail with actual elapsed time and window state if not recovered.
3. `Win+S`: send Win+S, wait 800 ms, screenshot `search`, send Esc, wait up to 2 seconds for recovery.
4. `Win+Tab`: send Win+Tab, wait 800 ms, screenshot `task-view`, send Esc, wait up to 2 seconds for recovery.
5. `Start`: send Win key down/up, wait 600 ms, screenshot `start`, send Esc, wait up to 2 seconds for recovery.
6. `Peek`: hold Win+`,` (comma, `VK_OEM_COMMA = 0xBC`) for 600 ms, screenshot `peek`, release keys, wait 600 ms, verify panel still visible.

Each shortcut check passes only when the panel window is visible and still inside the same host after the action and after recovery. When a check cannot find a panel to observe (for example taskbar full), add **Perlu dilihat** with the reason from `panel.StatusMessages` instead of a false fail. Add a **Perlu dilihat** entry for each during-action screenshot with a short caption.

- [ ] **Step 3: Implement click-to-Detail check**

Pick the primary host panel window (or the first found panel if primary has none), compute the integer center point of its bounds, save cursor and foreground window handle and current `panel.OpenDetailCount`, click center, wait 400 ms, then check:

- `panel.OpenDetailCount == before + 1`;
- panel window still exists and is visible;
- `GetForegroundWindow()` equals the saved foreground handle (panel must not steal focus);
- restore cursor position in `finally`.

Add one check `Klik panel membuka Detail` and a screenshot `klik-panel` as **Perlu dilihat**. If no panel window exists, add **Dilewati** with `Tidak ada panel untuk diklik`.

- [ ] **Step 4: Implement cleanup and interruption handling**

Wrap all input checks in `try/finally`: release Win, comma, and any pressed keys; send Esc; if Win+D was toggled open and panel was not visible after toggling, send Win+D again once; restore cursor. If `SendInput` returns false, add `Gagal` entry `Input simulasi ditolak; pastikan jendela uji aktif dan desktop tidak terkunci.` and stop further input steps. Each step has a 2-second visibility poll, so a stuck shell cannot hang the harness.

Add an `Input simulasi` pass check when all steps run to completion.

- [ ] **Step 5: Wire interaction checks and warning into Program**

Run `InteractionChecks.RunAsync` only when `AttachChecks` found at least one panel window for the scenario. Keep timeout/cleanup behavior in `InteractionChecks`. Build compile-only in proot and `git diff --check`; commit with message `feat(taskbar): exercise taskbar shortcuts and panel click`.

---

### Task 4: Optional Explorer restart and final orchestration

**Files:**
- Create: `tests/TaskbarVisualSmoke/ExplorerRestartCheck.cs`
- Modify: `tests/TaskbarVisualSmoke/Program.cs`
- Modify: `tests/TaskbarVisualSmoke/PanelHarness.cs` (if a fresh-harness helper is needed)

**Interfaces:**
- Consumes: Task 2 `HostDiscovery`, `PanelHarness`, `AttachChecks`, `Screenshot`; Task 3 orchestration.
- Produces:
  - `internal static class ExplorerRestartCheck { internal static async Task<IReadOnlyList<CheckEntry>> RunAsync(string scenario, IReadOnlyList<TaskbarHostInfo> oldHosts, string outputDirectory, bool confirmed); }`

- [ ] **Step 1: Implement opt-in confirmation and safe Explorer restart**

`Program` prompts on the console only when `--include-explorer-restart` is passed:

`Restart Explorer akan menutup taskbar sementara. Ketik "ya" untuk melanjutkan: `

If input is not `ya`/`YA`, add one `Skipped` entry `Restart Explorer` with detail `Tidak dikonfirmasi pengguna.` and do not touch Explorer. Otherwise:

1. Record old host handles and old Explorer process IDs; add a prerequisite check that `explorer` process exists; if not, add `Skipped` and return.
2. Screenshot before restart.
3. Stop all `explorer` processes with `Process.GetProcessesByName("explorer")` + `Kill()`; wait up to 5 seconds for old host handles to become invalid.
4. Start `explorer.exe` in a `try/finally` that always starts Explorer if it was stopped and no process with name `explorer` exists after the attempt.
5. Wait up to 20 seconds for at least one new usable taskbar host whose handle differs from every old handle, and for the panel window to attach to the new host. If Explorer does not return or panel does not reattach, add **Gagal** with actual elapsed time and tell the user to run `explorer.exe` if taskbar is missing.
6. Screenshot after restart; add checks `Explorer restart: host baru` and `Explorer restart: panel terpasang ulang`, plus a **Perlu dilihat** entry for the screenshot.

Run this check only once, after the first scenario with an attached panel, and only when the option is true.

- [ ] **Step 2: Complete Program scenario orchestration and exit behavior**

`Program` flow:

1. Parse options; on `ArgumentException` print to stderr and return `2`.
2. Enable Per-Monitor V2; if false, create report, add failed check, write report, return `2` (do not open browser when DPI setup failed? open report unless `--no-open`; choose open report in both failure paths unless `--no-open`).
3. Collect environment lines and add them to report.
4. `HostDiscovery.FindHosts()`; filter usable Explorer hosts; if none, add `Skipped` check `Taskbar Explorer` with detail and set `EnvironmentUnsupported = true`, write report, print report path, return `3`.
5. Print warning and wait 3 seconds before any panel window is created.
6. Run each `(mode, monitor)` scenario; dispose each harness even when checks throw (`try/finally`); catch unexpected exceptions into one `Gagal` check with exception type/message (no paths).
7. If `IncludeExplorerRestart`, run restart check only once after the first scenario that produced a panel.
8. Write report, print `Laporan: {report.HtmlPath}`; open report with `Process.Start` unless `--no-open`; return `report.ExitCode`.

Exit code rules: `3` if `EnvironmentUnsupported`; else `2` if any `Fail`; otherwise `0` even when `NeedsReview` or `Skipped` entries remain.

- [ ] **Step 3: Compile-only and commit**

Build compile-only in proot, run `git diff --check`, and commit with message `feat(taskbar): add optional Explorer restart check`.

---

### Task 5: Windows launcher and CI artifact

**Files:**
- Create: `tools/taskbar-smoke/Jalankan-UjiTaskbar.cmd`
- Modify: `.github/workflows/ci.yml`

**Interfaces:**
- Consumes: published output `TaskbarVisualSmoke.exe` and its runtime files.
- Produces: folder `out/taskbar-visual-smoke/` and CI artifact `TaskbarVisualSmoke-win-x64` containing `TaskbarVisualSmoke-win-x64.zip`.

- [ ] **Step 1: Write the `.cmd` wrapper**

Create `tools/taskbar-smoke/Jalankan-UjiTaskbar.cmd` with CRLF or LF consistent with repo scripts; content must run from its own directory, fail clearly if `TaskbarVisualSmoke.exe` is missing, forward all arguments with `%*`, print a short Indonesian message, pause unless `--no-pause` is present, and exit with the harness exit code:

```bat
@echo off
setlocal
cd /d "%~dp0"
if not exist "TaskbarVisualSmoke.exe" (
  echo TaskbarVisualSmoke.exe tidak ditemukan. Ekstrak seluruh isi ZIP terlebih dahulu.
  pause
  exit /b 1
)
TaskbarVisualSmoke.exe %*
set "CODE=%ERRORLEVEL%"
echo.
if not "%CODE%"=="0" echo Uji selesai dengan kode %CODE%. Periksa laporan untuk detail.
pause
exit /b %CODE%
```

Note: `--no-pause` is handled by the harness to suppress its own pause only if added; the `.cmd` always pauses so double-click users can read output. If the wrapper should honor `--no-pause`, inspect `%*` for it and skip the final `pause`; choose one behavior and keep the help text in `docs/UI_ACCEPTANCE_ID.md` consistent.

- [ ] **Step 2: Extend CI to publish the harness artifact**

In `.github/workflows/ci.yml` inside the existing `dotnet-build` job after the WPF x64/x86 builds (reuse the pinned action SHAs already in the file):

```yaml
      - name: Publish TaskbarVisualSmoke (win-x64)
        run: dotnet publish tests/TaskbarVisualSmoke/TaskbarVisualSmoke.csproj -c Release -r win-x64 --self-contained true -p:RustTarget=x86_64-pc-windows-msvc -p:SkipRustBuild=true -o out/taskbar-visual-smoke

      - name: Package TaskbarVisualSmoke
        shell: pwsh
        run: |
          Copy-Item tools/taskbar-smoke/Jalankan-UjiTaskbar.cmd out/taskbar-visual-smoke/
          Compress-Archive -Path out/taskbar-visual-smoke/* -DestinationPath TaskbarVisualSmoke-win-x64.zip -Force

      - name: Upload TaskbarVisualSmoke artifact
        uses: actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9  # actions/upload-artifact@v7.0.2
        with:
          name: TaskbarVisualSmoke-win-x64
          path: TaskbarVisualSmoke-win-x64.zip
```

Do not add a job that executes the harness; CI only builds and uploads it. Validate YAML with `python3 -c "import yaml; yaml.safe_load(open('.github/workflows/ci.yml'))"` inside proot if needed.

- [ ] **Step 3: Verify local compile-only and commit**

Run proot compile-only build, verify YAML parse, run `git diff --check`, and commit with message `ci: publish taskbar visual smoke harness`.

---

### Task 6: Reader-facing documentation for the PC run

**Files:**
- Modify: `docs/UI_ACCEPTANCE_ID.md` (bagian F)
- Modify: `docs/TASKBAR_COMPATIBILITY_ID.md`
- Optional: `docs/release-notes/2.9.9.md` (only if the harness is attributed to the release; keep status `visual=unverified`)

**Interfaces:**
- Consumes: commands/args and report format from Tasks 1–5.
- Produces: instructions a PC tester can follow without reading source.

- [ ] **Step 1: Load and apply `human-content` and finish with `humanizer`**

Invoke the `human-content` skill before writing reader-facing text, then invoke `humanizer` as the final editing step for every prose edit. Keep all code, paths, command flags, versions, and `visual=unverified` unchanged.

- [ ] **Step 2: Update `docs/UI_ACCEPTANCE_ID.md` bagian F**

Add a subsection before the T01 table titled `Menjalankan harness uji visual` that explains:

- download/extract `TaskbarVisualSmoke-win-x64.zip` from CI artifact;
- close sensitive windows, then double-click `Jalankan-UjiTaskbar.cmd` (or run from Command Prompt to see output);
- do not touch keyboard/mouse during shortcuts; the harness warns first;
- folder `hasil-uji-taskbar-YYYYMMDD-HHMMSS` contains `laporan.html`, `laporan.json`, and `screenshot/`;
- send the whole folder back for review; open `laporan.html` to see **Lulus**, **Gagal**, **Perlu dilihat**, and **Dilewati**;
- run again for Windows 10 taskbar positions left/right/top/bottom, mixed DPI or multi-monitor setup, and third-party tools that keep Explorer taskbar;
- optional `--include-explorer-restart` requires confirmation;
- `--mode`, `--monitor`, `--out`, `--no-open`, `--no-pause` arguments;
- harness does not prove visual quality alone: screenshots marked **Perlu dilihat** still need a human check.

Keep the existing statement that T01–T12 remain unverified until a real PC report is attached.

- [ ] **Step 3: Update `docs/TASKBAR_COMPATIBILITY_ID.md`**

Add a short paragraph under `Batas klaim` or a new `Alat uji` subsection: the harness path, what it checks automatically, that it does not change user settings, and that status remains `visual=unverified` until reports from Windows 10/11 are reviewed.

- [ ] **Step 4: Verify and commit**

Run `git diff --check`; confirm `visual=unverified` remains in `docs/TASKBAR_COMPATIBILITY_ID.md`, `docs/UI_ACCEPTANCE_ID.md`, `docs/release-notes/2.9.9.md`, and `docs/CHANGELOG.md`. Commit with message `docs(taskbar): explain visual smoke harness for PC testing`.

## Verification

- After every task in Termux: compile-only build of `tests/TaskbarVisualSmoke/TaskbarVisualSmoke.csproj` with `EnableWindowsTargeting=true` and `SkipRustBuild=true`; `git diff --check`; no product source edits outside tests/tools/docs/ci.
- Re-run host smoke tests if shared files change (should not change): `TaskbarPolicySmoke`, `AdditionalReminderSmoke`.
- After pushing is explicitly authorized: CI `dotnet-build` must succeed for x64 and x86, publish `TaskbarVisualSmoke-win-x64.zip`, and upload the artifact. Do not claim visual tests passed from CI.
- On a real Windows 10/11 PC: download artifact, run `Jalankan-UjiTaskbar.cmd`, inspect `laporan.html`/screenshots, and save the folder as evidence. Until then keep `visual=unverified`.
