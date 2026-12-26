using System.IO;
using System.Resources;

namespace PrayerAutomation.UI;

/// <summary>A supported calculation method shown in the settings form.</summary>
/// <param name="Id">Method identifier understood by the native prayer core.</param>
/// <param name="Name">Indonesian label shown to the user.</param>
/// <param name="TimeZoneId">Representative IANA zone used only as a hint.</param>
/// <param name="FajrAngle">Fajr angle used by the method.</param>
/// <param name="IshaAngle">Isha angle used by the method.</param>
internal sealed record CalculationMethod(
    int Id,
    string Name,
    string TimeZoneId,
    double FajrAngle,
    double IshaAngle);

/// <summary>Country/time-zone defaults shared by every location input path.</summary>
internal static class LocationDefaults
{
    /// <summary>Label shared with settings and tests for the Muhammadiyah method.</summary>
    internal const string MuhammadiyahLabel = "Indonesia — Muhammadiyah";

    /// <summary>Methods supported by the native prayer core, in display order.</summary>
    internal static readonly IReadOnlyList<CalculationMethod> Methods =
    [
        new(20, "Indonesia — Kementerian Agama (Kemenag)", "Asia/Jakarta", 20, 18),
        new(99, MuhammadiyahLabel, "Asia/Jakarta", 18, 18),
        new(17, "Malaysia — JAKIM", "Asia/Kuala_Lumpur", 20, 18),
        new(11, "Singapura — MUIS", "Asia/Singapore", 20, 18),
        new(4, "Arab Saudi — Umm al-Qura", "Asia/Riyadh", 18.5, 18),
        new(13, "Turki — Diyanet", "Europe/Istanbul", 18, 17),
        new(3, "Muslim World League", "Asia/Jakarta", 18, 17),
        new(2, "Amerika Utara — ISNA", "America/New_York", 15, 15)
    ];

    private static readonly CalculationMethod IndonesiaKemenag = Methods[0];
    private static readonly CalculationMethod IndonesiaMuhammadiyah = Methods[1];
    private static readonly CalculationMethod MalaysiaJakim = Methods[2];
    private static readonly CalculationMethod SingaporeMuis = Methods[3];
    private static readonly CalculationMethod SaudiUmmAlQura = Methods[4];
    private static readonly CalculationMethod TurkeyDiyanet = Methods[5];
    private static readonly CalculationMethod MuslimWorldLeague = Methods[6];
    private static readonly CalculationMethod NorthAmericaIsna = Methods[7];

    /// <summary>Chooses the method implied by a country code and time zone.</summary>
    /// <param name="countryCode">ISO country code from an offline or network lookup, when known.</param>
    /// <param name="timeZoneId">IANA time zone already resolved for the location.</param>
    /// <param name="currentMethodId">Currently selected method; preserves an explicit Muhammadiyah choice.</param>
    /// <returns>The method to apply.</returns>
    internal static CalculationMethod ResolveAutoCalculationMethod(
        string? countryCode, string timeZoneId, int currentMethodId)
    {
        string country = (countryCode ?? string.Empty).Trim().ToUpperInvariant();
        bool indonesia = country == "ID" ||
            timeZoneId.StartsWith("Asia/Jakarta", StringComparison.OrdinalIgnoreCase) ||
            timeZoneId.StartsWith("Asia/Makassar", StringComparison.OrdinalIgnoreCase) ||
            timeZoneId.StartsWith("Asia/Jayapura", StringComparison.OrdinalIgnoreCase) ||
            timeZoneId.StartsWith("Asia/Pontianak", StringComparison.OrdinalIgnoreCase);
        if (indonesia && currentMethodId == 99) return IndonesiaMuhammadiyah;
        if (indonesia) return IndonesiaKemenag;
        return country switch
        {
            "MY" => MalaysiaJakim,
            "SG" => SingaporeMuis,
            "SA" => SaudiUmmAlQura,
            "TR" => TurkeyDiyanet,
            "US" or "CA" => NorthAmericaIsna,
            _ => MethodForTimeZone(timeZoneId)
        };
    }

    /// <summary>Falls back to a country-specific method when only the time zone is known.</summary>
    /// <param name="timeZoneId">IANA time zone identifier.</param>
    /// <returns>The matching method, or Muslim World League as the global default.</returns>
    internal static CalculationMethod MethodForTimeZone(string timeZoneId) =>
        timeZoneId.StartsWith("Asia/Kuala_Lumpur", StringComparison.OrdinalIgnoreCase) ? MalaysiaJakim :
        timeZoneId.StartsWith("Asia/Singapore", StringComparison.OrdinalIgnoreCase) ? SingaporeMuis :
        timeZoneId.StartsWith("Asia/Riyadh", StringComparison.OrdinalIgnoreCase) ? SaudiUmmAlQura :
        timeZoneId.StartsWith("Europe/Istanbul", StringComparison.OrdinalIgnoreCase) ? TurkeyDiyanet :
        timeZoneId.StartsWith("America/", StringComparison.OrdinalIgnoreCase) ? NorthAmericaIsna :
        MuslimWorldLeague;

    /// <summary>Resolves and validates the IANA time zone for WGS84 coordinates.</summary>
    /// <param name="latitude">Latitude in degrees.</param>
    /// <param name="longitude">Longitude in degrees.</param>
    /// <returns>A usable IANA or Windows time zone identifier.</returns>
    /// <exception cref="ArgumentException">Coordinates are outside WGS84 ranges.</exception>
    /// <exception cref="TimeZoneNotFoundException">No time zone can be resolved.</exception>
    internal static string ResolveTimeZoneForCoordinates(double latitude, double longitude) =>
        ResolveTimeZoneForCoordinates(latitude, longitude, fallbackTimeZoneId: null);

    /// <summary>
    /// Resolves the time zone for WGS84 coordinates and falls back to a dataset-provided
    /// zone when the coordinate polygon data is unavailable.
    /// </summary>
    /// <param name="latitude">Latitude in degrees.</param>
    /// <param name="longitude">Longitude in degrees.</param>
    /// <param name="fallbackTimeZoneId">
    /// IANA or Windows zone from an offline city record, or null when no hint exists.
    /// The fallback is only used when the polygon lookup itself is unavailable; it never
    /// overrides a successful border-accurate result. A city suggestion may use its
    /// dataset value directly instead of calling this method.
    /// </param>
    /// <returns>A usable IANA or Windows time zone identifier.</returns>
    /// <exception cref="ArgumentException">Coordinates are outside WGS84 ranges.</exception>
    /// <exception cref="TimeZoneNotFoundException">Neither the lookup nor the fallback is usable.</exception>
    internal static string ResolveTimeZoneForCoordinates(double latitude, double longitude,
        string? fallbackTimeZoneId)
    {
        if (!double.IsFinite(latitude) || latitude is < -90 or > 90 ||
            !double.IsFinite(longitude) || longitude is < -180 or > 180)
            throw new ArgumentException("Koordinat harus berada dalam rentang latitude/longitude WGS84.");

        string? fallback = TryGetUsableTimeZoneId(fallbackTimeZoneId, out string normalizedFallback)
            ? normalizedFallback
            : null;
        try
        {
            return RequireUsableTimeZoneId(
                GeoTimeZoneDataService.GetTimeZone(latitude, longitude).Result);
        }
        catch (Exception ex) when (fallback is not null && IsTimeZoneLookupUnavailable(ex))
        {
            return fallback;
        }
    }

    /// <summary>Checks whether a stored time zone identifier can be used by this machine.</summary>
    /// <param name="timeZoneId">IANA or Windows time zone identifier.</param>
    /// <param name="normalized">The validated identifier when the method returns true.</param>
    /// <returns>True when the identifier is non-empty and resolvable.</returns>
    internal static bool TryGetUsableTimeZoneId(string? timeZoneId, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(timeZoneId)) return false;
        string candidate = timeZoneId.Trim();
        try
        {
            _ = TimeZoneInfo.FindSystemTimeZoneById(candidate);
            normalized = candidate;
            return true;
        }
        catch (TimeZoneNotFoundException)
        {
            if (!TimeZoneInfo.TryConvertIanaIdToWindowsId(candidate, out string? windowsId)) return false;
            try
            {
                _ = TimeZoneInfo.FindSystemTimeZoneById(windowsId);
                normalized = candidate;
                return true;
            }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
            {
                return false;
            }
        }
        catch (InvalidTimeZoneException)
        {
            return false;
        }
    }

    private static string RequireUsableTimeZoneId(string timeZoneId) =>
        TryGetUsableTimeZoneId(timeZoneId, out string normalized)
            ? normalized
            : throw new TimeZoneNotFoundException(
                $"Zona waktu '{timeZoneId}' tidak dikenali oleh sistem ini.");

    private static bool IsTimeZoneLookupUnavailable(Exception exception) =>
        exception is InvalidOperationException or IOException or InvalidDataException or NotSupportedException or
            TypeInitializationException or TimeZoneNotFoundException or InvalidTimeZoneException or
            MissingManifestResourceException;
}
