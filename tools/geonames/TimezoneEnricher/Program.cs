// Appends or refreshes the timezone_id column in the offline GeoNames TSV files.
//
// Run during release, after the datasets are built and before dotnet publish:
//
//   dotnet run --project tools/geonames/TimezoneEnricher --
//     src/PrayerAutomation.UI/Data/geonames/cities500.tsv.gz
//     src/PrayerAutomation.UI/Data/geonames/indonesia.tsv.gz
//
// The app accepts rows with or without this column, so a local build still works.
// Release builds include the column so major cities resolve without the optional
// GeoTimeZone polygon package.
//
// Options:
//   --check           validate and report without writing
//   --keep-existing   keep an already usable value instead of recomputing it
//   --strict          fail when any row has no usable zone (default: >1% fails)
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using GeoTimeZone;

const int GlobalTimeZoneIndex = 13;              // after elevation_quality
const int IndonesiaTimeZoneIndex = 15;           // after elevation_quality
const int GlobalSchemaV2Columns = 13;            // prefix without timezone_id
const int GlobalWithTimeZoneColumns = 14;
const int IndonesiaSchemaV2Columns = 15;         // prefix without timezone_id
const int IndonesiaWithTimeZoneColumns = 16;

var files = new List<string>();
bool checkOnly = false;
bool keepExisting = false;
bool strict = false;
string? exportData = null;
for (int index = 0; index < args.Length; index++)
{
    string argument = args[index];
    if (argument is "--check" or "--check-only") checkOnly = true;
    else if (argument is "--keep-existing") keepExisting = true;
    else if (argument is "--strict") strict = true;
    else if (argument == "--export-data")
    {
        if (++index >= args.Length) Fail("--export-data membutuhkan path output.");
        exportData = args[index];
    }
    else if (argument.StartsWith('-')) Fail($"Argumen tidak dikenal: {argument}");
    else files.Add(argument);
}

if (exportData is not null)
{
    ExportOfficialData(exportData);
    return 0;
}

if (files.Count == 0)
    Fail("Sebutkan minimal satu berkas .tsv.gz.");

// The same zone repeats for thousands of rows; validate each identifier once.
var usableZones = new HashSet<string>(StringComparer.Ordinal);

int totalRows = 0;
int totalUpdated = 0;
int totalKept = 0;
int totalFailed = 0;
try
{
    foreach (string path in files)
    {
        if (!File.Exists(path)) Fail($"Berkas tidak ditemukan: {path}");
        (int rows, int updated, int kept, int failed) = Enrich(path, checkOnly, keepExisting);
        totalRows += rows;
        totalUpdated += updated;
        totalKept += kept;
        totalFailed += failed;
    }
}
catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
{
    Fail(exception.Message);
}

Console.WriteLine(
    (checkOnly ? "CHECK" : "PASS") +
    $": rows={totalRows} timezoneUpdated={totalUpdated} " +
    $"timezoneKept={totalKept} timezoneFailed={totalFailed}");

// A few unresolvable coastal or polar rows must not block a release; the app
// still falls back to the bundled polygon lookup. More than 1% means the input
// or the lookup is broken.
bool tooManyFailures = totalFailed > 0 && (strict || totalFailed * 100 > totalRows);
if (totalFailed > 0 && !tooManyFailures)
    Console.WriteLine($"WARN: {totalFailed} baris tanpa zona; masih di bawah ambang 1%.");
return tooManyFailures ? 2 : 0;

(int Rows, int Updated, int Kept, int Failed) Enrich(string path, bool checkOnly, bool keepExisting)
{
    string temporary = path + ".timezone.tmp";
    int rows = 0;
    int updated = 0;
    int kept = 0;
    int failed = 0;
    int timeZoneIndex = -1;

    try
    {
        using (var input = new StreamReader(
                   new GZipStream(File.OpenRead(path), CompressionMode.Decompress, leaveOpen: false),
                   new UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
                   detectEncodingFromByteOrderMarks: true))
        using (StreamWriter? output = checkOnly
                   ? null
                   : new StreamWriter(
                       new GZipStream(File.Create(temporary), CompressionLevel.SmallestSize, leaveOpen: false),
                       new UTF8Encoding(encoderShouldEmitUTF8Identifier: false))
                   {
                       NewLine = "\n"
                   })
        {
            string? line;
            while ((line = input.ReadLine()) is not null)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                string[] fields = line.Split('\t');
                if (timeZoneIndex < 0)
                    timeZoneIndex = ResolveTimeZoneIndex(path, fields.Length);

                bool hasTimeZoneField = fields.Length > timeZoneIndex;
                if (!hasTimeZoneField)
                    Array.Resize(ref fields, timeZoneIndex + 1);

                string existing = hasTimeZoneField ? fields[timeZoneIndex].Trim() : string.Empty;
                bool existingUsable = IsUsableTimeZone(existing);
                if (keepExisting && existingUsable)
                {
                    kept++;
                }
                else if (TryResolve(fields, out string timeZoneId))
                {
                    if (!string.Equals(fields[timeZoneIndex], timeZoneId, StringComparison.Ordinal))
                    {
                        fields[timeZoneIndex] = timeZoneId;
                        updated++;
                    }
                }
                else if (existingUsable)
                {
                    // Keep the GeoNames-provided zone when the polygon lookup is
                    // unavailable for this row, instead of erasing usable data.
                    kept++;
                }
                else
                {
                    fields[timeZoneIndex] = string.Empty;
                    failed++;
                }

                rows++;
                output?.WriteLine(string.Join('\t', fields));
            }
        }

        if (rows == 0)
            throw new InvalidDataException($"Dataset kosong: {path}");

        if (!checkOnly)
            File.Move(temporary, path, overwrite: true);
    }
    finally
    {
        if (File.Exists(temporary)) File.Delete(temporary);
    }

    Console.WriteLine(
        (checkOnly ? "CHECK" : "PASS") +
        $": {Path.GetFileName(path)} rows={rows} timezoneUpdated={updated} " +
        $"timezoneKept={kept} timezoneFailed={failed}");
    return (rows, updated, kept, failed);
}

static int ResolveTimeZoneIndex(string path, int columnCount)
{
    // The two datasets share column counts, so the file name decides the layout.
    bool indonesia = Path.GetFileName(path).Contains("indonesia", StringComparison.OrdinalIgnoreCase);
    if (indonesia)
    {
        if (columnCount is IndonesiaSchemaV2Columns or IndonesiaWithTimeZoneColumns)
            return IndonesiaTimeZoneIndex;
        throw new InvalidDataException(
            $"{Path.GetFileName(path)}: jumlah kolom {columnCount} tidak dikenali; " +
            $"diharapkan {IndonesiaSchemaV2Columns}/{IndonesiaWithTimeZoneColumns} untuk dataset Indonesia.");
    }

    if (columnCount is GlobalSchemaV2Columns or GlobalWithTimeZoneColumns)
        return GlobalTimeZoneIndex;
    throw new InvalidDataException(
        $"{Path.GetFileName(path)}: jumlah kolom {columnCount} tidak dikenali; " +
        $"diharapkan {GlobalSchemaV2Columns}/{GlobalWithTimeZoneColumns} untuk dataset global.");
}

bool TryResolve(string[] fields, out string timeZoneId)
{
    timeZoneId = string.Empty;
    if (fields.Length < 5) return false;
    if (!double.TryParse(fields[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude) ||
        !double.TryParse(fields[4], NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude) ||
        !double.IsFinite(latitude) || latitude is < -90 or > 90 ||
        !double.IsFinite(longitude) || longitude is < -180 or > 180)
        return false;

    try
    {
        string candidate = TimeZoneLookup.GetTimeZone(latitude, longitude).Result;
        if (!IsUsableTimeZone(candidate)) return false;
        timeZoneId = candidate;
        return true;
    }
    catch (Exception exception) when (exception is
        ArgumentOutOfRangeException or InvalidOperationException or IOException or
        NotSupportedException or TypeInitializationException)
    {
        return false;
    }
}

bool IsUsableTimeZone(string? timeZoneId)
{
    if (string.IsNullOrWhiteSpace(timeZoneId)) return false;
    string candidate = timeZoneId.Trim();
    if (usableZones.Contains(candidate)) return true;
    if (!CanResolveTimeZone(candidate)) return false;
    usableZones.Add(candidate);
    return true;
}

static bool CanResolveTimeZone(string candidate)
{
    try
    {
        _ = TimeZoneInfo.FindSystemTimeZoneById(candidate);
        return true;
    }
    catch (TimeZoneNotFoundException)
    {
        if (!TimeZoneInfo.TryConvertIanaIdToWindowsId(candidate, out string? windowsId)) return false;
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(windowsId);
            return true;
        }
        catch (Exception exception) when (exception is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return false;
        }
    }
    catch (InvalidTimeZoneException)
    {
        return false;
    }
}

static void ExportOfficialData(string output)
{
    using Stream? source = typeof(TimeZoneLookup).Assembly.GetManifestResourceStream("GeoTimeZone.GeoTimeZoneData.zip");
    if (source is null)
    {
        Fail("Resource GeoTimeZoneData.zip tidak ditemukan pada paket resmi.");
        return;
    }
    using var buffer = new MemoryStream();
    source.CopyTo(buffer);
    byte[] data = buffer.ToArray();
    if (data.Length != 26348089)
        Fail($"Ukuran resource tidak dikenali: {data.Length} byte.");
    string hash = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    if (!string.Equals(hash, "ff2d8a18ecc872656ce853c1499e3cdcdeb671c02ca4f0b5997f3778bf77d88b", StringComparison.Ordinal))
        Fail($"Hash resource tidak dikenali: {hash}");
    string? parent = Path.GetDirectoryName(Path.GetFullPath(output));
    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
    File.WriteAllBytes(output, data);
    Console.WriteLine($"PASS: exported GeoTimeZoneData.zip bytes={data.Length} sha256={hash}");
}

static void Fail(string message)
{
    Console.Error.WriteLine($"ERROR: {message}");
    Environment.Exit(1);
}
