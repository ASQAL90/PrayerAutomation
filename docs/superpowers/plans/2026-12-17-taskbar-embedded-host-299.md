# Embedded taskbar host 2.9.9 — implementation plan

Spec: `docs/superpowers/specs/2026-12-17-taskbar-embedded-host-design.md`

Branch: `fix/settings-taskbar-299` (rebased onto `origin/master` after 2.9.8 release).

## Goal

Make the taskbar widget an embedded child window of `Shell_TrayWnd` / `Shell_SecondaryTrayWnd` for Explorer and Explorer-preserving tools, with a per-taskbar, policy-driven fallback to the existing overlay. Add the **Mode panel taskbar** setting (`auto` default, `embedded`, `overlay`) and keep the desktop widget independent.

## Non-goals

- No shell replacement, DLL injection, Explorer modification, or admin requirement.
- No publication (push/tag/release/PR) and no `tests/SingleInstanceSmoke`.
- Runtime Windows 10/11 visual behavior remains unverified until a real Windows matrix is run.

## Task 1: Bounded capture coordinator (RED test already in working tree)

**Files**
- `tests/TaskbarPolicySmoke/Program.cs`
- `src/PrayerAutomation.UI/TaskbarPanelPolicy.cs`

**Steps**
1. Keep the RED test added for `TaskbarCaptureCoordinator(quietPeriod, maximumWait)`.
2. Run `TaskbarPolicySmoke` in Debian proot and confirm CS1729 RED.
3. Add an optional `maximumWait` constructor overload (default 1 s, must be >= quiet period) and `_pendingSince` tracking in `NotifyLayoutChanged`/`TryStartCapture`/`CompleteCapture`.
4. `TryStartCapture` starts when pending, no capture in flight, and either `now - lastLayoutChanged >= quietPeriod` or `now - pendingSince >= maximumWait`.
5. Run `TaskbarPolicySmoke` and confirm `PASS`.
6. Commit the pre-existing RED test together with this fix.

**Commit:** `fix(taskbar): bound capture debounce during continuous layout changes`

## Task 2: Host-mode policy seams and RED tests

**Files**
- `src/PrayerAutomation.UI/TaskbarPanelPolicy.cs`
- `src/PrayerAutomation.UI/TaskbarWidgetSupport.cs`
- `tests/TaskbarPolicySmoke/Program.cs`

**Steps**
1. Add RED tests for:
   - `TaskbarPanelPolicy.NormalizeHostMode(null/unknown/popup/native)` -> `Auto`; `embedded`/`overlay` preserved.
   - `TaskbarPanelPolicy.HostModeToken(...)` returns canonical lowercase tokens.
   - `TaskbarHostModeState` per host:
     - `Overlay` always chooses overlay;
     - `Embedded` always chooses embedded and records unsupported without fallback;
     - `Auto` starts embedded, retries after one transient failure, pins to overlay after repeated transient failures or one rejected attach;
     - a new state object (new host handle) resets to embedded.
   - `TaskbarPanelPolicy.IsEmbeddedPlacementValid(hostBounds, childBounds)` rejects out-of-host, empty, and non-finite rectangles.
   - `TaskbarDiagnosticEvents.HostAttach` and `Recovery` messages contain stable tokens only.
2. Implement `TaskbarHostMode` enum, `TaskbarRendererKind` enum, `TaskbarAttachFailure` enum, `TaskbarHostModeState` class, normalization helpers, placement validation, and diagnostics in policy/support files.
3. Confirm host smoke is GREEN.

**Commit:** `feat(taskbar): define host mode and fallback policy`

## Task 3: Persist and wire the new host mode setting

**Files**
- `src/PrayerAutomation.UI/AppSettings.cs`
- `src/PrayerAutomation.UI/App.xaml.cs`
- `src/PrayerAutomation.UI/MainWindow.xaml`
- `src/PrayerAutomation.UI/MainWindow.xaml.cs`
- `src/PrayerAutomation.UI/TaskbarCountdownPanel.cs`
- `tests/AdditionalReminderSmoke/Program.cs`
- `tests/PrayerUiLogicSmoke/Program.cs`
- `tests/UnsavedChangesSmoke/Program.cs`
- `tests/WidgetLayoutSmoke/WidgetSettingsInteractionSmoke.cs`

**Steps**
1. RED tests:
   - `AdditionalReminderSmoke`: default JSON has `taskbar_widget_host_mode = "auto"`; legacy `taskbar_widget_mode` is removed after normalize; unknown host mode -> `auto`; `embedded`/`overlay` round-trip.
   - `PrayerUiLogicSmoke`: XAML has `TaskbarWidgetHostModeBox` below screen selector with items `Otomatis/auto`, `Di dalam taskbar/embedded`, `Hamparan sementara/overlay`.
   - Update `UnsavedChangesSmoke` and `WidgetSettingsInteractionSmoke` fixtures for the new combo and preview behavior.
2. Implement in `AppSettings`:
   - constants `TaskbarWidgetHostModeAuto/Embedded/Overlay`;
   - `[JsonPropertyName("taskbar_widget_host_mode")] TaskbarWidgetHostMode = "auto"`;
   - remove `TaskbarWidgetMode`; `Normalize()` removes stale `OtherSettings["taskbar_widget_mode"]` and normalizes host mode via policy.
3. `MainWindow.xaml`: add label **Mode panel taskbar** and combo below **Tampilkan di**; thin selection handler reuses `TaskbarPreviewOptions_Changed`.
4. `MainWindow.xaml.cs`: populate/read/save/copy/dirty-track host mode; keep preview callback arity `(enabled, mode, monitorMode)` with `mode` now carrying `auto|embedded|overlay`; disable combo with other taskbar controls.
5. `App.xaml.cs`: effective mode uses preview or `Settings.TaskbarWidgetHostMode`; compare with `TaskbarCountdownPanel.HostModeToken`; pass normalized host mode into the panel settings copy.
6. Confirm host smoke tests and Windows compile checks.

**Commit:** `feat(taskbar): add taskbar panel mode setting`

## Task 4: Extract shared WPF content visual

**Files**
- `src/PrayerAutomation.UI/TaskbarPanelContentVisual.cs` (new)
- `src/PrayerAutomation.UI/TaskbarCountdownPanel.cs`
- `src/PrayerAutomation.UI/PrayerAutomation.UI.csproj`

**Steps**
1. Move creation, theme/content application, automation names/ids, click-to-detail, grid layout and sizing of `_root` into `TaskbarPanelContentVisual` without changing appearance or strings.
2. `TaskbarHostRenderer` delegates to the visual.
3. Build WPF project to confirm compile parity.

**Commit:** `refactor(taskbar): share panel content visual between renderers`

## Task 5: Embedded child host renderer and overlay fallback

**Files**
- `src/PrayerAutomation.UI/TaskbarPanelLayout.cs`
- `src/PrayerAutomation.UI/TaskbarCountdownPanel.cs`
- `src/PrayerAutomation.UI/TaskbarPanelPolicy.cs`
- `src/PrayerAutomation.UI/TaskbarWidgetSupport.cs`

**Steps**
1. Add native interop: `SetParent`, `Get/SetWindowLongPtr`, `CreateRectRgn`, `SetWindowRgn`, `DeleteObject`, `ClientToScreen` as needed; add pure `IsEmbeddedPlacementValid`.
2. Add `TaskbarEmbeddedHostRenderer`:
   - one `HwndSource` per host, style `WS_CHILD`, no `WS_POPUP`, `WS_EX_NOACTIVATE`, transparent layered rendering;
   - `SetParent` to host, verify parent/style/process/visible/screen bounds inside host;
   - `SetWindowRgn` rectangle matching the widget slot;
   - move with parent-client coordinates using `SetWindowPos(SWP_NOACTIVATE|SWP_FRAMECHANGED)`;
   - no `HideForPendingLayout` on layout events while host geometry is unchanged;
   - failure is classified as transient or rejected.
3. Keep existing popup behavior inside `TaskbarOverlayHostRenderer` (same popup ownership, DWM attrs, cover checks, fail-closed behavior).
4. `TaskbarHostRenderer` owns the per-host `TaskbarHostModeState` and switches:
   - `Auto`: embedded attempt; rejected/repeated transient -> overlay for that host; overlay unverified -> hide with status;
   - `Embedded`: never overlay; status explains embedded unavailable;
   - `Overlay`: overlay only.
   - Explorer restart / new host handle creates a new renderer/state and retries embedded.
5. Use bounded coordinator with 250 ms quiet period and 1 s maximum wait.
6. Encode status text for fallback and unsupported embedded using approved Indonesian wording; keep desktop widget available.
7. Build WPF x64/x86 and WPF smoke projects compile-only.

**Commit:** `feat(taskbar): host panel as embedded taskbar child with overlay fallback`

## Task 6: Wire attach/recovery diagnostics

**Files**
- `src/PrayerAutomation.UI/TaskbarWidgetSupport.cs`
- `src/PrayerAutomation.UI/TaskbarCountdownPanel.cs`
- `tests/TaskbarPolicySmoke/Program.cs`

**Steps**
1. Emit rate-limited private diagnostics for `taskbar.host-attach` and `taskbar.recovery` without paths, handles, or usernames.
2. Add/confirm smoke assertions for stable message tokens.
3. Run host smoke tests.

**Commit:** `feat(taskbar): log attach and recovery decisions`

## Task 7: Version, docs, and release notes

**Files**
- `src/PrayerAutomation.UI/PrayerAutomation.UI.csproj` (`<Version>2.9.9</Version>`)
- `docs/CHANGELOG.md`
- `docs/TASKBAR_COMPATIBILITY_ID.md`
- `docs/UI_ACCEPTANCE_ID.md`
- `docs/release-notes/2.9.9.md` (new, if release notes folder is used)

**Steps**
1. Bump version from 2.9.8 to 2.9.9 in the single source csproj.
2. Update reader-facing docs with `human-content` + `humanizer` rules: new setting, embedded behavior, fallback per taskbar, supported tools, explicit `visual=unverified` status for Windows 10/11 manual matrix until tested on real Windows.
3. Do not mark Windows runtime checks as passed; list exact manual steps from the spec.

**Commit:** `docs: record 2.9.9 taskbar embedded host`

## Verification

Run in Debian proot with the `LD_PRELOAD=/tmp/noprio.so` shim:

- Host smoke: `dotnet run --project tests/TaskbarPolicySmoke -c Release` (or build + run DLL with absolute path and require PASS marker).
- Host smoke: `tests/AdditionalReminderSmoke`, other `net10.0` smoke projects that compile shared taskbar files.
- Windows compile-only: WPF project x64/x86 and affected WPF smoke projects.
- `cargo fmt --check`, `cargo clippy -- -D warnings`, `cargo test` host target if affected (not affected expected).
- `env -u LD_PRELOAD git diff --check`.
- Manual Windows matrix remains required and must be reported as not run until a PC test supplies evidence.
