using System;
using System.Collections.Generic;
using System.IO;

namespace PrayerAutomation.UI;

/// <summary>Shared path checks for operations that must not follow a link or junction.</summary>
internal static class LockScreenPathSafetyPolicy
{
    /// <summary>True when the supplied attributes do not identify a reparse point.</summary>
    internal static bool IsReparseFree(FileAttributes attributes) =>
        (attributes & FileAttributes.ReparsePoint) == 0;

    /// <summary>True when no path component is a reparse point.</summary>
    internal static bool IsReparseFreeChain(IEnumerable<FileAttributes> attributes)
    {
        foreach (FileAttributes value in attributes)
            if (!IsReparseFree(value)) return false;
        return true;
    }

    /// <summary>Rejects a path when its leaf or any existing ancestor is a reparse point.</summary>
    internal static void RejectReparseChain(string path)
    {
        string full = Path.GetFullPath(path);
        var attributes = new List<FileAttributes>();
        for (string? current = full; current is not null; current = Path.GetDirectoryName(current))
        {
            try { attributes.Add(File.GetAttributes(current)); }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { }
        }
        if (!IsReparseFreeChain(attributes))
            throw new UnauthorizedAccessException("Path tidak boleh melewati link, junction, atau reparse point.");
    }
}
