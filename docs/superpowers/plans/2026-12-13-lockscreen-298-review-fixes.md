# Ayo Jama'ah 2.9.8 Lock-Screen Review Fixes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal:** Close the independent-review blockers in the 2.9.8 lock-screen restore, cache, quarantine, and guided-repair flows without weakening the fail-closed guarantees.

**Architecture:** Keep source selection centralized in `LockScreenRestoreSourcePolicy`, keep journal state centralized in `LockScreenImageWorkflow`, and keep repair-window state centralized in a small policy type that distinguishes an active transaction from a blocked recovery. Cache writes require positive content proof; quarantine follows one non-reparse path; UI completion is derived only from verified state.

**Tech Stack:** C# 10/.NET 10 WPF, WinRT, Rust core (unchanged), file-backed smoke projects, Debian proot build environment.

**Spec:** `.superpowers/sdd/lockscreen-298-final/plan.md` and the independent review of `d71dd92..0b411b5` (3 Critical, 7 Important, 4 Minor).

## Global Constraints

- Restore may install only a source positively proven to be user-owned; prayer renders, bundled mosque art, repair derivatives, and unknown Windows cache entries are never restore targets.
- A blocked journal remains visible until the user resolves it; an active transaction is never dropped or silently extended.
- Transient I/O failure remains retryable and must not become permanent `no-verified-source`.
- Cache writes require positive content proof and remain confined to the current-user cache tree.
- Quarantine never traverses or writes through a reparse point; the fixed `HistoryQuarantine` folder remains age/cap controlled.
- Completion banners appear only after state-specific verification; unknown state is not success.
- Managed-device policy is never changed, and LockApp is never restarted on a managed device.
- Version remains `2.9.8` from `PrayerAutomation.UI.csproj` only.
- Windows/WPF/visual claims remain `verification=build-only visual=unverified` until run on Windows.

## Review Focus

- A Windows cache slot containing an old prayer render but no provenance must not become a restore source.
- A blocked journal must survive update, a new trigger, application restart, and explicit mode changes until the user resolves it.
- A temporary antivirus/file-lock/disk error must retry rather than permanently block recovery.
- A changed master timestamp must not authorize writing mosque artwork over a user-image variant.
- A junction named `HistoryQuarantine` must not redirect file moves outside the managed directory.
- Completion text must not claim user ownership, LockApp reload, album readability, or app-artwork absence unless that exact fact was checked.

---

### Task 0: Separate Active and Blocked Recovery

**Files:**
- Create: `src/PrayerAutomation.UI/LockScreenRepairRecoveryPolicy.cs`
- Modify: `src/PrayerAutomation.UI/LockScreenModeRepairWindow.xaml.cs`
- Modify: `src/PrayerAutomation.UI/LockScreenModeRepair.cs`
- Test: `tests/LockScreenRestorePolicySmoke/Program.cs`

**Interfaces:**
- Produces: `LockScreenRepairRecoveryPolicy.Resolve(bool hasPendingRecovery, bool restoreBlocked)` and `AllowsRepairActions(LockScreenRepairRecoveryState)`.

- [x] Add failing policy and source-wiring assertions.
- [x] Verify the mutant fails: forcing every pending journal to `Active` makes the smoke fail.
- [x] Restore production implementation and verify the smoke passes.
- [x] Include this policy in the final build/smoke/reviewer pass.

### Task 1: Restore Provenance and Journal Persistence

**Files:**
- Modify: `src/PrayerAutomation.UI/LockScreenRestoreSourcePolicy.cs`
- Modify: `src/PrayerAutomation.UI/WindowsLockScreenImageBackend.cs`
- Modify: `src/PrayerAutomation.UI/LockScreenImageWorkflow.cs`
- Test: `tests/LockScreenRestorePolicySmoke/Program.cs`
- Test: `tests/LockScreenBackendSmoke/LockScreenBridgeSmoke.cs`

**Interfaces:**
- Consumes: `LockScreenRestoreSourcePolicy.Choose(...)` and `LockScreenRestoreSourceRole`.
- Produces: blocked decisions for unproven Windows fallback/history; update-safe journal transfer; retryable transient restore failures.

- [x] Write a failing policy test proving `WindowsFallback` and `WindowsHistory` produce a blocked decision with no path/hash.
- [x] Run `LockScreenRestorePolicySmoke`; confirm the new assertion fails.
- [x] Remove unproven Windows fallback/history from restore selection; retain only independently corroborated sources.
- [x] Add a backend regression proving an unknown cache image is never passed to a setter.
- [x] Write a failing workflow regression proving `ForceRestoreForUpdateAsync` preserves a blocked journal.
- [x] Preserve `PreviousImageUnverified` beside `PendingVerification` during update transfer; verify blocked reason and backup survive.
- [x] Write a failing workflow regression proving a later trigger does not extend a blocked journal.
- [x] Return `PreviousImageUnverified` unchanged from `BeginOrExtendAsync` when the journal is already blocked.
- [x] Write a failing backend/workflow regression for one transient `IOException` during copy/verification.
- [x] Represent transient I/O as retryable pending verification; reserve `no-verified-source` for the absence of a provable source.
- [x] Run the runnable policy smoke and compile the Windows-target backend smoke.

### Task 2: Content-Proven Cache Writes and Reparse-Safe Quarantine

**Files:**
- Modify: `src/PrayerAutomation.UI/WindowsLockScreenImageBackend.cs`
- Modify: `src/PrayerAutomation.UI/LockScreenCacheRepair.cs`
- Modify: `src/PrayerAutomation.UI/LockScreenHistoryCleanup.cs`
- Test: `tests/LockScreenBackendSmoke/LockScreenBridgeSmoke.cs`
- Test: `tests/LockScreenHistoryDialogSmoke/Program.cs`

**Interfaces:**
- Consumes: mosque image hash, slot master path, cache master timestamps, quarantine root.
- Produces: cache-slot proof only when current master content matches mosque bytes/re-encoded image; quarantine operations that reject reparse ancestors.

- [x] Write a failing cache regression with a changed master timestamp and a different master hash.
- [x] Verify the existing mtime-only proof admits that slot and the regression fails.
- [x] Require positive content proof both when recording a slot and immediately before replacing its variant.
- [x] Verify changed-timestamp/different-content slots stay byte-identical and rotation reports `cache-unproven`.
- [x] Write a failing quarantine regression with a junction root and an outside sentinel.
- [x] Reject reparse points in the quarantine root/target chain before creating or moving anything.
- [x] Verify the cache file remains in place, the outside sentinel remains unchanged, and the junction target is untouched.
- [x] Compile/run the affected smoke tests in the available environment.

### Task 3: Truthful, Responsive Guided Repair

**Files:**
- Modify: `src/PrayerAutomation.UI/LockScreenModeRepair.cs`
- Modify: `src/PrayerAutomation.UI/LockScreenModeRepairWindow.xaml.cs`
- Modify: `src/PrayerAutomation.UI/LockScreenModeRepairWindow.xaml`
- Modify: `src/PrayerAutomation.UI/MainWindow.xaml`
- Test: `tests/LockScreenRestorePolicySmoke/Program.cs`
- Test: `tests/LockScreenHistoryDialogSmoke/Program.cs`

**Interfaces:**
- Consumes: `LockScreenRepairStatus`, `LockScreenRepairSource`, `LockAppProcessStatus`, verified mode/image/asset state.
- Produces: provenance-aware completion, no-op-aware Slideshow completion, policy-aware mutation guards, dispatcher-safe actions, fallback-only Settings link, stable settings layout.

- [x] Write failing source/behavior assertions for application temporary art versus a proven user replacement.
- [x] Centralize source classification so successful user replacements are `User`, known temporary/mosque art is `Application`, and uncertain files are `Unknown`.
- [x] Write failing completion-policy assertions for `Application/User/Unknown × assets 0/>0` and Slideshow `ProcessCount=0`.
- [x] Make Spotlight completion require verified mode, usable assets, and no proven application source.
- [x] Make Slideshow completion require an actual verified process reload; remove the album-readable claim until an album check exists.
- [x] Run synchronous repair actions through `Task.Run` so the dispatcher/timer remain responsive.
- [x] Hide the Windows Settings button by default; show it only after an in-app mode switch is rejected.
- [x] Add a managed-policy guard to LockApp reload and disable mutation actions in the UI.
- [x] Constrain the Pengaturan status area so longer messages cannot increase the row height and shift the repair block.
- [x] Rebuild the UI and compile/run the relevant smoke projects.

### Task 4: Final Verification, Review, and Repackage

**Files:**
- Modify: `docs/CHANGELOG.md`
- Modify: `docs/release-notes/2.9.8.md`
- Modify: `docs/VERIFICATION_ID.md`
- Modify: `docs/UI_ACCEPTANCE_ID.md`
- Modify: `docs/LOCKSCREEN_LIMITATIONS_ID.md`
- Modify: `.superpowers/sdd/plan/progress.md`

**Review-fix follow-up:**
- [x] Require native creative-match evidence before declaring Spotlight repair complete.
- [x] Serialize apply, recovery, cache maintenance, and guided repair with one process-wide operation gate.
- [x] Reject managed derivatives and known application artwork before Picture repair copies or installs a source.
- [x] Keep Windows history/cache fallback out of restore selection and prove the blocked-journal oracle.
- [x] Reject reparse points throughout the quarantine target ancestor chain.
- [x] Require content, master timestamp, and target-byte proof at the cache replacement boundary.
- [x] Drain an in-flight scheduler tick before explicit cancellation or forced update restore closes the journal.

- [x] Run the full UI build and all affected smoke builds.
- [x] Run every smoke executable that can run in the Debian proot host.
- [x] Run `cargo fmt --all --check`, `cargo clippy --workspace --all-targets -- -D warnings`, and `cargo test --workspace --release --locked`.
- [x] Run `git diff --check` and secret/artifact exclusion checks.
- [ ] Dispatch a fresh reviewer over the final range; fix every remaining Critical/Important finding and re-review.
- [ ] Republish self-contained portable x64 into an output outside the repository, prune it, and verify the receipt.
- [ ] Replace the test ZIP and notes in `/sdcard/Download`; record size, file count, SHA-256, and version evidence.
- [ ] Update verification documents with build-only/visual-unverified status and exact Windows commands.
