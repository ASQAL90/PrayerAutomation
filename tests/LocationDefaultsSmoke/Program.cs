using PrayerAutomation.UI;

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidOperationException(message);
}

// Every supported method is reachable from the shared catalog.
Require(LocationDefaults.Methods.Count == 8, "the shared catalog must expose all eight supported methods");
Require(LocationDefaults.Methods.Select(m => m.Id).Distinct().Count() == 8, "method IDs must be unique");

CalculationMethod For(string? country, string zone, int current = 20) =>
    LocationDefaults.ResolveAutoCalculationMethod(country, zone, current);

Require(For("ID", "Asia/Jakarta").Id == 20, "Indonesia defaults to Kemenag 20");
Require(For("ID", "Asia/Makassar").Id == 20, "eastern Indonesia still defaults to Kemenag 20");
Require(For("ID", "Asia/Jakarta", 99).Id == 99, "an explicit Muhammadiyah choice is preserved in Indonesia");
Require(For("MY", "Asia/Kuala_Lumpur").Id == 17, "Malaysia defaults to JAKIM 17");
Require(For("SG", "Asia/Singapore").Id == 11, "Singapore defaults to MUIS 11");
Require(For("SA", "Asia/Riyadh").Id == 4, "Saudi Arabia defaults to Umm al-Qura 4");
Require(For("TR", "Europe/Istanbul").Id == 13, "Turkey defaults to Diyanet 13");
Require(For("US", "America/New_York").Id == 2, "the United States defaults to ISNA 2");
Require(For("CA", "America/Toronto").Id == 2, "Canada defaults to ISNA 2");
Require(For(null, "Asia/Kuala_Lumpur").Id == 17, "the time-zone fallback still recognises Malaysia");
Require(For("ZZ", "Europe/London").Id == 3, "unknown regions use Muslim World League 3");

Require(LocationDefaults.TryGetUsableTimeZoneId("Asia/Jakarta", out string normalizedJakarta) &&
        normalizedJakarta == "Asia/Jakarta",
    "a valid dataset timezone_id must be accepted");
Require(!LocationDefaults.TryGetUsableTimeZoneId("Not/AZone", out _),
    "an unknown dataset timezone_id must be rejected");
Require(!LocationDefaults.TryGetUsableTimeZoneId(" ", out _),
    "a blank dataset timezone_id must be rejected");

string fixture = Path.Combine(Path.GetTempPath(), "location-defaults-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(fixture);
GeoTimeZoneDataService.SetDataDirectoryForTests(fixture);
try
{
    // Code-only GeoTimeZone must not start an embedded lookup when the pack is absent.
    string jakarta = LocationDefaults.ResolveTimeZoneForCoordinates(-6.21462, 106.84513, "Asia/Jakarta");
    Require(jakarta == "Asia/Jakarta", "without the polygon pack, the usable dataset zone must be returned");
    string fallback = LocationDefaults.ResolveTimeZoneForCoordinates(-6.21462, 106.84513, "America/New_York");
    Require(fallback == "America/New_York", "without the polygon pack, the supplied fallback must not be overwritten");
    bool unavailable = false;
    try { LocationDefaults.ResolveTimeZoneForCoordinates(-6.21462, 106.84513); }
    catch (GeoTimeZoneDataUnavailableException) { unavailable = true; }
    Require(unavailable && !GeoTimeZoneDataService.IsInitialized,
        "a no-pack coordinate lookup must fail locally without starting GeoTimeZone initialization");

    string? data = Environment.GetEnvironmentVariable("GEOTIMEZONE_TEST_DATA");
    if (!string.IsNullOrWhiteSpace(data) && File.Exists(data))
    {
        File.Copy(data, Path.Combine(fixture, GeoTimeZoneDataService.DataFileName), overwrite: true);
        Require(GeoTimeZoneDataService.TryInitializeFromDirectory(fixture),
            "the verified official polygon archive must initialize from the optional pack");
        string polygon = LocationDefaults.ResolveTimeZoneForCoordinates(-6.21462, 106.84513, "America/New_York");
        Require(polygon.StartsWith("Asia/", StringComparison.Ordinal),
            "a successful external polygon lookup must not be overridden by a dataset fallback");
        string phoenix = LocationDefaults.ResolveTimeZoneForCoordinates(35.0959, -114.598, "Asia/Jakarta");
        Require(phoenix == "America/Phoenix", "the external pack must preserve the upstream border result");
        Console.WriteLine("PASS: no-pack fallback and external polygon initialization/border lookup.");
    }
    else
    {
        Console.WriteLine("PASS: no-pack fallback; set GEOTIMEZONE_TEST_DATA to verify the external polygon pack.");
    }
}
finally
{
    GeoTimeZoneDataService.SetDataDirectoryForTests(null);
    Directory.Delete(fixture, recursive: true);
}

bool rejected = false;
try { LocationDefaults.ResolveTimeZoneForCoordinates(91, 0); }
catch (ArgumentException) { rejected = true; }
Require(rejected, "out-of-range coordinates must be rejected before any network or zone lookup");

Console.WriteLine("PASS: LocationDefaults resolves every country/time-zone rule and validates coordinates.");
