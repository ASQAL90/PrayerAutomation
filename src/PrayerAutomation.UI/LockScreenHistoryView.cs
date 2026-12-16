using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace PrayerAutomation.UI;

/// <summary>Which part of the Windows lock-screen cache a cell belongs to.</summary>
internal enum LockScreenHistoryGroup
{
    /// <summary>The rotating history ring Windows fills with recent pictures (A to G).</summary>
    History,
    /// <summary>The image Windows currently uses (O).</summary>
    Active,
    /// <summary>The image installed by a device policy (P).</summary>
    Policy,
    /// <summary>The image used on the PIN page (Z).</summary>
    Secure
}

/// <summary>One fixed cell in the ten-cell lock-screen history dialog.</summary>
internal sealed record LockScreenHistoryCell(
    string SlotName,
    string Letter,
    LockScreenHistoryGroup Group,
    LockScreenHistorySlot? Slot,
    bool CanDelete,
    string StatusText,
    string DetailText,
    string? UnavailableReason,
    bool IsActive = false)
{
    /// <summary>True when Windows has no supported image in this cell.</summary>
    internal bool IsEmpty => Slot is null;

    /// <summary>Short badge for the displayed image or a special Windows role.</summary>
    internal string BadgeText => IsActive ? "Aktif" : Group switch
    {
        LockScreenHistoryGroup.Policy => "Dari kebijakan",
        LockScreenHistoryGroup.Secure => "Layar PIN",
        _ => string.Empty
    };
}

/// <summary>
/// Fixed ten-cell view of the Windows lock-screen cache: A to G, O, P and Z.
/// The layout follows what the Windows binaries do, not an assumed letter order.
/// </summary>
internal sealed record LockScreenHistoryView(
    IReadOnlyList<LockScreenHistoryCell> History,
    LockScreenHistoryCell Active,
    LockScreenHistoryCell Policy,
    LockScreenHistoryCell Secure,
    IReadOnlyList<string> UnknownSlots,
    bool ManagedByPolicy,
    string? PolicySource,
    string StatusMessage)
{
    private const string HistoryLetters = "ABCDEFG";

    /// <summary>True when Windows exposed the displayed image, so the active badge is trustworthy.</summary>
    internal bool ActiveImageKnown { get; init; }

    /// <summary>All ten fixed cells in display order.</summary>
    internal IEnumerable<LockScreenHistoryCell> All =>
        History.Concat([Active, Policy, Secure]);

    /// <summary>True when none of the ten cells holds a supported image.</summary>
    internal bool IsEmpty => All.All(cell => cell.IsEmpty);

    /// <summary>Builds the fixed view from the current user's slots plus the policy slot.</summary>
    /// <param name="slots">Slots read from the current user's cache tree.</param>
    /// <param name="policySlot">Slot read from the Local System policy tree, or null.</param>
    /// <param name="policyUnavailableReason">Why the policy slot could not be read, or null.</param>
    /// <param name="managedByPolicy">Whether a device policy currently owns the lock screen.</param>
    /// <param name="policySource">Policy location reported by the policy inspector.</param>
    /// <param name="statusMessage">One-line state shown above the cells.</param>
    internal static LockScreenHistoryView Build(IReadOnlyList<LockScreenHistorySlot> slots,
        LockScreenHistorySlot? policySlot, string? policyUnavailableReason,
        bool managedByPolicy, string? policySource, string statusMessage = "") =>
        BuildWithActive(slots, policySlot, policyUnavailableReason, managedByPolicy, policySource, statusMessage, null);

    /// <summary>Builds the fixed view and marks the history slot Windows is displaying now.</summary>
    /// <param name="activeHashes">Rendered and source hashes of the image Windows exposes, or null.</param>
    internal static LockScreenHistoryView BuildWithActive(IReadOnlyList<LockScreenHistorySlot> slots,
        LockScreenHistorySlot? policySlot, string? policyUnavailableReason,
        bool managedByPolicy, string? policySource, string statusMessage,
        IReadOnlyList<string>? activeHashes)
    {
        ArgumentNullException.ThrowIfNull(slots);
        var byName = new Dictionary<string, LockScreenHistorySlot>(StringComparer.OrdinalIgnoreCase);
        foreach (LockScreenHistorySlot slot in slots) byName[slot.SlotName] = slot;

        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var history = new List<LockScreenHistoryCell>(HistoryLetters.Length);
        foreach (char letter in HistoryLetters)
        {
            string slotName = "LockScreen_" + letter;
            known.Add(slotName);
            history.Add(Make(slotName, letter.ToString(), LockScreenHistoryGroup.History, true, byName));
        }
        MarkActive(history, activeHashes);

        string activeName = "LockScreen_O";
        string secureName = "LockScreen_Z";
        known.Add(activeName);
        known.Add(secureName);
        known.Add("LockScreen_P");

        LockScreenHistoryCell active = Make(activeName, "O", LockScreenHistoryGroup.Active, true, byName);
        LockScreenHistoryCell secure = Make(secureName, "Z", LockScreenHistoryGroup.Secure, true, byName);
        LockScreenHistoryCell policy = policySlot is not null
            ? Cell(policySlot, "P", LockScreenHistoryGroup.Policy, canDelete: false)
            : new LockScreenHistoryCell("LockScreen_P", "P", LockScreenHistoryGroup.Policy, null, false,
                policyUnavailableReason is null ? "Kosong" : "Tidak dapat dibaca",
                policyUnavailableReason ?? "Tidak ada gambar kebijakan.",
                policyUnavailableReason);

        string[] unknown = slots
            .Where(slot => !known.Contains(slot.SlotName))
            .OrderBy(slot => slot.SlotName, StringComparer.OrdinalIgnoreCase)
            .Select(slot => slot.SlotName)
            .ToArray();

        return new LockScreenHistoryView(history, active, policy, secure, unknown, managedByPolicy, policySource,
            statusMessage)
        {
            ActiveImageKnown = activeHashes is { Count: > 0 }
        };
    }

    /// <summary>Marks the newest history slot whose content is the image Windows is showing.</summary>
    /// <param name="history">Cells in A-G order; matching entries are replaced in place.</param>
    /// <param name="activeHashes">Rendered and source hashes, or null when Windows could not expose them.</param>
    private static void MarkActive(List<LockScreenHistoryCell> history, IReadOnlyList<string>? activeHashes)
    {
        if (activeHashes is null || activeHashes.Count == 0) return;
        int[] matches = history
            .Select((cell, index) => (cell, index))
            .Where(entry => entry.cell.Slot is { } slot && slot.Files.Any(file =>
                activeHashes.Any(hash => string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))))
            .Select(entry => entry.index)
            .ToArray();
        if (matches.Length == 0) return;
        int newest = matches
            .OrderByDescending(index => history[index].Slot!.Files.Max(file => file.LastWriteUtc))
            .ThenBy(index => index)
            .First();
        history[newest] = history[newest] with { IsActive = true };
    }

    private static LockScreenHistoryCell Make(string slotName, string letter, LockScreenHistoryGroup group,
        bool canDelete, IReadOnlyDictionary<string, LockScreenHistorySlot> byName) =>
        byName.TryGetValue(slotName, out LockScreenHistorySlot? slot)
            ? Cell(slot, letter, group, canDelete)
            : new LockScreenHistoryCell(slotName, letter, group, null, false, "Kosong",
                "Belum ada gambar di slot ini.", null);

    private static LockScreenHistoryCell Cell(LockScreenHistorySlot slot, string letter,
        LockScreenHistoryGroup group, bool canDelete)
    {
        long bytes = 0;
        foreach (LockScreenHistoryFile file in slot.Files)
        {
            try { bytes += new FileInfo(file.Path).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }

        string status = slot.Files.Count + " berkas · " + FormatBytes(bytes);
        string detail = string.Join(Environment.NewLine, slot.Files.Select(file =>
        {
            long length = 0;
            try { length = new FileInfo(file.Path).Length; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            return Path.GetFileName(file.Path) + " · " + FormatBytes(length);
        }));
        return new LockScreenHistoryCell(slot.SlotName, letter, group, slot, canDelete, status, detail, null);
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024 * 1024)
            return (bytes / (1024d * 1024 * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " GB";
        if (bytes >= 1024L * 1024)
            return (bytes / (1024d * 1024)).ToString("0.0", CultureInfo.InvariantCulture) + " MB";
        if (bytes >= 1024) return (bytes / 1024d).ToString("0", CultureInfo.InvariantCulture) + " KB";
        return bytes.ToString(CultureInfo.InvariantCulture) + " B";
    }
}
