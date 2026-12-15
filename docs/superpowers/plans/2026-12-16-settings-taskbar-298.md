# Settings redesign and taskbar hardening — Ayo Jama'ah 2.9.8

## Goal

Deliver two separately reviewable changes on one local branch:

1. **Fix8** — redesign the Settings page so theme/widget/reminder controls are grouped clearly, and add a compact reminder-preview callout.
2. **Fix9** — harden the taskbar panel against host changes, slow UI Automation, and third-party taskbar replacements; add a user choice for the primary screen or all screens.

Fix8 must be complete before Fix9 begins. Neither change may publish to a remote.

## Approved product decisions

- The first group is **Tema dan widget**, with three equal columns:
  - **Tema warna**
  - **Widget desktop**
  - **Opsi widget**
- The taskbar checkbox moves to **Opsi widget**.
- A separate **Pengingat waktu sholat** group has settings on the left and the callout **Diagnostik popup pengingat** on the right.
- The preview button is **Tampilkan contoh popup**.
- The callout says:
  - `Contoh popup muncul di pojok kanan bawah dan memakai pesan dari form di sebelah kiri. Pengaturan tidak disimpan dan jadwal waktu sholat tidak berubah.`
  - `Saat Windows terkunci, pengingat ditunda. Setelah Anda membuka kunci, popup tampil dengan jam waktu sholat aslinya.`
- User-facing taskbar wording uses **taskbar**, not `bilah tugas`.
- Taskbar screen choice uses **Layar utama** and **Semua layar**, not `monitor`.
- The taskbar checkbox reads **Tampilkan jadwal di taskbar**.
- The default taskbar screen mode is `primary` to preserve existing behavior.
- **Semua layar** places one panel on every Windows taskbar that exists. A screen without a taskbar receives no panel.
- Stock Windows Explorer is the primary supported host.
- Host-preserving third-party modifications are conditional compatibility.
- Full taskbar/shell replacements are unsupported and must fail closed.
- A missing or replaced taskbar must never leave a floating panel at an old location.
- Fix9 covers the primary taskbar and optional secondary taskbars; it does not add an active-monitor-only mode.

## Constraints

- Use TDD for every behavior change: observe RED before production edits, then GREEN.
- Keep event handlers thin and logic in helper classes.
- Preserve existing reminder, widget, settings-save, and taskbar safety behavior.
- Reader-facing text follows the project's natural Indonesian voice.
- Do not modify generated `.g.cs` files.
- Do not commit `bin/`, `obj/`, `target/`, publish output, receipts, or ZIP artifacts.
- Publish output stays outside the repository.
- Do not run `tests/SingleInstanceSmoke`.
- Do not push, tag, create a release, or open a PR.

## Task 1: Lock the approved Settings layout with RED tests

**Files**
- `tests/WidgetLayoutSmoke/WidgetSettingsInteractionSmoke.cs`
- `tests/AdditionalReminderSmoke/Program.cs`

**Steps**
1. Add a real-WPF layout assertion that requires named containers for:
   - `ThemeWidgetGroup`
   - `ThemeWidgetColumns`
   - `ThemeColumn`
   - `DesktopWidgetColumn`
   - `WidgetOptionsColumn`
   - `ReminderSettingsGroup`
   - `ReminderSettingsColumn`
   - `ReminderPreviewCallout`
2. Assert the three theme/widget columns have equal realized widths within 1 DIP and do not clip their controls.
3. Assert each control belongs to the approved column.
4. Assert `TryReminderButton` is inside `ReminderPreviewCallout`, has content `Tampilkan contoh popup`, and the reminder settings are not.
5. Assert the callout contains the two approved explanatory paragraphs and no live status text.
6. Update the reminder smoke expectation from `Coba pengingat` to `Tampilkan contoh popup`.
7. Run the targeted smoke builds/runs and confirm they fail for the missing layout/label, not because of a harness typo.

**Commit**
- `test(ui): lock settings section layout`

## Task 2: Implement the Settings redesign and preview behavior

**Files**
- `src/PrayerAutomation.UI/MainWindow.xaml`
- `src/PrayerAutomation.UI/MainWindow.xaml.cs`
- `tests/WidgetLayoutSmoke/WidgetSettingsInteractionSmoke.cs`

**Steps**
1. Replace the mixed group with `Tema dan widget` and its three approved columns.
2. Move the taskbar checkbox and its explanation to `Opsi widget`.
3. Add `Pengingat waktu sholat` with the approved two-column structure and callout.
4. Rename the checkbox to `Aktifkan pengingat waktu sholat (tanpa suara)`.
5. Rename the preview button to `Tampilkan contoh popup` while keeping `TryReminder_Click` behavior unchanged.
6. Add a real click assertion proving the preview:
   - does not call the isolated save boundary;
   - does not mutate the settings object or saved file;
   - does not mutate schedule state;
   - shows the current form message in the popup;
   - closes the test popup cleanly.
7. Run the targeted smoke tests and confirm GREEN.

**Commit**
- `fix(ui): split reminder and widget settings`

## Task 3: Synchronize Fix8 documentation

**Files**
- `docs/CHANGELOG.md`
- `docs/release-notes/2.9.8.md`
- `docs/UI_ACCEPTANCE_ID.md`
- `docs/VERIFICATION_ID.md` only after verification evidence exists

**Steps**
1. Describe the new groups, columns, callout, and button name from the reader's point of view.
2. Add a manual acceptance row for the two-column reminder group and callout.
3. Keep historical verification records intact; append a new stage for Fix8.
4. Run the documentation/link checks available in the repository.

**Commit**
- `docs(ui): record settings layout update`

## Task 4: Add taskbar policy seams and RED tests

**Files**
- `src/PrayerAutomation.UI/TaskbarPanelPolicy.cs` (new)
- `tests/TaskbarPolicySmoke/TaskbarPolicySmoke.csproj` (new)
- `tests/TaskbarPolicySmoke/Program.cs` (new)

**Steps**
1. Define host candidates and decisions for:
   - primary Explorer host;
   - secondary Explorer hosts;
   - proxy hosts owned by another process;
   - missing/invisible hosts.
2. Define refresh decisions for keeping a valid panel visible, restoring a hidden panel, refreshing placement, and hiding after a confirmed host loss.
3. Define capture decisions for debounce, stale results, timeout, and no parallel capture.
4. Write RED tests for primary-only and all-screen host selection, proxy rejection, geometry retention, stale-result discard, and timeout retention.
5. Run the new smoke and confirm the expected RED failures.

**Commit**
- `test(taskbar): define host and refresh policy`

## Task 5: Add the taskbar screen-mode setting and Settings control

**Files**
- `src/PrayerAutomation.UI/AppSettings.cs`
- `src/PrayerAutomation.UI/MainWindow.xaml`
- `src/PrayerAutomation.UI/MainWindow.xaml.cs`
- `src/PrayerAutomation.UI/App.xaml.cs`
- `tests/TaskbarPolicySmoke/Program.cs`
- relevant existing smoke tests

**Steps**
1. Add `TaskbarWidgetMonitorMode` with JSON key `taskbar_widget_monitor_mode`; normalize missing/invalid values to `primary`.
2. Add `TaskbarWidgetMonitorBox` below **Tampilkan jadwal di taskbar** with:
   - `Tampilkan di:`
   - `Layar utama` (`primary`)
   - `Semua layar` (`all`)
3. Explain the choice with: `Jadwal singkat muncul di taskbar, bar tempat ikon aplikasi berada. Klik untuk melihat jadwal lengkap.`
4. Add the combo tooltip: `Hanya layar yang memakai taskbar yang dapat menampilkan widget.`
5. Persist, copy, populate, reset, and include the value in the unsaved-draft baseline.
6. Extend live taskbar preview to include the monitor mode.
7. Add RED/GREEN tests for defaulting, normalization, save, rollback, and preview wiring.

**Commit**
- `feat(taskbar): choose the screens that show the widget`

## Task 6: Discover Explorer-owned taskbar hosts safely

**Files**
- `src/PrayerAutomation.UI/TaskbarPanelLayout.cs`
- `src/PrayerAutomation.UI/TaskbarPanelPolicy.cs`
- `tests/TaskbarPolicySmoke/Program.cs`

**Steps**
1. Replace `FindWindow("Shell_TrayWnd")` with top-level enumeration.
2. Accept `Shell_TrayWnd` as primary and `Shell_SecondaryTrayWnd` as secondary.
3. Validate class, top-level status, visibility, process owner, rect, DPI, and monitor.
4. Resolve the owner executable and accept only `explorer.exe`.
5. Ignore proxy windows owned by other processes.
6. Select primary hosts for `primary`; primary plus valid secondary hosts for `all`.
7. Add RED/GREEN tests for candidate ranking and rejection.

**Commit**
- `fix(taskbar): validate the explorer taskbar host`

## Task 7: Support one independent panel per taskbar host

**Files**
- `src/PrayerAutomation.UI/TaskbarCountdownPanel.cs`
- `src/PrayerAutomation.UI/TaskbarPanelLayout.cs`
- `src/PrayerAutomation.UI/App.xaml.cs`
- `tests/TaskbarPolicySmoke/Program.cs`

**Steps**
1. Refactor the panel into a manager with one independent renderer/state instance per accepted host.
2. Calculate the schedule/countdown once and update every renderer.
3. Give each host its own placement, geometry, capture generation, and ownership checks.
4. Dispose an instance when its monitor/taskbar disappears; never float it at the old coordinates.
5. Make every panel's click open the same Detail view.
6. Apply `primary`/`all` live preview without requiring restart.
7. Add policy and behavior seams proving host instances are independent.

**Commit**
- `fix(taskbar): support every selected taskbar`

## Task 8: Stabilize layout events and UI Automation capture

**Files**
- `src/PrayerAutomation.UI/TaskbarCountdownPanel.cs`
- `src/PrayerAutomation.UI/TaskbarPanelLayout.cs`
- `src/PrayerAutomation.UI/TaskbarPanelPolicy.cs`
- `tests/TaskbarPolicySmoke/Program.cs`

**Steps**
1. Debounce layout events and ensure only one capture runs at a time.
2. Discard stale results and schedule one fresh capture after the quiet period.
3. Keep the last verified panel visible during a valid transition.
4. Hide only after confirmed host loss or an unverified placement that cannot be shown safely.
5. Make visibility restoration idempotent: no repeated `ShowWindow`/`SetWindowPos` when the visible panel is already valid.
6. Split native occupancy collection from supplemental UI Automation.
7. After a UI Automation timeout, discard its eventual result and continue with native occupancy; never run parallel UIA probes.
8. Add RED/GREEN tests for debounce, stale discard, timeout retention, and repeated-event suppression.

**Commit**
- `fix(taskbar): keep the panel stable during layout changes`

## Task 9: Fail closed for unsupported taskbar hosts and add diagnostics

**Files**
- `src/PrayerAutomation.UI/TaskbarCountdownPanel.cs`
- `src/PrayerAutomation.UI/TaskbarWidgetSupport.cs`
- `src/PrayerAutomation.UI/App.xaml.cs`
- `src/PrayerAutomation.UI/MainWindow.xaml`
- `src/PrayerAutomation.UI/MainWindow.xaml.cs`
- `tests/TaskbarPolicySmoke/Program.cs`

**Steps**
1. Remove the stale-coordinate standalone fallback behavior.
2. Hide the taskbar panel when no valid Explorer host is available.
3. Show a concise status such as: `Widget di taskbar tidak ditampilkan karena taskbar Windows tidak ditemukan. Widget desktop tetap tersedia.`
4. Keep the desktop widget available.
5. Add privacy-safe, rate-limited log events for host selection, layout decisions, capture duration/timeouts, and hide reasons.
6. Keep technical Explorer/process names in logs rather than primary UI text.
7. Add tests for fail-closed behavior and status text.

**Commit**
- `fix(taskbar): fail closed when the taskbar is unsupported`

## Task 10: Document and verify taskbar compatibility

**Files**
- `docs/TASKBAR_COMPATIBILITY_ID.md` (new)
- `docs/README.md`
- `docs/UI_ACCEPTANCE_ID.md`
- `docs/CHANGELOG.md`
- `docs/release-notes/2.9.8.md`
- `docs/VERIFICATION_ID.md` after evidence exists

**Steps**
1. Document the mechanism-based support policy and the `Layar utama` / `Semua layar` behavior.
2. Classify stock Explorer as primary support, host-preserving tools as conditional, and full replacements as unsupported.
3. Document the Windows test matrix and log fields.
4. Add manual acceptance steps for two monitors, taskbar changes, Explorer restart, Show desktop, custom tools, DPI, and unsupported shells.
5. Run the project-appropriate build and smoke matrix, excluding `SingleInstanceSmoke` from execution.
6. Record only commands actually run and their exact status.

**Commit**
- `docs(taskbar): document compatibility boundaries`

## Task 11: Final whole-branch review and verification

1. Review the complete diff from `c3136fa` to HEAD.
2. Run all relevant host smoke tests, Windows-target compile checks, Rust checks, and `git diff --check`.
3. Run one fresh whole-branch reviewer and fix every Critical/Important finding with a RED→GREEN regression test.
4. Build a local portable test package outside the repository with exact Windows test notes.
5. Do not publish remotely.
