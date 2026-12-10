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
    private static string QueuePath(string? directory) => Path.Combine(
        directory ?? LockScreenStatePaths.DefaultDirectory, "history-cleanup-hashes.json");

    /// <summary>Adds one application-image hash to the deferred cleanup queue.</summary>
    /// <param name="hash">Uppercase SHA-256 of the temporary image.</param>
    /// <param name="directory">Optional queue directory; tests pass their scratch directory.</param>
    internal static void Enqueue(string hash, string? directory = null)
    {
        if (string.IsNullOrWhiteSpace(hash)) return;
        lock (Sync)
        {
            var hashes = new HashSet<string>(LoadFrom(directory), StringComparer.OrdinalIgnoreCase) { hash };
            Save(hashes, directory);
        }
    }

    /// <summary>Loads queued hashes; a missing or malformed queue is treated as empty.</summary>
    internal static IReadOnlyList<string> Load() => LoadFrom(null);

    /// <summary>Loads queued hashes from one queue directory.</summary>
    /// <param name="directory">Queue directory, or null for the default profile directory.</param>
    /// <returns>The queued hashes.</returns>
    private static IReadOnlyList<string> LoadFrom(string? directory)
    {
        lock (Sync)
        {
            string queuePath = QueuePath(directory);
            if (!File.Exists(queuePath)) return [];
            try { return JsonSerializer.Deserialize<string[]>(File.ReadAllText(queuePath)) ?? []; }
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
            string queuePath = QueuePath(null);
            if (remaining.Length == 0)
            {
                if (File.Exists(queuePath)) File.Delete(queuePath);
                return;
            }
            Save(remaining);
        }
    }

    /// <summary>Writes the queue atomically.</summary>
    /// <param name="hashes">Hashes to persist.</param>
    /// <param name="directory">Queue directory, or null for the default profile directory.</param>
    private static void Save(IEnumerable<string> hashes, string? directory = null)
    {
        Directory.CreateDirectory(directory ?? LockScreenStatePaths.DefaultDirectory);
        string queuePath = QueuePath(directory);
        string temporary = queuePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(hashes));
            File.Move(temporary, queuePath, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
        }
    }
}
