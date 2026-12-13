using System;
using System.Linq;
using System.Text.RegularExpressions;

namespace PrayerAutomation.UI;

/// <summary>
/// Extracts lock-screen transaction evidence from the application log for diagnostic
/// sharing. It is deliberately independent from WPF and Windows APIs so the evidence
/// contract can be tested on any platform.
/// </summary>
internal static partial class LockScreenDiagnosticFilter
{
    /// <summary>Keeps only lock-screen transaction lines, newest last.</summary>
    /// <param name="logText">Raw log text.</param>
    /// <param name="maxLines">Maximum number of matching lines to keep.</param>
    /// <returns>The filtered excerpt, or a short Indonesian placeholder when empty.</returns>
    internal static string Filter(string logText, int maxLines)
    {
        if (string.IsNullOrWhiteSpace(logText)) return "(belum ada log)";
        string[] lines = logText.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(line => TransactionPattern().IsMatch(line))
            .ToArray();
        if (lines.Length == 0) return "(tidak ada peristiwa transaksi layar kunci)";
        return string.Join(Environment.NewLine, lines.TakeLast(Math.Max(0, maxLines)));
    }

    [GeneratedRegex(@"lock-screen|snapshot|restore|apply|bridge|mosque|mode-repair|history-cleanup-(enumerate|skip|remove|quarantine|move)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TransactionPattern();
}
