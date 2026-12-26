using System.Globalization;
using System.IO;

/// <summary>Parsed command-line options for the taskbar visual smoke harness.</summary>
internal sealed record SmokeOptions(
    string OutputDirectory,
    string? Mode,
    string? Monitor,
    bool IncludeExplorerRestart,
    bool NoOpen,
    bool NoPause,
    bool Occupancy = false,
    int OccupancySeconds = 60,
    bool StartAllBack = false,
    int StartAllBackSeconds = 120)
{
    /// <summary>Gets whether the harness runs a read-only observation mode without input or browser launch.</summary>
    internal bool ReadOnlyMode => Occupancy || StartAllBack;

    /// <summary>Parses harness arguments and rejects unknown or incomplete flags.</summary>
    /// <param name="args">Raw command-line arguments.</param>
    /// <param name="now">Timestamp used to name the default output folder.</param>
    /// <returns>The validated options.</returns>
    internal static SmokeOptions Parse(string[] args, DateTime now)
    {
        string? output = null;
        string? mode = null;
        string? monitor = null;
        bool includeExplorerRestart = false;
        bool noOpen = false;
        bool noPause = false;
        bool occupancy = false;
        bool startAllBack = false;
        bool secondsSpecified = false;
        int secondsValue = 60;

        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            switch (argument.ToLowerInvariant())
            {
                case "--out":
                    output = RequireValue(args, ref index, argument);
                    if (string.IsNullOrWhiteSpace(output))
                        throw new ArgumentException("Nilai --out tidak boleh kosong.");
                    break;
                case "--mode":
                    mode = RequireValue(args, ref index, argument).ToLowerInvariant();
                    if (mode is not ("auto" or "embedded" or "overlay"))
                        throw new ArgumentException("Nilai --mode harus auto, embedded, atau overlay.");
                    break;
                case "--monitor":
                    monitor = RequireValue(args, ref index, argument).ToLowerInvariant();
                    if (monitor is not ("primary" or "all"))
                        throw new ArgumentException("Nilai --monitor harus primary atau all.");
                    break;
                case "--include-explorer-restart":
                    includeExplorerRestart = true;
                    break;
                case "--no-open":
                    noOpen = true;
                    break;
                case "--no-pause":
                    noPause = true;
                    break;
                case "--occupancy":
                    occupancy = true;
                    break;
                case "--startallback":
                    startAllBack = true;
                    break;
                case "--seconds":
                    secondsSpecified = true;
                    if (!int.TryParse(RequireValue(args, ref index, argument), out secondsValue) ||
                        secondsValue is < 5 or > 300)
                        throw new ArgumentException("Nilai --seconds harus bilangan 5 sampai 300.");
                    break;
                default:
                    throw new ArgumentException($"Argumen tidak dikenal: {argument}");
            }
        }

        if (occupancy && startAllBack)
            throw new ArgumentException("Pilih salah satu: --occupancy atau --startallback.");
        if (secondsSpecified && !occupancy && !startAllBack)
            throw new ArgumentException("Argumen --seconds hanya berlaku bersama --occupancy atau --startallback.");
        int occupancySeconds = occupancy && secondsSpecified ? secondsValue : 60;
        int startAllBackSeconds = startAllBack && secondsSpecified ? secondsValue : 120;
        output ??= string.Create(CultureInfo.InvariantCulture, $"hasil-uji-taskbar-{now:yyyyMMdd-HHmmss}");
        return new SmokeOptions(Path.GetFullPath(output), mode, monitor, includeExplorerRestart, noOpen, noPause,
            occupancy, occupancySeconds, startAllBack, startAllBackSeconds);
    }

    private static string RequireValue(string[] args, ref int index, string flag)
    {
        if (index + 1 >= args.Length)
            throw new ArgumentException($"Argumen {flag} memerlukan nilai.");
        index++;
        return args[index];
    }
}
