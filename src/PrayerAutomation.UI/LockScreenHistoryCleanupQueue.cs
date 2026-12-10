using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace PrayerAutomation.UI;

/// <summary>Persistent hashes of application images that still need deferred history cleanup.</summary>
internal static class LockScreenHistoryCleanupQueue
{
    private static readonly object Sync = new();
    private static string QueuePath => Path.Combine(LockScreenStatePaths.DefaultDirectory, "history-cleanup-hashes.json");

    /// <summary>Adds one application-image hash to the deferred cleanup queue.</summary>
    internal static void Enqueue(string hash)
    {
        if (string.IsNullOrWhiteSpace(hash)) return;
        lock (Sync)
        {
            var hashes = new HashSet<string>(Load(), StringComparer.OrdinalIgnoreCase) { hash };
            Save(hashes);
        }
    }

    /// <summary>Loads queued hashes; a missing or malformed queue is treated as empty.</summary>
    internal static IReadOnlyList<string> Load()
    {
        lock (Sync)
        {
            if (!File.Exists(QueuePath)) return [];
            try { return JsonSerializer.Deserialize<string[]>(File.ReadAllText(QueuePath)) ?? []; }
            catch (JsonException) { return []; }
        }
    }

    /// <summary>Removes successfully deleted hashes from the queue.</summary>
    internal static void Remove(IEnumerable<string> hashes)
    {
        lock (Sync)
        {
            var removed = new HashSet<string>(hashes ?? [], StringComparer.OrdinalIgnoreCase);
            string[] remaining = Load().Where(hash => !removed.Contains(hash)).ToArray();
            if (remaining.Length == 0)
            {
                if (File.Exists(QueuePath)) File.Delete(QueuePath);
                return;
            }
            Save(remaining);
        }
    }

    /// <summary>Writes the queue atomically.</summary>
    private static void Save(IEnumerable<string> hashes)
    {
        Directory.CreateDirectory(LockScreenStatePaths.DefaultDirectory);
        string temporary = QueuePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(hashes));
            File.Move(temporary, QueuePath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
        }
    }
}
