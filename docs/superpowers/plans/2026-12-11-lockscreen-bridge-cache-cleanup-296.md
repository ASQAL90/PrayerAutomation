# Lock-Screen Bridge Cache Cleanup (2.9.6) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Make the bridge image (user stream or bundled mosque) disappear from Windows lock-screen cache slots exactly like the prayer image does, on every slot including `LockScreen_Z`, while keeping numbered cache variants visible and cleanable.

**Architecture:** Extend the existing hash-based deferred cleanup instead of adding a new mechanism. `WindowsLockScreenImageBackend.Cleanup` enqueues a second hash (the bridge); the persistent queue is processed on unlock/startup by `WindowsLockScreenHistoryCleanup.DeleteHashes`, which learns to treat a slot as a set of supported images (master, numbered variants, `_notdimmed` variants) and to include `LockScreen_Z`. Quarantine folders get a 7-day prune.

**Tech Stack:** C# 13 / .NET 10 (`net10.0-windows10.0.26100.0`), WPF, xUnit-free console smoke tests under `tests/LockScreenBackendSmoke`, Rust core untouched.

**Spec:** approved behavior in `docs/LOCKSCREEN_LIMITATIONS_ID.md` plus the 2026-12-11 decisions recorded under Background below.

## Background (decisions already made with the user)

Trial of 2.9.5 on Windows showed that after a Spotlight/Slideshow restore the bundled mosque image is re-derived by Windows into `LockScreen_A..G` (and `LockScreen_Z`) and never cleaned, because:

1. `WindowsLockScreenImageBackend.Cleanup` only enqueues `TemporaryImageSha256` (prayer image), never `BridgeImageSha256`.
2. User cache slots on the trial machine contain only `LockScreen___<w>_<h>.jpg` — no `LockScreen.jpg`, no `*_notdimmed.jpg`. `LockScreenCacheAccess.ValidateCacheTarget` rejects that name, `EnumerateSlots` requires `LockScreen.jpg`, so every cleanup path silently skips all slots.
3. The user confirmed on Windows that the locked screen keeps showing the last frame after slot files are deleted; the next lock/unlock shows Spotlight/Slideshow normally. Deleting is therefore safe and is what the user wants.

Decisions:
- Version becomes **2.9.6**.
- Bridge cleanup applies to **both** `BridgeImageSource.EmbeddedBundle` and `NativeStream`.
- Quarantine folders are **pruned automatically** after 7 days.
- Numbered variants are **shown in the history dialog and removed by hash**.
- `LockScreen_Z` is **included** in hash/slot cleanup, but the apply/restore *backup* path is unchanged.
- Mosque image selection stays deterministic (out of scope for this plan).

## Global Constraints

- Do not claim any Windows build, smoke run, or visual result that was not executed. Termux has no `dotnet`; compiling happens in Debian proot, running smoke tests happens on Windows.
- `verification=file-only visual=unverified` stays the honesty boundary: hash/flag success is not proof the LockApp pixels changed.
- No new loose image assets; the 8 mosque JPEGs stay embedded in `AyoJamaah.dll` (untouched by this plan).
- Version number lives only in `<Version>` of `src/PrayerAutomation.UI/PrayerAutomation.UI.csproj`.
- The apply/restore transaction keeps backing up only `LockScreen.jpg` and `*_notdimmed.jpg` (`EnumerateTargets` must not be widened in this plan).
- Cleanup never follows reparse points, never deletes unknown files, and only touches names that pass `LockScreenCacheAccess.ValidateCacheTarget`.
- Follow existing style: `internal`, XML doc comments on new members, Indonesian user-facing strings, English code comments/traces.

## Review Focus

- A slot that only holds `LockScreen___1920_1080.jpg` must appear in the history dialog and be removable by its hash — otherwise the original bug survives.
- A slot with an odd file name (`LockScreen___abc_def.jpg`, `LockScreen___1920.jpg`, nested folder) must be ignored, never deleted.
- An unknown file inside a slot (`notes.txt`, `LockScreen___1920_1080.png`) must survive cleanup.
- `LockScreen_Z` must be cleaned by hash but must not be backed up differently during apply/restore (the transaction scope stays as-is).
- The quarantine prune must not delete a recent quarantine, must not follow a reparse point, and must still run while a recovery journal is pending.

---

### Task 1: Accept numbered cache variants in path validation

**Files:**
- Modify: `src/PrayerAutomation.UI/LockScreenCacheAccess.cs:42-64` (and add two helpers)
- Test: `tests/LockScreenBackendSmoke/LockScreenCacheRepairSmoke.cs:400-417` (`VerifyTargetScope`)

**Interfaces:**
- Produces:
  - `internal static bool LockScreenCacheAccess.IsSupportedImageName(string fileName)`
  - `internal static IReadOnlyList<string> LockScreenCacheAccess.EnumerateSupportedImages(string root, string directory)`
  - `ValidateCacheTarget` keeps its signature and starts accepting `LockScreen___<digits>_<digits>.jpg` and `..._notdimmed.jpg`.

- [ ] **Step 1: Extend the failing test**

In `VerifyTargetScope`, after the existing assertions, add:

```csharp
string numbered = Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___1920_1080.jpg");
LockScreenCacheAccess.ValidateCacheTarget(cacheRoot, numbered);
LockScreenCacheAccess.ValidateCacheTarget(cacheRoot,
    Path.Combine(cacheRoot, "LockScreen_A", "LockScreen___1920_1080_notdimmed.jpg"));
foreach (string bad in new[] { "LockScreen___abc_def.jpg", "LockScreen___1920.jpg",
             "LockScreen___1920_1080.png", "LockScreen___1920_1080_2160.jpg" })
{
    bool refused = false;
    try { LockScreenCacheAccess.ValidateCacheTarget(cacheRoot, Path.Combine(cacheRoot, "LockScreen_A", bad)); }
    catch (UnauthorizedAccessException) { refused = true; }
    Require(refused, "Unsupported derived-image names must be refused: " + bad);
}
```

Expected fail now: `UnauthorizedAccessException` on the numbered variant.

- [ ] **Step 2: Run the test to watch it fail**

Run (Debian proot, compile-only is impossible for a run; on Windows): `dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release`
Expected: FAIL with "Unsupported derived-image names must be refused" or the throw from the numbered `ValidateCacheTarget` call.

- [ ] **Step 3: Implement the name rule and enumeration helper**

In `LockScreenCacheAccess.cs`, replace the name check inside `ValidateCacheTarget` with `IsSupportedImageName(parts[1])` and add:

```csharp
internal static bool IsSupportedImageName(string fileName)
{
    if (fileName.Equals(MainImageFileName, StringComparison.OrdinalIgnoreCase)) return true;
    const string prefix = "LockScreen___";
    const string suffix = ".jpg";
    if (!fileName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
        !fileName.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return false;
    string stem = fileName[prefix.Length..^suffix.Length];
    if (stem.EndsWith("_notdimmed", StringComparison.OrdinalIgnoreCase))
        stem = stem[..^"_notdimmed".Length];
    int separator = stem.IndexOf('_');
    return separator > 0 && separator == stem.LastIndexOf('_') &&
        stem[..separator].All(char.IsAsciiDigit) && stem[(separator + 1)..].All(char.IsAsciiDigit);
}

internal static IReadOnlyList<string> EnumerateSupportedImages(string root, string directory)
```

`EnumerateSupportedImages` adds `LockScreen.jpg` first when it exists, then every `LockScreen*` file whose name passes `IsSupportedImageName`, sorted by file name descending (largest resolution first), validating each with `ValidateCacheTarget`. Add `internal const string MainImageFileName = "LockScreen.jpg";` and `internal const string NotDimmedSuffix = "_notdimmed.jpg";` to the class and use them here; leave the private constants in the two consumers alone.

Add `using System.Collections.Generic;` and `using System.Linq;`.

- [ ] **Step 4: Re-run the test**

Expected: PASS with "PASS: derived-cache path scope rejects outside and unexpected targets."

- [ ] **Step 5: Commit**

```bash
git add src/PrayerAutomation.UI/LockScreenCacheAccess.cs tests/LockScreenBackendSmoke/LockScreenCacheRepairSmoke.cs
git commit -m "fix(lock-screen): accept numbered lock-screen cache variants"
```

---

### Task 2: Treat a history slot as a set of images and include LockScreen_Z

**Files:**
- Modify: `src/PrayerAutomation.UI/LockScreenHistoryCleanup.cs` (whole file)
- Modify: `src/PrayerAutomation.UI/LockScreenHistoryCleanupWindow.xaml.cs:100-118` (`LockScreenHistorySlotViewModel` label), `LockScreenHistoryCleanupWindow.xaml` (subtitle text)
- Test: `tests/LockScreenBackendSmoke/LockScreenHistoryCleanupSmoke.cs`
- Test registration: `tests/LockScreenBackendSmoke/Program.cs:86-88`

**Interfaces:**
- Consumes: `LockScreenCacheAccess.IsSupportedImageName`, `EnumerateSupportedImages` from Task 1.
- Produces:
  - `internal sealed record LockScreenHistoryFile(string Path, string Sha256);`
  - `internal sealed record LockScreenHistorySlot(string SlotName, string MainPath, string Hash, DateTimeOffset CreatedUtc, IReadOnlyList<LockScreenHistoryFile> Files);`
  - `EnumerateSlots`, `DeleteSlots`, `DeleteHashes` keep their signatures and result types.
  - `LockScreenHistoryCleanupResult.RemovedHashes` now lists every queued hash matched inside a removed slot (not just the representative slot hash).
  - The dialog labels `LockScreen_Z` as `Slot Z (cadangan Windows)` and the subtitle warns that deleting it also removes Windows' cached copy.

- [ ] **Step 1: Write the failing tests**

Add to `LockScreenHistoryCleanupSmoke`:

```csharp
internal static void VerifyNumberedVariantOnlySlot(string root)
{
    string directory = Path.Combine(root, "numbered-only");
    string cacheRoot = Path.Combine(directory, "ReadOnly");
    string slot = Path.Combine(cacheRoot, "LockScreen_D");
    Directory.CreateDirectory(slot);
    string variant = Path.Combine(slot, "LockScreen___1920_1080.jpg");
    File.WriteAllText(variant, "mosque-derived");
    File.WriteAllText(Path.Combine(slot, "notes.txt"), "keep-me");
    File.WriteAllText(Path.Combine(slot, "LockScreen___abc_def.jpg"), "keep-me-too");
    var cleanup = new WindowsLockScreenHistoryCleanup(cacheRoot,
        Path.Combine(directory, "quarantine"), new SyntheticCachePermission());

    IReadOnlyList<LockScreenHistorySlot> slots = cleanup.EnumerateSlots(CancellationToken.None);
    string hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(variant)));
    Require(slots.Count == 1 && slots[0].SlotName == "LockScreen_D" &&
            slots[0].MainPath == variant && slots[0].Hash == hash && slots[0].Files.Count == 1,
        "A slot holding only a numbered variant must be enumerated with that variant as its representative.");

    LockScreenHistoryCleanupResult result = cleanup.DeleteHashes([hash], null, false, CancellationToken.None);
    Require(result.RemovedSlots == 1 && result.RemovedHashes.Count == 1 && result.RemovedHashes[0] == hash,
        "The queued numbered-variant hash must be reported as removed.");
    Require(!File.Exists(variant) && File.Exists(Path.Combine(slot, "notes.txt")) &&
            File.Exists(Path.Combine(slot, "LockScreen___abc_def.jpg")),
        "Only supported images in the slot may be deleted.");
}
```

Add a second test `VerifyZSlotIsCleanedByHashAndSelection(string root)` that creates `LockScreen_Z` with `LockScreen.jpg` + `LockScreen___1920_1080.jpg`, asserts `EnumerateSlots` includes `"LockScreen_Z"`, `DeleteHashes` removes both supported files, and a fresh `LockScreen_Z` is removed by `DeleteSlots(["LockScreen_Z"])`.

Register both in `Program.cs` after `VerifyDeleteHashesDoesNotPreserveDynamicSlot`:

```csharp
LockScreenHistoryCleanupSmoke.VerifyNumberedVariantOnlySlot(root);
LockScreenHistoryCleanupSmoke.VerifyZSlotIsCleanedByHashAndSelection(root);
```

Expected fail now: `EnumerateSlots` returns 0 slots (no `LockScreen.jpg`) and `LockScreenHistorySlot` has no `Files` member.

- [ ] **Step 2: Run the test to watch it fail**

Run: `dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release`
Expected: compile error on `slots[0].Files` / FAIL "A slot holding only a numbered variant must be enumerated".

- [ ] **Step 3: Rewrite the cleanup around per-slot file sets**

In `LockScreenHistoryCleanup.cs`:

```csharp
internal sealed record LockScreenHistoryFile(string Path, string Sha256);
internal sealed record LockScreenHistorySlot(string SlotName, string MainPath, string Hash,
    DateTimeOffset CreatedUtc, IReadOnlyList<LockScreenHistoryFile> Files);
```

`EnumerateSlots`:
- drop the `LockScreen_Z` skip;
- for each `LockScreen_*` directory, call `LockScreenCacheAccess.EnumerateSupportedImages(_cacheRoot, directory)`; skip the slot when it returns an empty list;
- `MainPath = files[0]`, `Hash = Sha256 of files[0]`, `CreatedUtc = Directory.GetCreationTimeUtc(directory)`;
- trace `history-cleanup-slot` with `slot=`, `files=<count>`, `hash=<first 8 chars>`;
- keep the existing `history-cleanup-skip` trace on `IOException`/`UnauthorizedAccessException`/`InvalidDataException`.

`DeleteHashes`: stop comparing `slot.Hash`; a slot matches when any `slot.Files` hash is in `wanted`. With `preserveCurrent`, skip the slot when any file hash equals `currentHash`. Add every matched *wanted* hash to `removedHashes`.

`DeleteSlots`: drop the `LockScreen_Z` skip; quarantine then delete via the same file list.

`QuarantineSlot(LockScreenHistorySlot slot)` copies each `slot.Files` entry into `<quarantineRoot>/<slotName>/` after `ValidateCacheTarget`; `DeleteKnownFiles(string directory)` becomes `DeleteSlotFiles(string directory)` implemented with `LockScreenCacheAccess.EnumerateSupportedImages(_cacheRoot, directory)`.

Every `history-cleanup-remove` trace gains `files=<count> hash=<first 8 chars>`.

Then update the dialog: in `LockScreenHistorySlotViewModel`'s constructor, when `slot.SlotName` is `LockScreen_Z`, set `SlotLabel` to `"Slot Z (cadangan Windows)"`; in `LockScreenHistoryCleanupWindow.xaml`, extend the subtitle to `"Pilih gambar yang ingin dihapus. Gambar pengguna tidak ikut dihapus. Slot Z adalah cadangan Windows; slot yang dihapus dicadangkan lebih dulu. Tindakan ini di luar dukungan resmi Microsoft."`

- [ ] **Step 4: Re-run the test**

Expected: PASS for all history-cleanup cases including the two new ones.

- [ ] **Step 5: Commit**

```bash
git add src/PrayerAutomation.UI/LockScreenHistoryCleanup.cs \
  src/PrayerAutomation.UI/LockScreenHistoryCleanupWindow.xaml \
  src/PrayerAutomation.UI/LockScreenHistoryCleanupWindow.xaml.cs \
  tests/LockScreenBackendSmoke/LockScreenHistoryCleanupSmoke.cs tests/LockScreenBackendSmoke/Program.cs
git commit -m "fix(lock-screen): clean numbered variants and LockScreen_Z by hash"
```

---

### Task 3: Apply the same slot rules in cache repair

**Files:**
- Modify: `src/PrayerAutomation.UI/LockScreenCacheRepair.cs:137-181` (`CleanupTemporarySlot`, `DeleteKnownFiles`), `:373-383` (`TryHandleStaleVariant` guard)
- Test: `tests/LockScreenBackendSmoke/LockScreenCacheRepairSmoke.cs:318-331` (Z stale-variant case), `:376-395` (`VerifyTemporarySlotCleanup`)

**Interfaces:**
- Consumes: `LockScreenCacheAccess.EnumerateSupportedImages` (Task 1).
- Produces: no signature changes. `CleanupTemporarySlot` and `TryHandleStaleVariant` simply stop special-casing `LockScreen_Z`.

- [ ] **Step 1: Update the failing tests**

In `VerifyStaleVariantRules`, replace the Z block's assertion and message:

```csharp
Require(!File.Exists(zVariant) && File.ReadAllText(zMain) == "z-original-main",
    "LockScreen_Z must follow the same ownership, hash and generation rules as other slots.");
```

In `VerifyTemporarySlotCleanup`, add a `LockScreen_Z` slot containing a copy of `source` plus a numbered variant `LockScreen___1920_1080.jpg`, and a numbered variant in `LockScreen_B`, then assert all of them are gone while `LockScreen_A` remains:

```csharp
File.Copy(source, Path.Combine(zSlot, "LockScreen.jpg"));
File.WriteAllText(Path.Combine(zSlot, "LockScreen___1920_1080.jpg"), "mosque-derivative");
File.WriteAllText(Path.Combine(appSlot, "LockScreen___1920_1080.jpg"), "mosque-derivative");
```

Expected fail now: Z files still exist because of the two `LockScreen_Z` guards.

- [ ] **Step 2: Run the test to watch it fail**

Run: `dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release`
Expected: FAIL "LockScreen_Z must follow the same ownership, hash and generation rules as other slots."

- [ ] **Step 3: Remove the Z guards and widen file matching**

- Delete the `LockScreen_Z` early return at the top of `TryHandleStaleVariant`.
- Delete the `LockScreen_Z` `continue` in `CleanupTemporarySlot`.
- In `CleanupTemporarySlot`, match when **any** `EnumerateSupportedImages(_cacheRoot, directory)` file hashes to `snapshot.TemporaryImageSha256`, then delete the slot's supported images.
- Reimplement `DeleteKnownFiles(string directory)` with `EnumerateSupportedImages` so numbered variants are deleted too. Keep `DeleteKnownFile` (read-only attribute handling) unchanged.
- Leave `EnumerateTargets`, `Apply`, `Restore`, and `Cleanup` untouched; the transaction backup scope must not widen.

- [ ] **Step 4: Re-run the test**

Expected: PASS for `VerifyStaleVariantRules` and `VerifyTemporarySlotCleanup`.

- [ ] **Step 5: Commit**

```bash
git add src/PrayerAutomation.UI/LockScreenCacheRepair.cs tests/LockScreenBackendSmoke/LockScreenCacheRepairSmoke.cs
git commit -m "fix(lock-screen): include LockScreen_Z in hash-proven cache cleanup"
```

---

### Task 4: Enqueue the bridge hash during dynamic-mode cleanup

**Files:**
- Modify: `src/PrayerAutomation.UI/WindowsLockScreenImageBackend.cs:687-708` (`Cleanup`)
- Test: `tests/LockScreenBackendSmoke/LockScreenBridgeSmoke.cs`
- Test registration: `tests/LockScreenBackendSmoke/Program.cs` inside `LockScreenBridgeSmoke.RunAsync`

**Interfaces:**
- Produces: private `void EnqueueHistoryCleanup(string? hash, string source)` in the backend; `Cleanup` queues up to two hashes for dynamic modes and none for `Picture`.

- [ ] **Step 1: Write the failing tests**

Add `VerifyDynamicCleanupQueuesBridge(string root, LockScreenBridgeSource source)` to `LockScreenBridgeSmoke`:

```csharp
private static void VerifyDynamicCleanupQueuesBridge(string root, LockScreenBridgeSource source)
{
    string directory = NewDirectory(root, "bridge-cleanup-queue-" + source.ToString().ToLowerInvariant());
    string temporary = WriteManaged(directory, LockScreenStatePaths.TemporaryImagePrefix, ".png", [131, 132]);
    string bridge = WriteManaged(directory, LockScreenStatePaths.BridgeImagePrefix, ".jpg", SyntheticJpeg);
    var snapshot = new LockScreenRestoreSnapshot(2, LockScreenBackgroundMode.Spotlight, 0, 1,
        null, null, temporary, Hash(temporary), DateTimeOffset.UtcNow.AddMinutes(5), true,
        RestoreRequested: true, BridgeImagePath: bridge, BridgeImageSha256: Hash(bridge),
        BridgeImageSource: source);
    var native = new IsolatedLockScreenPlatform { ModeFlags = (0, 1), CurrentImagePath = bridge };
    var backend = new WindowsLockScreenImageBackend(directory: directory, native: native);
    backend.Cleanup(snapshot);

    string[] queued = ReadQueue(directory);
    Require(queued.Length == 2 && queued.Contains(Hash(temporary)) && queued.Contains(Hash(bridge)),
        "Dynamic cleanup must queue both the prayer image and the bridge image hash.");
    Require(!File.Exists(bridge) && !File.Exists(temporary),
        "The managed bridge and prayer files are still deleted after queueing.");
}
```

Also add `VerifyVersionOneCleanupQueuesPrayerOnlyAsync(root)` (v1-style snapshot: `Version = 1`, no bridge fields) asserting exactly one queued hash, and `VerifyPictureCleanupQueuesNothingAsync(root)` with `PreviousMode = Picture` asserting `File.Exists(queuePath)` is false.

Add the private helper:

```csharp
private static string[] ReadQueue(string directory)
{
    string path = Path.Combine(directory, "history-cleanup-hashes.json");
    return File.Exists(path) ? JsonSerializer.Deserialize<string[]>(File.ReadAllText(path)) ?? [] : [];
}
```

Add `using System.Text.Json;` to the file, call the two dynamic variants from `RunAsync` (before `VerifyJournalVersionRules`), and add the v1/Picture checks.

Expected fail now: only one queued hash (prayer) for dynamic modes.

- [ ] **Step 2: Run the test to watch it fail**

Run: `dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release`
Expected: FAIL "Dynamic cleanup must queue both the prayer image and the bridge image hash."

- [ ] **Step 3: Implement the second enqueue**

Replace the dynamic branch of `Cleanup` with:

```csharp
else
{
    EnqueueHistoryCleanup(snapshot.TemporaryImageSha256, "prayer");
    if (snapshot.BridgeImageSource is LockScreenBridgeSource.NativeStream or LockScreenBridgeSource.EmbeddedBundle)
        EnqueueHistoryCleanup(snapshot.BridgeImageSha256, snapshot.BridgeImageSource.ToString());
}
```

Add:

```csharp
/// <summary>Queues one application-image hash for deferred lock-screen slot cleanup.</summary>
private void EnqueueHistoryCleanup(string? hash, string source)
```

It returns early unless `hash` is exactly 64 characters and all hex digits, then calls `LockScreenHistoryCleanupQueue.Enqueue(hash, _directory)` inside the existing try/catch and traces `lock-screen.history-cleanup-queue` with `source=<source> hash=<first 8 chars>`. `QueueWasAdded` is not tracked — the queue is a set, so a duplicate enqueue is harmless.

Leave the `Picture` branch as `_cacheRepair?.CleanupTemporarySlot(snapshot)` with no bridge hash.

- [ ] **Step 4: Re-run the test**

Expected: PASS, including "PASS: bridge capture, v2 journaling, restore ordering, and fail-closed cleanup."

- [ ] **Step 5: Commit**

```bash
git add src/PrayerAutomation.UI/WindowsLockScreenImageBackend.cs tests/LockScreenBackendSmoke/LockScreenBridgeSmoke.cs tests/LockScreenBackendSmoke/Program.cs
git commit -m "fix(lock-screen): queue the bridge hash for deferred slot cleanup"
```

---

### Task 5: Prune quarantine folders after 7 days

**Files:**
- Modify: `src/PrayerAutomation.UI/LockScreenHistoryCleanup.cs` (static `PruneQuarantine`), `src/PrayerAutomation.UI/StorageMaintenance.cs:177-211` (`ClearLockScreenImages`), `src/PrayerAutomation.UI/App.xaml.cs:156` (startup call)
- Test: `tests/LockScreenBackendSmoke/LockScreenHistoryCleanupSmoke.cs`

**Interfaces:**
- Produces: `internal static long WindowsLockScreenHistoryCleanup.PruneQuarantine(string lockScreenDirectory, TimeSpan maxAge, DateTime utcNow)` returning bytes freed.
- `StorageMaintenance.ClearLockScreenImages()` returns freed bytes including pruned quarantine and still prunes while a recovery journal is pending.

- [ ] **Step 1: Write the failing test**

```csharp
internal static void VerifyQuarantinePrune(string root)
{
    string lockScreen = Path.Combine(root, "prune");
    string old = Path.Combine(lockScreen, "HistoryQuarantine-old");
    string recent = Path.Combine(lockScreen, "HistoryQuarantine-recent");
    string unrelated = Path.Combine(lockScreen, "KeepMe-old");
    foreach (string directory in new[] { old, recent, unrelated })
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "LockScreen.jpg"), "cached-image");
    }
    DateTime now = new(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc);
    Directory.SetLastWriteTimeUtc(old, now.AddDays(-8));
    Directory.SetLastWriteTimeUtc(unrelated, now.AddDays(-8));
    Directory.SetLastWriteTimeUtc(recent, now.AddDays(-1));

    long freed = WindowsLockScreenHistoryCleanup.PruneQuarantine(lockScreen, TimeSpan.FromDays(7), now);

    Require(freed > 0 && !Directory.Exists(old), "A quarantine older than seven days must be pruned.");
    Require(Directory.Exists(recent) && File.Exists(Path.Combine(recent, "LockScreen.jpg")),
        "A recent quarantine must be kept.");
    Require(Directory.Exists(unrelated), "Folders that are not HistoryQuarantine-* must never be pruned.");
}
```

Register it in `Program.cs` next to the other history-cleanup calls. Expected fail now: `PruneQuarantine` does not exist.

- [ ] **Step 2: Run the test to watch it fail**

Run: `dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release`
Expected: compile error `'WindowsLockScreenHistoryCleanup' does not contain a definition for 'PruneQuarantine'`.

- [ ] **Step 3: Implement prune and wire it up**

- Add `internal const string QuarantinePrefix = "HistoryQuarantine-";` and use it in the constructor's default quarantine path.
- Implement `PruneQuarantine`: enumerate `QuarantinePrefix + "*"` directories, skip reparse points, skip when `LastWriteTimeUtc >= utcNow - maxAge`, sum `StorageMaintenance.GetFolderBytes` is **not** available here — use a local `FolderBytes(DirectoryInfo)` that walks top-level files without following links; delete files with the reparse check then `Delete(recursive: true)`; swallow `IOException`/`UnauthorizedAccessException`/`DirectoryNotFoundException` per folder.
- In `StorageMaintenance.ClearLockScreenImages`, start with `long freed = WindowsLockScreenHistoryCleanup.PruneQuarantine(LockScreenFolder, LockScreenImageAge, DateTime.UtcNow);` then keep the existing pending-recovery guard returning `freed` instead of `0`, and add remaining bytes to `freed`.
- In `App.xaml.cs`, next to `_ = ProcessLockScreenHistoryCleanupAsync();` (line 156), add:

```csharp
_ = Task.Run(() => WindowsLockScreenHistoryCleanup.PruneQuarantine(
    LockScreenStatePaths.DefaultDirectory, TimeSpan.FromDays(7), DateTime.UtcNow));
```

- [ ] **Step 4: Re-run the test**

Run: `dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release`
Expected: PASS "Quarantine prune" case.

- [ ] **Step 5: Commit**

```bash
git add src/PrayerAutomation.UI/LockScreenHistoryCleanup.cs src/PrayerAutomation.UI/StorageMaintenance.cs src/PrayerAutomation.UI/App.xaml.cs tests/LockScreenBackendSmoke/LockScreenHistoryCleanupSmoke.cs tests/LockScreenBackendSmoke/Program.cs
git commit -m "feat(lock-screen): prune lock-screen history quarantine after seven days"
```

---

### Task 6: Bump to 2.9.6 and update documentation

**Files:**
- Modify: `src/PrayerAutomation.UI/PrayerAutomation.UI.csproj:26`
- Modify: `docs/CHANGELOG.md` (new `## v2.9.6` section above `## v2.9.5`)
- Create: `docs/release-notes/2.9.6.md`
- Modify: `docs/VERIFICATION_ID.md` (new "Kandidat 2.9.6" section at the end, same shape as 2.9.5)
- Modify: `docs/LOCKSCREEN_LIMITATIONS_ID.md` (new section describing numbered variants and Z)
- Modify: `docs/UI_ACCEPTANCE_ID.md` (F13 expected result, F11 dialog text)
- Modify: `docs/THIRD_PARTY_NOTICES.md` (title/version line only)
- Modify: `docs/README.md` (link to release notes 2.9.6)

**Interfaces:**
- Produces: `AppBranding.Version` reports `2.9.6`; `installer/build_installer_nsis.py` reads the same single source.

- [ ] **Step 1: Change the version**

`<Version>2.9.5</Version>` → `<Version>2.9.6</Version>`. Do not add the number anywhere else.

- [ ] **Step 2: Write the docs**

`docs/CHANGELOG.md` `## v2.9.6` bullets (Indonesian, matching existing tone):
- Bridge image (stream or bundled mosque) is now cleaned from lock-screen cache slots on the next unlock, the same way the prayer image is; both hashes are queued.
- Cache slots that only contain `LockScreen___<w>_<h>.jpg` are now recognized, shown in the history dialog, and removable by hash; `LockScreen_Z` is included.
- Quarantine folders are pruned after 7 days.
- Unchanged: apply/restore still backs up only `LockScreen.jpg` and `*_notdimmed.jpg`; pixel repaint remains `visual=unverified`; the locked screen keeps the last frame until unlock, then Spotlight/Slideshow appear.
- Portable x64 only; installer, x86, and GitHub release not built.

`docs/release-notes/2.9.6.md`: same content as the changelog section plus the Windows acceptance steps (see Verification below).

`docs/LOCKSCREEN_LIMITATIONS_ID.md`: add "## Pembersihan bridge pada 2.9.6" explaining (a) deletion never makes the locked screen blank — the last frame stays until unlock; (b) slots are matched by SHA-256 of any supported file; (c) `LockScreen_Z` is cleaned by hash only, and is still backed up during apply because that path has a journal; (d) numbered variants are not part of the transaction backup, deliberately.

`docs/VERIFICATION_ID.md`: add `### Kandidat 2.9.6 — verifikasi statis 11 Desember 2026` with what was actually run, and the Windows commands from this plan.

`docs/UI_ACCEPTANCE_ID.md`: F13 expected result now says bridge files and slots are cleaned automatically and `history-cleanup-remove` appears in the log; F11 notes numbered variants and Slot Z appear as cards.

- [ ] **Step 3: Verify the docs mention no unrun evidence**

Run: `grep -rn "2\.9\.6" docs src/PrayerAutomation.UI/PrayerAutomation.UI.csproj | grep -v '/obj/\|/bin/'`
Expected: version only in the csproj; every doc hit is a description with no "lulus/passed" claim for Windows runs.

- [ ] **Step 4: Commit**

```bash
git add docs src/PrayerAutomation.UI/PrayerAutomation.UI.csproj
git commit -m "docs(lock-screen): document 2.9.6 bridge cache cleanup"
```

---

## Verification

### Run here (Termux → Debian proot)

```bash
proot-distro login debian
export PATH=/opt/dotnet:$PATH
cd /data/data/com.termux/files/home/lockscreen-accuracy-290
cargo fmt --check
cargo clippy --workspace --release --locked --target x86_64-pc-windows-gnu -- -D warnings
dotnet build tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release \
  -p:EnableWindowsTargeting=true
dotnet publish src/PrayerAutomation.UI/PrayerAutomation.UI.csproj -c Release \
  -p:Arch=x64 --self-contained true -o ../AyoJamaah-build/portable-x64
```

Compiling proves signatures and nullability only. It does not run any smoke assertion.

### Run on Windows (required before claiming the fix works)

```powershell
dotnet run --project tests/LockScreenBackendSmoke/LockScreenBackendSmoke.csproj -c Release
```

Then the 1-minute trial on a Spotlight profile:

1. Enable the lock-screen image, run **Coba gambar sholat (1 menit)**.
2. Unlock, then lock again (or Switch user) so Windows re-reads the mode.
3. Check `%LOCALAPPDATA%\PrayerAutomation\prayer_automation.log` for `history-cleanup-queue source=EmbeddedBundle|NativeStream` with a bridge hash, then `history-cleanup-remove` with `slot=` and `hash=`.
4. Check `C:\ProgramData\Microsoft\Windows\SystemData\<SID>\ReadOnly\LockScreen_A..G` and `LockScreen_Z`: no file whose hash matches the queued bridge hash remains.
5. Run **Pengaturan → Penyimpanan & diagnostik → Bersihkan riwayat gambar lock screen**: numbered-variant-only slots and Slot Z appear as cards.
6. Lock the screen: Spotlight/Slideshow image appears, not the mosque.

Report exactly which of these were observed. Anything not observed stays "belum diuji" in `docs/VERIFICATION_ID.md`.

### Known risk to confirm on the trial machine

If Windows re-encodes the bridge when deriving a slot, the slot hash will not match the queued bridge hash and no `history-cleanup-remove` line will appear. The numbered-variant support in Task 1–2 is what makes this visible; do not declare success before the log shows a removal.
