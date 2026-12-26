using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;

/// <summary>Result status of one harness check.</summary>
internal enum CheckStatus
{
    Pass,
    Fail,
    NeedsReview,
    Skipped
}

/// <summary>One reported check result, optionally linked to a screenshot.</summary>
internal sealed record CheckEntry(
    string Scenario,
    string Name,
    CheckStatus Status,
    string Detail,
    string? Screenshot = null);

/// <summary>Collects environment facts and checks, then writes the JSON and HTML report.</summary>
internal sealed class SmokeReport
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly List<string> _environment = [];
    private readonly List<CheckEntry> _checks = [];

    /// <summary>Initializes an empty report for the given output folder.</summary>
    /// <param name="outputDirectory">Folder that receives the report and screenshots.</param>
    internal SmokeReport(string outputDirectory)
    {
        OutputDirectory = outputDirectory;
    }

    /// <summary>Gets the folder that receives the report and screenshots.</summary>
    internal string OutputDirectory { get; }

    /// <summary>Gets whether the environment lacked a usable Explorer taskbar.</summary>
    internal bool EnvironmentUnsupported { get; set; }

    /// <summary>Gets collected checks in execution order.</summary>
    internal IReadOnlyList<CheckEntry> Checks => _checks;

    /// <summary>Gets collected environment lines.</summary>
    internal IReadOnlyList<string> EnvironmentLines => _environment;

    /// <summary>Gets the path of the generated HTML report.</summary>
    internal string HtmlPath => Path.Combine(OutputDirectory, "laporan.html");

    /// <summary>Gets the path of the generated JSON report.</summary>
    internal string JsonPath => Path.Combine(OutputDirectory, "laporan.json");

    /// <summary>Gets the process exit code implied by the report state.</summary>
    internal int ExitCode => EnvironmentUnsupported ? 3 : _checks.Any(check => check.Status == CheckStatus.Fail) ? 2 : 0;

    /// <summary>Appends one environment fact line.</summary>
    /// <param name="line">Fact line without user profile paths.</param>
    internal void AddEnvironment(string line) => _environment.Add(line);

    /// <summary>Appends one check result.</summary>
    /// <param name="entry">Check result to append.</param>
    internal void Add(CheckEntry entry) => _checks.Add(entry);

    /// <summary>Creates the output folders and writes the JSON and HTML report files.</summary>
    internal void Write()
    {
        Directory.CreateDirectory(OutputDirectory);
        Directory.CreateDirectory(Path.Combine(OutputDirectory, "screenshot"));

        var summary = new
        {
            pass = _checks.Count(check => check.Status == CheckStatus.Pass),
            fail = _checks.Count(check => check.Status == CheckStatus.Fail),
            needsReview = _checks.Count(check => check.Status == CheckStatus.NeedsReview),
            skipped = _checks.Count(check => check.Status == CheckStatus.Skipped)
        };
        var document = new
        {
            generatedAt = DateTimeOffset.Now.ToString("O"),
            environmentUnsupported = EnvironmentUnsupported,
            exitCode = ExitCode,
            summary,
            environment = _environment,
            checks = _checks.Select(check => new
            {
                scenario = check.Scenario,
                name = check.Name,
                status = StatusToken(check.Status),
                detail = check.Detail,
                screenshot = check.Screenshot
            })
        };
        File.WriteAllText(JsonPath, JsonSerializer.Serialize(document, JsonOptions), new UTF8Encoding(false));
        File.WriteAllText(HtmlPath, BuildHtml(summary), new UTF8Encoding(false));
    }

    private static string StatusToken(CheckStatus status) => status switch
    {
        CheckStatus.Pass => "pass",
        CheckStatus.Fail => "fail",
        CheckStatus.NeedsReview => "needs-review",
        _ => "skipped"
    };

    private static string StatusLabel(CheckStatus status) => status switch
    {
        CheckStatus.Pass => "Lulus",
        CheckStatus.Fail => "Gagal",
        CheckStatus.NeedsReview => "Perlu dilihat",
        _ => "Dilewati"
    };

    private static string StatusClass(CheckStatus status) => status switch
    {
        CheckStatus.Pass => "pass",
        CheckStatus.Fail => "fail",
        CheckStatus.NeedsReview => "review",
        _ => "skip"
    };

    private string BuildHtml(object summary)
    {
        var builder = new StringBuilder();
        builder.AppendLine("<!DOCTYPE html>");
        builder.AppendLine("<html lang=\"id\"><head><meta charset=\"utf-8\">");
        builder.AppendLine("<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">");
        builder.AppendLine("<title>Laporan Uji Taskbar</title>");
        builder.AppendLine("<style>");
        builder.AppendLine("body{font-family:Segoe UI,Arial,sans-serif;margin:24px;color:#1b1f24;background:#f6f8fa;}");
        builder.AppendLine("h1{font-size:1.5rem;} h2{font-size:1.15rem;margin-top:28px;}");
        builder.AppendLine("table{border-collapse:collapse;width:100%;background:#fff;}");
        builder.AppendLine("th,td{border:1px solid #d0d7de;padding:8px 10px;text-align:left;vertical-align:top;}");
        builder.AppendLine("th{background:#eef2f6;}");
        builder.AppendLine(".badge{display:inline-block;padding:2px 8px;border-radius:10px;font-size:.85rem;white-space:nowrap;}");
        builder.AppendLine(".pass{background:#dafbe1;color:#116329;} .fail{background:#ffebe9;color:#a40e26;}");
        builder.AppendLine(".review{background:#fff8c5;color:#7d4e00;} .skip{background:#eaeef2;color:#57606a;}");
        builder.AppendLine(".shot{max-width:100%;border:1px solid #d0d7de;margin-top:8px;}");
        builder.AppendLine("pre{background:#fff;border:1px solid #d0d7de;padding:12px;white-space:pre-wrap;}");
        builder.AppendLine("</style></head><body>");
        builder.AppendLine("<h1>Laporan Uji Taskbar</h1>");
        builder.AppendLine($"<p>Dibuat: {WebUtility.HtmlEncode(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz"))}</p>");
        builder.AppendLine("<h2>Lingkungan</h2><pre>");
        foreach (string line in _environment)
            builder.AppendLine(WebUtility.HtmlEncode(line));
        builder.AppendLine("</pre>");

        builder.AppendLine("<h2>Ringkasan</h2><p>");
        foreach (var (status, value) in new[]
        {
            (CheckStatus.Pass, Count(CheckStatus.Pass)),
            (CheckStatus.Fail, Count(CheckStatus.Fail)),
            (CheckStatus.NeedsReview, Count(CheckStatus.NeedsReview)),
            (CheckStatus.Skipped, Count(CheckStatus.Skipped))
        })
        {
            builder.Append($"<span class=\"badge {StatusClass(status)}\">{StatusLabel(status)}: {value}</span> ");
        }
        builder.AppendLine("</p>");

        builder.AppendLine("<h2>Pemeriksaan</h2>");
        builder.AppendLine("<table><thead><tr><th>Skenario</th><th>Pemeriksaan</th><th>Status</th><th>Detail</th></tr></thead><tbody>");
        foreach (CheckEntry check in _checks)
        {
            builder.AppendLine("<tr>");
            builder.AppendLine($"<td>{WebUtility.HtmlEncode(check.Scenario)}</td>");
            builder.AppendLine($"<td>{WebUtility.HtmlEncode(check.Name)}</td>");
            builder.AppendLine($"<td><span class=\"badge {StatusClass(check.Status)}\">{StatusLabel(check.Status)}</span></td>");
            builder.Append($"<td>{WebUtility.HtmlEncode(check.Detail)}");
            if (!string.IsNullOrWhiteSpace(check.Screenshot))
            {
                string encoded = WebUtility.HtmlEncode(check.Screenshot);
                builder.Append($"<br><img class=\"shot\" src=\"{encoded}\" alt=\"{encoded}\">");
            }
            builder.AppendLine("</td></tr>");
        }
        builder.AppendLine("</tbody></table>");
        builder.AppendLine("</body></html>");
        return builder.ToString();
    }

    private int Count(CheckStatus status) => _checks.Count(check => check.Status == status);
}
