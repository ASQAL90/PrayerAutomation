using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Threading;

namespace PrayerAutomation.UI;

/// <summary>Reverse-geocodes coordinates against bundled or downloaded offline GeoNames datasets.</summary>
internal sealed class OfflineReverseGeocoder
{
    private const double DefaultMaximumDistanceKm = 75.0;
    private const double IndonesiaMaximumDistanceKm = 15.0;
    // Coastal polygons are simplified; a short tolerance keeps coastal cities on the
    // Indonesian layer instead of falling back to the sparse global list.
    private const double IndonesiaBoundaryToleranceKm = 2.0;
    private const int MaximumSearchResults = 50;
    private const int MaximumSearchQueryLength = 128;
    private const string GlobalDataFileName = "cities500.tsv.gz";
    private const string LegacyGlobalDataFileName = "cities1000.tsv.gz";
    private const string DownloadedGlobalDataFileName = "global.tsv.gz";
    private const string IndonesiaDataFileName = "indonesia.tsv.gz";
    private const string IndonesiaBoundaryFileName = "indonesia.boundary.bin";
    // Explicitly low-population localities (hamlets, sections) lose to real
    // settlements unless they are much closer. Legacy rows without population are
    // treated as normal settlements so existing datasets keep their behaviour.
    private const double LocalityDistancePenalty = 12.0;
    private const double PopulationBoostRadiusKm = 1.0;

    private static readonly Lazy<OfflineReverseGeocoder> BundledData = new(
        LoadBundledData,
        LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly object DownloadedSync = new();
    private static OfflineReverseGeocoder? _downloaded;
    private static string? _downloadedDirectory;

    private readonly IReadOnlyList<OfflineCity> _cities;
    private readonly IndonesiaPlace[] _indonesiaPlaces;
    private readonly string[] _regencies;
    private readonly string[] _provinces;
    private readonly string[] _regencySearchNames;
    private readonly string[] _provinceSearchNames;
    private readonly IndonesiaBoundary? _indonesiaBoundary;

    private OfflineReverseGeocoder(
        IReadOnlyList<OfflineCity> cities,
        IndonesiaPlace[]? indonesiaPlaces = null,
        string[]? regencies = null,
        string[]? provinces = null,
        IndonesiaBoundary? indonesiaBoundary = null)
    {
        _cities = cities;
        _indonesiaPlaces = indonesiaPlaces ?? Array.Empty<IndonesiaPlace>();
        _regencies = regencies ?? Array.Empty<string>();
        _provinces = provinces ?? Array.Empty<string>();
        _regencySearchNames = BuildSearchNames(_regencies);
        _provinceSearchNames = BuildSearchNames(_provinces);
        if (_indonesiaPlaces.Length > 0)
        {
            ulong[] regencyMasks = BuildWordPrefixMasks(_regencySearchNames);
            ulong[] provinceMasks = BuildWordPrefixMasks(_provinceSearchNames);
            ulong indonesiaMask = BuildWordPrefixMask(IndonesiaSearchName);
            for (int i = 0; i < _indonesiaPlaces.Length; i++)
            {
                ref IndonesiaPlace place = ref _indonesiaPlaces[i];
                place.WordPrefixMask |= regencyMasks[place.RegencyId] |
                    provinceMasks[place.ProvinceId] | indonesiaMask;
            }
        }
        _indonesiaBoundary = indonesiaBoundary;
    }

    /// <summary>The lazily loaded shared instance backed by the bundled datasets.</summary>
    internal static OfflineReverseGeocoder Bundled => BundledData.Value;

    /// <summary>The active instance: a verified download when installed, otherwise bundled data.</summary>
    internal static OfflineReverseGeocoder Current
    {
        get
        {
            OfflineReverseGeocoder? downloaded = Volatile.Read(ref _downloaded);
            if (downloaded is not null) return downloaded;
            string? directory = Volatile.Read(ref _downloadedDirectory);
            if (directory is not null)
            {
                downloaded = LoadDownloadedOnDemand(directory);
                if (downloaded is not null) return downloaded;
            }
            return Bundled;
        }
    }

    /// <summary>Installs a verified downloaded dataset as the active geocoder.</summary>
    /// <param name="geocoder">The fully loaded downloaded dataset.</param>
    internal static void UseDownloaded(OfflineReverseGeocoder geocoder)
    {
        ArgumentNullException.ThrowIfNull(geocoder);
        lock (DownloadedSync)
        {
            _downloaded = geocoder;
            _downloadedDirectory = null;
        }
    }

    /// <summary>
    /// Registers a verified download directory so the large dataset is only parsed on the
    /// first background lookup instead of blocking startup and holding hundreds of megabytes
    /// for users who never open location tools.
    /// </summary>
    /// <param name="directory">Verified cache directory.</param>
    internal static void UseDownloadedLazy(string directory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        lock (DownloadedSync)
        {
            _downloaded = null;
            _downloadedDirectory = directory;
        }
    }

    /// <summary>Removes the downloaded dataset after a failed or obsolete cache check.</summary>
    internal static void ClearDownloaded()
    {
        lock (DownloadedSync)
        {
            _downloaded = null;
            _downloadedDirectory = null;
        }
    }

    /// <summary>Loads a registered download on first use, falling back to bundled data when unreadable.</summary>
    /// <param name="directory">Verified cache directory.</param>
    /// <returns>The loaded download, or null after falling back to bundled data.</returns>
    private static OfflineReverseGeocoder? LoadDownloadedOnDemand(string directory)
    {
        lock (DownloadedSync)
        {
            if (_downloaded is not null) return _downloaded;
            if (!string.Equals(_downloadedDirectory, directory, StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                _downloaded = LoadFromDirectory(directory);
                return _downloaded;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or
                NotSupportedException or System.Text.Json.JsonException)
            {
                _downloadedDirectory = null;
                return null;
            }
        }
    }

    /// <summary>Returns the timezone hint from the bundled enriched dataset, never an older download.</summary>
    /// <param name="latitude">Latitude in degrees.</param>
    /// <param name="longitude">Longitude in degrees.</param>
    /// <returns>A usable dataset zone when a nearby bundled place has one, otherwise null.</returns>
    internal static string? FindBundledTimeZoneId(double latitude, double longitude)
    {
        try
        {
            return Bundled.FindNearest(latitude, longitude)?.TimeZoneId;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Loads an offline dataset from tab-separated text.</summary>
    /// <param name="reader">Reader for the TSV dataset (legacy 6/7 columns, schema v2, or v2 plus timezone_id).</param>
    /// <param name="indonesiaReader">Optional Indonesian layer reader.</param>
    /// <param name="indonesiaBoundary">Optional Indonesia boundary used to select the Indonesian layer.</param>
    /// <returns>The loaded geocoder.</returns>
    /// <exception cref="InvalidDataException">A row is invalid or the dataset contains no settlements.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="reader"/> is null.</exception>
    internal static OfflineReverseGeocoder Load(
        TextReader reader,
        TextReader? indonesiaReader = null,
        IndonesiaBoundary? indonesiaBoundary = null)
    {
        IReadOnlyList<OfflineCity> cities = ParseCities(reader);
        var places = Array.Empty<IndonesiaPlace>();
        var regencies = Array.Empty<string>();
        var provinces = Array.Empty<string>();
        if (indonesiaReader is not null)
            (places, regencies, provinces) = ParseIndonesia(indonesiaReader);
        return new OfflineReverseGeocoder(cities, places, regencies, provinces, indonesiaBoundary);
    }

    /// <summary>Loads a verified download directory, falling back to bundled Indonesian data.</summary>
    /// <param name="directory">Directory containing the downloaded TSV and boundary files.</param>
    /// <returns>The loaded geocoder.</returns>
    /// <exception cref="InvalidDataException">The downloaded global dataset is invalid.</exception>
    internal static OfflineReverseGeocoder LoadFromDirectory(string directory)
    {
        IReadOnlyList<OfflineCity> cities = ReadGzip(
            Path.Combine(directory, DownloadedGlobalDataFileName),
            ParseCities);

        var places = Array.Empty<IndonesiaPlace>();
        var regencies = Array.Empty<string>();
        var provinces = Array.Empty<string>();
        IndonesiaBoundary? boundary = null;
        try
        {
            (places, regencies, provinces) = ReadGzip(
                Path.Combine(directory, IndonesiaDataFileName),
                ParseIndonesia);
            using var boundaryStream = File.OpenRead(Path.Combine(directory, IndonesiaBoundaryFileName));
            boundary = IndonesiaBoundary.Load(boundaryStream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            (places, regencies, provinces, boundary) = LoadBundledIndonesiaLayer();
        }

        return new OfflineReverseGeocoder(cities, places, regencies, provinces, boundary);
    }

    /// <summary>Finds the nearest meaningful settlement to a coordinate.</summary>
    /// <param name="latitude">Latitude in degrees.</param>
    /// <param name="longitude">Longitude in degrees.</param>
    /// <param name="maximumDistanceKm">Maximum distance in kilometers; negative or non-finite values throw.</param>
    /// <returns>The best settlement, or null when none is within range.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Coordinates or distance are invalid.</exception>
    internal OfflineLocationResult? FindNearest(
        double latitude,
        double longitude,
        double maximumDistanceKm = DefaultMaximumDistanceKm)
    {
        if (!ValidCoordinates(latitude, longitude))
            throw new ArgumentOutOfRangeException(nameof(latitude), "Koordinat harus berada dalam rentang latitude/longitude WGS84.");
        if (!double.IsFinite(maximumDistanceKm) || maximumDistanceKm < 0)
            throw new ArgumentOutOfRangeException(nameof(maximumDistanceKm));

        double latitudeRadians = DegreesToRadians(latitude);
        double cosLatitude = Math.Cos(latitudeRadians);
        if (_indonesiaBoundary is not null &&
            _indonesiaBoundary.Contains(latitude, longitude, IndonesiaBoundaryToleranceKm) &&
            TryFindNearestIndonesia(latitude, longitude, Math.Min(maximumDistanceKm, IndonesiaMaximumDistanceKm),
                latitudeRadians, cosLatitude, out IndonesiaPlace place, out double placeDistanceKm))
        {
            string regency = _regencies[place.RegencyId];
            string province = _provinces[place.ProvinceId];
            string displayName = string.Join(", ", new[]
                {
                    place.Name,
                    regency,
                    province,
                    "Indonesia"
                }
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase));
            int? elevation = place.ElevationMeters == IndonesiaPlace.UnknownElevation ? null : place.ElevationMeters;
            return new OfflineLocationResult(
                place.Name,
                province,
                "Indonesia",
                "ID",
                displayName,
                placeDistanceKm,
                elevation,
                regency,
                IsIndonesiaLayer: true,
                ElevationSource: place.ElevationSource,
                TimeZoneId: place.TimeZoneId);
        }

        OfflineCity? nearest = null;
        double nearestDistanceKm = double.PositiveInfinity;
        // A global Indonesian city can still be the geometrically nearest record for
        // a coordinate just across a land border. Do not label that point Indonesia
        // when the dedicated boundary says it is outside the country.
        bool outsideIndonesia = _indonesiaBoundary is not null &&
            !_indonesiaBoundary.Contains(latitude, longitude, IndonesiaBoundaryToleranceKm);
        // Conservative latitude prefilter: one degree of latitude is always more than
        // 110 km, so records outside this band cannot beat the distance limit. It
        // never changes which records are scored or how their distances are computed.
        double maximumLatitudeDelta = maximumDistanceKm / 110.0;
        foreach (OfflineCity city in _cities)
        {
            if (outsideIndonesia && string.Equals(city.CountryCode, "ID", StringComparison.OrdinalIgnoreCase))
                continue;
            if (Math.Abs(city.Latitude - latitude) > maximumLatitudeDelta) continue;
            double distanceKm = DistanceKm(latitudeRadians, longitude, cosLatitude,
                city.Latitude, city.Longitude);
            if (distanceKm > maximumDistanceKm) continue;
            if (nearest is null || IsBetter(distanceKm, city.Population, city.FeatureCode,
                    nearestDistanceKm, nearest.Population, nearest.FeatureCode))
            {
                nearest = city;
                nearestDistanceKm = distanceKm;
            }
        }

        if (nearest is null)
            return null;

        string countryName = TranslateCountry(nearest.CountryName, nearest.CountryCode);
        string globalDisplayName = string.Join(", ", new[]
            {
                nearest.CityName,
                nearest.RegionName,
                countryName
            }
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.OrdinalIgnoreCase));
        return new OfflineLocationResult(
            nearest.CityName,
            nearest.RegionName,
            countryName,
            nearest.CountryCode,
            globalDisplayName,
            nearestDistanceKm,
            nearest.ElevationMeters,
            ElevationSource: nearest.ElevationSource,
            TimeZoneId: nearest.TimeZoneId);
    }

    // Settlement names only, not exhaustive street/village coverage. All query words
    // must prefix a word in name/context/alias. Indonesian records are merged with the
    // global list; a locality is never rewritten into a different place by an alias.
    /// <summary>Searches settlements by name, alias, and administrative context.</summary>
    /// <param name="query">Search text; all words must prefix a word in the indexed text.</param>
    /// <param name="maxResults">Maximum results to return (capped at 50).</param>
    /// <returns>Matching suggestions, or an empty list for blank/short/oversized queries.</returns>
    internal IReadOnlyList<OfflineLocationSuggestion> Search(string query, int maxResults = 8)
    {
        if (maxResults <= 0 || string.IsNullOrWhiteSpace(query))
            return Array.Empty<OfflineLocationSuggestion>();
        query = query.Trim();
        if (query.Length > MaximumSearchQueryLength)
            return Array.Empty<OfflineLocationSuggestion>();

        string name = NormalizeSearchText(query);
        if (name.EnumerateRunes().Count(Rune.IsLetterOrDigit) < 2)
            return Array.Empty<OfflineLocationSuggestion>();
        string[] words = name.Split(' ');
        int take = Math.Min(maxResults, MaximumSearchResults);
        var candidates = new List<SearchCandidate>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (IndonesiaPlace place in _indonesiaPlaces)
        {
            if (!MatchesAllWords(place, words)) continue;
            if (!seen.Add(PlaceKey(place.SearchName, place.Latitude, place.Longitude))) continue;
            string regency = _regencies[place.RegencyId];
            string province = _provinces[place.ProvinceId];
            string displayName = string.Join(", ", new[] { place.Name, regency, province, "Indonesia" }
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase));
            int? elevation = place.ElevationMeters == IndonesiaPlace.UnknownElevation ? null : place.ElevationMeters;
            candidates.Add(new SearchCandidate(
                Rank(name, words, place.SearchName, place.AliasSearchText),
                place.Population,
                displayName,
                new OfflineLocationSuggestion(
                    place.Name,
                    regency,
                    "Indonesia",
                    "ID",
                    displayName,
                    place.Latitude,
                    place.Longitude,
                    elevation,
                    place.ElevationSource,
                    place.TimeZoneId)));
        }

        foreach (OfflineCity city in _cities)
        {
            if (!MatchesAllWords(city, words)) continue;
            if (!seen.Add(PlaceKey(city.SearchName, city.Latitude, city.Longitude))) continue;
            string countryName = TranslateCountry(city.CountryName, city.CountryCode);
            string displayName = string.Join(", ", new[] { city.CityName, city.RegionName, countryName }
                .Where(value => !string.IsNullOrWhiteSpace(value))
                .Distinct(StringComparer.OrdinalIgnoreCase));
            candidates.Add(new SearchCandidate(
                Rank(name, words, city.SearchName, city.AliasSearchText),
                city.Population,
                displayName,
                new OfflineLocationSuggestion(
                    city.CityName,
                    city.RegionName,
                    countryName,
                    city.CountryCode,
                    displayName,
                    city.Latitude,
                    city.Longitude,
                    city.ElevationMeters,
                    city.ElevationSource,
                    city.TimeZoneId)));
        }

        return candidates
            .OrderBy(candidate => candidate.Rank)
            .ThenByDescending(candidate => candidate.Population)
            .ThenBy(candidate => candidate.DisplayName, StringComparer.Ordinal)
            .ThenBy(candidate => candidate.Suggestion.Latitude)
            .ThenBy(candidate => candidate.Suggestion.Longitude)
            .Take(take)
            .Select(candidate => candidate.Suggestion)
            .ToArray();
    }

    /// <summary>Parses the global layer, accepting legacy 6/7-column and schema-v2 rows.</summary>
    /// <param name="reader">TSV reader.</param>
    /// <returns>Parsed cities.</returns>
    private static IReadOnlyList<OfflineCity> ParseCities(TextReader reader)
    {
        ArgumentNullException.ThrowIfNull(reader);
        var cities = new List<OfflineCity>(240_000);
        var regionPool = new Dictionary<string, string>(StringComparer.Ordinal);
        var countryPool = new Dictionary<string, string>(StringComparer.Ordinal);
        var countryCodePool = new Dictionary<string, string>(StringComparer.Ordinal);
        var featurePool = new Dictionary<string, string>(StringComparer.Ordinal);
        var timeZonePool = new Dictionary<string, string>(StringComparer.Ordinal);
        var sourcePool = new Dictionary<string, string>(StringComparer.Ordinal);
        var contextPool = new Dictionary<(string Region, string Country, string Code), string>();
        Span<Range> ranges = stackalloc Range[14];
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            ReadOnlySpan<char> lineSpan = line.AsSpan();
            if (IsBlank(lineSpan)) continue;
            if (!TrySplitFields(lineSpan, ranges, out int fieldCount) || fieldCount < 6)
                throw new InvalidDataException("Dataset geonames lokal memiliki baris yang tidak valid.");
            ReadOnlySpan<char> nameField = Slice(lineSpan, ranges[0]);
            if (IsBlank(nameField) ||
                !double.TryParse(Slice(lineSpan, ranges[3]), NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude) ||
                !double.TryParse(Slice(lineSpan, ranges[4]), NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude) ||
                !ValidCoordinates(latitude, longitude))
                throw new InvalidDataException("Dataset geonames lokal memiliki baris yang tidak valid.");

            bool legacy = fieldCount is 6 or 7;
            if (!legacy && fieldCount < 13)
                throw new InvalidDataException("Dataset geonames lokal memiliki baris yang tidak valid.");

            (int? elevation, string? source) = legacy
                ? ParseLegacyElevation(fieldCount == 7 ? Slice(lineSpan, ranges[6]) : default)
                : ParseElevation(
                    Slice(lineSpan, ranges[6]),
                    Slice(lineSpan, ranges[7]),
                    fieldCount is 13 or 14 ? Slice(lineSpan, ranges[11]) : default,
                    sourcePool);
            string featureCode = legacy ? string.Empty : SharedClean(Slice(lineSpan, ranges[8]), featurePool);
            long population = legacy ? 0 : ParsePopulation(Slice(lineSpan, ranges[9]));
            string aliasText = legacy ? string.Empty : BuildAliasSearchText(Slice(lineSpan, ranges[10]));
            string timeZoneId = legacy || fieldCount < 14
                ? string.Empty
                : SharedClean(Slice(lineSpan, ranges[13]), timeZonePool);

            string cityName = CleanString(nameField);
            string regionName = SharedClean(Slice(lineSpan, ranges[1]), regionPool);
            string countryName = SharedClean(Slice(lineSpan, ranges[2]), countryPool);
            string countryCode = SharedClean(Slice(lineSpan, ranges[5]), countryCodePool);
            var contextKey = (regionName, countryName, countryCode);
            if (!contextPool.TryGetValue(contextKey, out string? context))
            {
                context = BuildNormalizedJoin(regionName, countryName,
                    TranslateCountry(countryName, countryCode), countryCode);
                contextPool.Add(contextKey, context);
            }

            string searchName = NormalizeSearchText(cityName);
            ulong wordPrefixMask = BuildWordPrefixMask(searchName);
            wordPrefixMask = BuildWordPrefixMask(aliasText, wordPrefixMask);
            wordPrefixMask = BuildWordPrefixMask(context, wordPrefixMask);
            cities.Add(new OfflineCity(
                cityName,
                regionName,
                countryName,
                latitude,
                longitude,
                countryCode,
                elevation,
                source,
                featureCode,
                population,
                aliasText,
                timeZoneId,
                searchName,
                context,
                wordPrefixMask));
        }

        if (cities.Count == 0)
            throw new InvalidDataException("Dataset geonames lokal tidak berisi permukiman.");
        return cities;
    }

    /// <summary>Parses the Indonesian layer, accepting legacy, schema-v2, and timezone rows.</summary>
    /// <param name="reader">TSV reader.</param>
    /// <returns>The place array plus the regency and province string tables.</returns>
    private static (IndonesiaPlace[] Places, string[] Regencies, string[] Provinces) ParseIndonesia(TextReader reader)
    {
        var regencyIds = new Dictionary<string, ushort>(StringComparer.Ordinal);
        var regencies = new List<string> { string.Empty };
        var provinceIds = new Dictionary<string, byte>(StringComparer.Ordinal);
        var provinces = new List<string> { string.Empty };
        var places = new List<IndonesiaPlace>(270_000);
        var sharedPool = new Dictionary<string, string>(StringComparer.Ordinal);
        Span<Range> ranges = stackalloc Range[16];

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            ReadOnlySpan<char> lineSpan = line.AsSpan();
            if (IsBlank(lineSpan)) continue;
            if (!TrySplitFields(lineSpan, ranges, out int fieldCount) || fieldCount < 6)
                throw new InvalidDataException("Dataset lokasi Indonesia memiliki baris yang tidak valid.");
            ReadOnlySpan<char> nameField = Slice(lineSpan, ranges[0]);
            if (IsBlank(nameField) ||
                !double.TryParse(Slice(lineSpan, ranges[3]), NumberStyles.Float, CultureInfo.InvariantCulture, out double latitude) ||
                !double.TryParse(Slice(lineSpan, ranges[4]), NumberStyles.Float, CultureInfo.InvariantCulture, out double longitude) ||
                !ValidCoordinates(latitude, longitude))
                throw new InvalidDataException("Dataset lokasi Indonesia memiliki baris yang tidak valid.");

            bool legacy = fieldCount == 6;
            if (!legacy && fieldCount < 15)
                throw new InvalidDataException("Dataset lokasi Indonesia memiliki baris yang tidak valid.");

            (int? elevation, string? source) = legacy
                ? ParseLegacyElevation(Slice(lineSpan, ranges[5]))
                : ParseElevation(
                    Slice(lineSpan, ranges[5]),
                    Slice(lineSpan, ranges[6]),
                    Slice(lineSpan, ranges[13]),
                    sharedPool);
            string featureCode = legacy ? string.Empty : SharedClean(Slice(lineSpan, ranges[7]), sharedPool);
            long population = legacy ? 0 : ParsePopulation(Slice(lineSpan, ranges[8]));
            string aliasText = legacy ? string.Empty : BuildAliasSearchText(Slice(lineSpan, ranges[9]));
            string districtSearch = legacy ? string.Empty : NormalizeSearchText(Slice(lineSpan, ranges[10]));
            string regionCodeSearch = legacy ? string.Empty : NormalizeSearchText(Slice(lineSpan, ranges[11]));
            string timeZoneId = legacy || fieldCount < 16
                ? string.Empty
                : SharedClean(Slice(lineSpan, ranges[15]), sharedPool);

            string regencyName = SharedClean(Slice(lineSpan, ranges[1]), sharedPool);
            string provinceName = SharedClean(Slice(lineSpan, ranges[2]), sharedPool);
            if (!regencyIds.TryGetValue(regencyName, out ushort regencyId))
            {
                if (regencies.Count > ushort.MaxValue)
                    throw new InvalidDataException("Terlalu banyak kabupaten/kota pada dataset Indonesia.");
                regencyId = (ushort)regencies.Count;
                regencyIds.Add(regencyName, regencyId);
                regencies.Add(regencyName);
            }
            if (!provinceIds.TryGetValue(provinceName, out byte provinceId))
            {
                if (provinces.Count > byte.MaxValue)
                    throw new InvalidDataException("Terlalu banyak provinsi pada dataset Indonesia.");
                provinceId = (byte)provinces.Count;
                provinceIds.Add(provinceName, provinceId);
                provinces.Add(provinceName);
            }

            string placeName = CleanString(nameField);
            string placeSearchName = NormalizeSearchText(placeName);
            ulong placeMask = BuildWordPrefixMask(placeSearchName);
            placeMask = BuildWordPrefixMask(aliasText, placeMask);
            placeMask = BuildWordPrefixMask(districtSearch, placeMask);
            placeMask = BuildWordPrefixMask(regionCodeSearch, placeMask);
            places.Add(new IndonesiaPlace
            {
                Name = placeName,
                RegencyId = regencyId,
                ProvinceId = provinceId,
                Latitude = latitude,
                Longitude = longitude,
                ElevationMeters = elevation ?? IndonesiaPlace.UnknownElevation,
                ElevationSource = source,
                FeatureCode = featureCode,
                Population = population,
                DistrictSearch = districtSearch,
                RegionCodeSearch = regionCodeSearch,
                TimeZoneId = timeZoneId,
                SearchName = placeSearchName,
                AliasSearchText = aliasText,
                WordPrefixMask = placeMask
            });
        }

        if (places.Count == 0)
            throw new InvalidDataException("Dataset lokasi Indonesia tidak berisi permukiman.");
        return (places.ToArray(), regencies.ToArray(), provinces.ToArray());
    }

    /// <summary>Finds the best Indonesian place, preferring real settlements over unnamed localities.</summary>
    private bool TryFindNearestIndonesia(
        double latitude,
        double longitude,
        double maximumDistanceKm,
        double latitudeRadians,
        double cosLatitude,
        out IndonesiaPlace place,
        out double distanceKm)
    {
        place = default;
        distanceKm = double.PositiveInfinity;
        double maximumLatitudeDelta = maximumDistanceKm / 110.0;
        foreach (IndonesiaPlace candidate in _indonesiaPlaces)
        {
            if (Math.Abs(candidate.Latitude - latitude) > maximumLatitudeDelta) continue;
            double candidateDistance = DistanceKm(latitudeRadians, longitude, cosLatitude,
                candidate.Latitude, candidate.Longitude);
            if (candidateDistance > maximumDistanceKm) continue;
            if (double.IsPositiveInfinity(distanceKm) || IsBetter(candidateDistance, candidate.Population,
                    candidate.FeatureCode, distanceKm, place.Population, place.FeatureCode))
            {
                place = candidate;
                distanceKm = candidateDistance;
            }
        }
        return !double.IsPositiveInfinity(distanceKm);
    }

    /// <summary>Returns true when a candidate outranks the current best place.</summary>
    private static bool IsBetter(
        double candidateDistance, long candidatePopulation, string? candidateFeature,
        double bestDistance, long bestPopulation, string? bestFeature)
    {
        double candidateScore = candidateDistance * PlaceDistanceFactor(candidatePopulation, candidateFeature);
        double bestScore = bestDistance * PlaceDistanceFactor(bestPopulation, bestFeature);
        if (Math.Abs(candidateScore - bestScore) > 1e-9)
            return candidateScore < bestScore;
        if (candidatePopulation > 0 && bestPopulation > 0 &&
            candidateDistance <= bestDistance + PopulationBoostRadiusKm &&
            candidatePopulation >= bestPopulation * 10)
            return true;
        return candidateDistance < bestDistance;
    }

    /// <summary>Low-population localities need to be much closer to beat a settlement.</summary>
    private static double PlaceDistanceFactor(long population, string? featureCode)
    {
        if (population >= 1000) return 1.0;
        if (featureCode == "PPLC" || (featureCode?.StartsWith("PPLA", StringComparison.Ordinal) ?? false)) return 1.0;
        if (featureCode is "PPLL" or "PPLX" or "PPLQ" or "PPLH" or "PPLW") return LocalityDistancePenalty;
        // Legacy rows have no population or feature code; keep their old nearest behaviour.
        if (population == 0 && string.IsNullOrEmpty(featureCode)) return 1.0;
        return population > 0 ? 1.0 : LocalityDistancePenalty;
    }

    /// <summary>Computes a search rank: exact name, exact alias, prefix name, prefix alias, then context.</summary>
    private static int Rank(string query, string[] words, string searchName, string aliasText)
    {
        if (searchName == query ||
            (query.Length > searchName.Length &&
             query.StartsWith(searchName, StringComparison.Ordinal) &&
             query[searchName.Length] == ' ')) return 0;
        if (!string.IsNullOrEmpty(aliasText) && aliasText == query) return 1;
        if (searchName.StartsWith(query, StringComparison.Ordinal) ||
            searchName.StartsWith(words[0], StringComparison.Ordinal)) return 2;
        if (!string.IsNullOrEmpty(aliasText) && words.All(word => MatchesWordPrefix(aliasText, word))) return 3;
        if (words.Any(word => MatchesWordPrefix(searchName, word))) return 4;
        return 5;
    }

    /// <summary>Checks whether every normalized query word prefixes a word in a global city's indexed fields.</summary>
    private static bool MatchesAllWords(OfflineCity city, string[] words)
    {
        foreach (string word in words)
        {
            if (!PrefixMaskMayMatch(city.WordPrefixMask, word)) return false;
            if (MatchesWordPrefix(city.SearchName, word)) continue;
            if (!string.IsNullOrEmpty(city.AliasSearchText) && MatchesWordPrefix(city.AliasSearchText, word)) continue;
            if (!string.IsNullOrEmpty(city.ContextSearchText) && MatchesWordPrefix(city.ContextSearchText, word)) continue;
            return false;
        }
        return true;
    }

    /// <summary>Checks whether every normalized query word prefixes a word in an Indonesian place's indexed fields.</summary>
    private bool MatchesAllWords(IndonesiaPlace place, string[] words)
    {
        foreach (string word in words)
        {
            if (!PrefixMaskMayMatch(place.WordPrefixMask, word)) return false;
            if (MatchesWordPrefix(place.SearchName, word)) continue;
            if (!string.IsNullOrEmpty(place.AliasSearchText) && MatchesWordPrefix(place.AliasSearchText, word)) continue;
            if (!string.IsNullOrEmpty(place.DistrictSearch) && MatchesWordPrefix(place.DistrictSearch, word)) continue;
            if (MatchesWordPrefix(_regencySearchNames[place.RegencyId], word)) continue;
            if (MatchesWordPrefix(_provinceSearchNames[place.ProvinceId], word)) continue;
            if (MatchesWordPrefix(IndonesiaSearchName, word)) continue;
            if (!string.IsNullOrEmpty(place.RegionCodeSearch) && MatchesWordPrefix(place.RegionCodeSearch, word)) continue;
            return false;
        }
        return true;
    }

    /// <summary>Builds a de-duplication key that keeps near-identical rows from one place.</summary>
    private static string PlaceKey(string searchName, double latitude, double longitude) =>
        string.Concat(
            searchName,
            "|",
            latitude.ToString("F3", CultureInfo.InvariantCulture),
            ",",
            longitude.ToString("F3", CultureInfo.InvariantCulture));

    private const string IndonesiaSearchName = "INDONESIA";

    /// <summary>Returns false only when the indexed text cannot contain a word starting with the query word.</summary>
    private static bool PrefixMaskMayMatch(ulong mask, string word)
    {
        if (word.Length == 0) return true;
        int first = SearchCharCode(word[0]);
        if (first < 0) return true;
        if ((mask & (1UL << first)) == 0) return false;
        if (word.Length == 1) return true;
        int second = SearchCharCode(word[1]);
        if (second < 0) return true;
        return (mask & (1UL << (36 + BigramBucket(first, second)))) != 0;
    }

    private static int SearchCharCode(char character) =>
        character is >= 'A' and <= 'Z' ? character - 'A' :
        character is >= '0' and <= '9' ? 26 + (character - '0') : -1;

    private static int BigramBucket(int first, int second) =>
        (int)((uint)(first * 37 + second * 17 + first * second) % 28);

    /// <summary>Builds a compact bloom filter of word initials and first-two-letter buckets.</summary>
    private static ulong BuildWordPrefixMask(ReadOnlySpan<char> text, ulong mask = 0)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == ' ' || (i > 0 && text[i - 1] != ' ')) continue;
            int first = SearchCharCode(text[i]);
            if (first < 0) continue;
            mask |= 1UL << first;
            if (i + 1 < text.Length && text[i + 1] != ' ')
            {
                int second = SearchCharCode(text[i + 1]);
                if (second >= 0) mask |= 1UL << (36 + BigramBucket(first, second));
            }
        }
        return mask;
    }

    private static ulong[] BuildWordPrefixMasks(string[] values)
    {
        var masks = new ulong[values.Length];
        for (int i = 0; i < values.Length; i++)
            masks[i] = BuildWordPrefixMask(values[i]);
        return masks;
    }

    /// <summary>Returns true when text starts with the word or contains it after a space.</summary>
    private static bool MatchesWordPrefix(string text, string word)
    {
        ReadOnlySpan<char> span = text.AsSpan();
        ReadOnlySpan<char> needle = word.AsSpan();
        if (span.StartsWith(needle, StringComparison.Ordinal)) return true;
        int searchStart = 0;
        while (searchStart < span.Length)
        {
            int index = span.Slice(searchStart).IndexOf(needle, StringComparison.Ordinal);
            if (index < 0) return false;
            int absolute = searchStart + index;
            if (absolute > 0 && span[absolute - 1] == ' ') return true;
            searchStart = absolute + 1;
        }
        return false;
    }

    /// <summary>Normalizes text for search: strips diacritics, upper-cases, collapses separators.</summary>
    private static string NormalizeSearchText(string value) => NormalizeSearchText(value.AsSpan());

    /// <summary>Normalizes a span of text for search without allocating intermediate copies.</summary>
    private static string NormalizeSearchText(ReadOnlySpan<char> value)
    {
        bool ascii = true;
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] > 0x7F) { ascii = false; break; }
        }
        if (ascii) return NormalizeAsciiSearchText(value);

        string decomposed;
        try { decomposed = value.ToString().Normalize(NormalizationForm.FormD); }
        catch (ArgumentException) { return string.Empty; }
        var normalized = new StringBuilder(value.Length);
        bool separator = false;
        foreach (Rune rune in decomposed.EnumerateRunes())
        {
            UnicodeCategory category = Rune.GetUnicodeCategory(rune);
            if (category is UnicodeCategory.NonSpacingMark or
                UnicodeCategory.SpacingCombiningMark or
                UnicodeCategory.EnclosingMark)
                continue;
            if (!Rune.IsLetterOrDigit(rune))
            {
                separator = normalized.Length > 0;
                continue;
            }
            if (separator) normalized.Append(' ');
            normalized.Append(Rune.ToUpperInvariant(rune).ToString());
            separator = false;
        }
        return normalized.ToString();
    }

    /// <summary>Fast normalization path for ASCII-only names, aliases, and queries.</summary>
    private static string NormalizeAsciiSearchText(ReadOnlySpan<char> value)
    {
        var normalized = new StringBuilder(value.Length);
        bool separator = false;
        for (int i = 0; i < value.Length; i++)
        {
            char character = value[i];
            bool letterOrDigit = character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9';
            if (!letterOrDigit)
            {
                separator = normalized.Length > 0;
                continue;
            }
            if (separator) normalized.Append(' ');
            if (character is >= 'a' and <= 'z') character = (char)(character - 32);
            normalized.Append(character);
            separator = false;
        }
        return normalized.ToString();
    }

    /// <summary>Joins normalized non-empty components with single spaces.</summary>
    private static string BuildNormalizedJoin(params string[] parts)
    {
        var builder = new StringBuilder();
        foreach (string part in parts)
        {
            if (string.IsNullOrEmpty(part)) continue;
            string normalized = NormalizeSearchText(part);
            if (normalized.Length == 0) continue;
            if (builder.Length > 0) builder.Append(' ');
            builder.Append(normalized);
        }
        return builder.ToString();
    }

    /// <summary>Normalizes the regency and province display tables once at load time.</summary>
    private static string[] BuildSearchNames(string[] values)
    {
        if (values.Length == 0) return values;
        var names = new string[values.Length];
        for (int i = 0; i < values.Length; i++)
            names[i] = NormalizeSearchText(values[i]);
        return names;
    }

    /// <summary>Splits a TSV line into tab-delimited ranges without allocating substrings.</summary>
    private static bool TrySplitFields(ReadOnlySpan<char> line, Span<Range> ranges, out int count)
    {
        count = 0;
        int start = 0;
        for (int i = 0; i < line.Length; i++)
        {
            if (line[i] != '\t') continue;
            if (count == ranges.Length) return false;
            ranges[count++] = new Range(start, i);
            start = i + 1;
        }
        if (count == ranges.Length) return false;
        ranges[count++] = new Range(start, line.Length);
        return true;
    }

    private static ReadOnlySpan<char> Slice(ReadOnlySpan<char> line, Range range) =>
        line.Slice(range.Start.Value, range.End.Value - range.Start.Value);

    private static bool IsBlank(ReadOnlySpan<char> value)
    {
        for (int i = 0; i < value.Length; i++)
        {
            if (!char.IsWhiteSpace(value[i])) return false;
        }
        return true;
    }

    /// <summary>Returns the trimmed value when it already uses only single ASCII spaces.</summary>
    private static bool TryGetSimpleCleanSpan(ReadOnlySpan<char> value, out ReadOnlySpan<char> cleaned)
    {
        int start = 0;
        int end = value.Length;
        while (start < end && char.IsWhiteSpace(value[start])) start++;
        while (end > start && char.IsWhiteSpace(value[end - 1])) end--;
        if (start == end)
        {
            cleaned = ReadOnlySpan<char>.Empty;
            return true;
        }
        for (int i = start; i < end; i++)
        {
            char character = value[i];
            if (character == ' ')
            {
                if (i + 1 < end && value[i + 1] == ' ') { cleaned = default; return false; }
            }
            else if (char.IsWhiteSpace(character))
            {
                cleaned = default;
                return false;
            }
        }
        cleaned = value.Slice(start, end - start);
        return true;
    }

    private static string CleanString(ReadOnlySpan<char> value) =>
        TryGetSimpleCleanSpan(value, out ReadOnlySpan<char> simple)
            ? simple.ToString()
            : CleanSlow(value);

    private static string CleanSlow(ReadOnlySpan<char> value)
    {
        var builder = new StringBuilder(value.Length);
        bool pendingSpace = false;
        bool hasContent = false;
        for (int i = 0; i < value.Length; i++)
        {
            char character = value[i];
            if (char.IsWhiteSpace(character))
            {
                if (hasContent) pendingSpace = true;
                continue;
            }
            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }
            builder.Append(character);
            hasContent = true;
        }
        return builder.ToString();
    }

    /// <summary>Cleans and interns repeated dataset strings such as countries and feature codes.</summary>
    private static string SharedClean(ReadOnlySpan<char> value, Dictionary<string, string> pool)
    {
        if (!TryGetSimpleCleanSpan(value, out ReadOnlySpan<char> simple))
        {
            string cleaned = CleanSlow(value);
            if (cleaned.Length == 0) return string.Empty;
            if (pool.TryGetValue(cleaned, out string? existing)) return existing;
            pool.Add(cleaned, cleaned);
            return cleaned;
        }
        if (simple.Length == 0) return string.Empty;
        Dictionary<string, string>.AlternateLookup<ReadOnlySpan<char>> lookup =
            pool.GetAlternateLookup<ReadOnlySpan<char>>();
        if (lookup.TryGetValue(simple, out string? shared)) return shared;
        string created = simple.ToString();
        pool.Add(created, created);
        return created;
    }

    /// <summary>Parses the DEM and sampled elevation columns, preferring the sampled value.</summary>
    private static (int? Meters, string? Source) ParseElevation(
        ReadOnlySpan<char> demField,
        ReadOnlySpan<char> sampledField,
        ReadOnlySpan<char> sourceField,
        Dictionary<string, string> sourcePool)
    {
        if (TryParseElevation(sampledField, out int sampled))
        {
            string source = SharedClean(sourceField, sourcePool);
            return (sampled, source.Length == 0 ? "copernicus-glo-90" : source);
        }
        if (TryParseElevation(demField, out int dem))
            return (dem, "geonames-dem");
        return (null, null);
    }

    /// <summary>Parses the legacy single elevation column.</summary>
    private static (int? Meters, string? Source) ParseLegacyElevation(ReadOnlySpan<char> field) =>
        TryParseElevation(field, out int value) ? (value, "geonames-dem") : (null, null);

    private static bool TryParseElevation(ReadOnlySpan<char> field, out int value) =>
        int.TryParse(field, NumberStyles.Integer, CultureInfo.InvariantCulture, out value) && value is >= -500 and <= 9000;

    private static long ParsePopulation(ReadOnlySpan<char> field) =>
        long.TryParse(field, NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) && value is >= 0 and <= 100_000_000
            ? value : 0;

    /// <summary>Joins alternate names into a normalized search text; '|' is the TSV inner separator.</summary>
    private static string BuildAliasSearchText(ReadOnlySpan<char> aliases)
    {
        if (IsBlank(aliases)) return string.Empty;
        return NormalizeSearchText(aliases);
    }

    /// <summary>Loads the bundled datasets from the application directory.</summary>
    /// <returns>The loaded geocoder; the Indonesian layer is optional and never breaks the global layer.</returns>
    private static OfflineReverseGeocoder LoadBundledData()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "geonames");
        string globalPath = Path.Combine(directory, GlobalDataFileName);
        if (!File.Exists(globalPath)) globalPath = Path.Combine(directory, LegacyGlobalDataFileName);
        IReadOnlyList<OfflineCity> cities = ReadGzip(globalPath, ParseCities);
        var (places, regencies, provinces, boundary) = LoadBundledIndonesiaLayer();
        return new OfflineReverseGeocoder(cities, places, regencies, provinces, boundary);
    }

    /// <summary>Loads only the bundled Indonesian layer, used as a fallback for downloaded data.</summary>
    private static (IndonesiaPlace[] Places, string[] Regencies, string[] Provinces, IndonesiaBoundary? Boundary)
        LoadBundledIndonesiaLayer()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "geonames");
        var places = Array.Empty<IndonesiaPlace>();
        var regencies = Array.Empty<string>();
        var provinces = Array.Empty<string>();
        IndonesiaBoundary? boundary = null;
        try
        {
            (places, regencies, provinces) = ReadGzip(
                Path.Combine(directory, IndonesiaDataFileName),
                ParseIndonesia);
            using var boundaryStream = File.OpenRead(Path.Combine(directory, IndonesiaBoundaryFileName));
            boundary = IndonesiaBoundary.Load(boundaryStream);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or NotSupportedException)
        {
            // The global list still provides a usable label; keep the feature honest.
        }
        return (places, regencies, provinces, boundary);
    }

    /// <summary>Reads a gzip-compressed dataset with the given parser.</summary>
    private static T ReadGzip<T>(string path, Func<TextReader, T> parser)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
            65_536, FileOptions.SequentialScan);
        using var gzip = new GZipStream(file, CompressionMode.Decompress);
        using var reader = new StreamReader(gzip, Encoding.UTF8, detectEncodingFromByteOrderMarks: true,
            bufferSize: 65_536);
        return parser(reader);
    }

    /// <summary>Checks WGS84 latitude/longitude ranges.</summary>
    private static bool ValidCoordinates(double latitude, double longitude) =>
        double.IsFinite(latitude) && latitude is >= -90 and <= 90 &&
        double.IsFinite(longitude) && longitude is >= -180 and <= 180;

    /// <summary>Computes the great-circle distance using precomputed query latitude values.</summary>
    private static double DistanceKm(
        double latitude1Radians,
        double longitude1Degrees,
        double cosLatitude1,
        double latitude2,
        double longitude2)
    {
        const double earthRadiusKm = 6371.0088;
        double lat2 = DegreesToRadians(latitude2);
        double deltaLatitude = lat2 - latitude1Radians;
        double deltaLongitude = DegreesToRadians(longitude2 - longitude1Degrees);
        double haversine = Math.Pow(Math.Sin(deltaLatitude / 2), 2) +
            cosLatitude1 * Math.Cos(lat2) * Math.Pow(Math.Sin(deltaLongitude / 2), 2);
        return earthRadiusKm * 2 * Math.Asin(Math.Sqrt(Math.Clamp(haversine, 0, 1)));
    }

    private static double DegreesToRadians(double degrees) => degrees * (Math.PI / 180.0);

    /// <summary>Translates the most common country names to Indonesian.</summary>
    private static string TranslateCountry(string englishName, string countryCode)
    {
        if (!string.IsNullOrWhiteSpace(countryCode) &&
            CountryNames.TryGetValue(countryCode.ToUpperInvariant(), out string? name))
            return name;
        return englishName;
    }

    private static readonly Dictionary<string, string> CountryNames = new(StringComparer.Ordinal)
    {
        ["ID"] = "Indonesia", ["MY"] = "Malaysia", ["SG"] = "Singapura", ["TH"] = "Thailand",
        ["PH"] = "Filipina", ["VN"] = "Vietnam", ["BN"] = "Brunei", ["TL"] = "Timor-Leste",
        ["AU"] = "Australia", ["NZ"] = "Selandia Baru", ["CN"] = "Tiongkok", ["JP"] = "Jepang",
        ["KR"] = "Korea Selatan", ["KP"] = "Korea Utara", ["IN"] = "India", ["PK"] = "Pakistan",
        ["BD"] = "Bangladesh", ["LK"] = "Sri Lanka", ["NP"] = "Nepal", ["MM"] = "Myanmar",
        ["SA"] = "Arab Saudi", ["AE"] = "Uni Emirat Arab", ["QA"] = "Qatar", ["KW"] = "Kuwait",
        ["BH"] = "Bahrain", ["OM"] = "Oman", ["JO"] = "Yordania", ["LB"] = "Lebanon",
        ["SY"] = "Suriah", ["IQ"] = "Irak", ["IR"] = "Iran", ["YE"] = "Yaman",
        ["PS"] = "Palestina", ["EG"] = "Mesir", ["TR"] = "Turki", ["IL"] = "Israel",
        ["US"] = "Amerika Serikat", ["CA"] = "Kanada", ["MX"] = "Meksiko", ["BR"] = "Brasil",
        ["AR"] = "Argentina", ["CL"] = "Cile", ["PE"] = "Peru", ["CO"] = "Kolombia",
        ["GB"] = "Inggris", ["IE"] = "Irlandia", ["NL"] = "Belanda", ["BE"] = "Belgia",
        ["DE"] = "Jerman", ["FR"] = "Prancis", ["IT"] = "Italia", ["ES"] = "Spanyol",
        ["PT"] = "Portugal", ["CH"] = "Swiss", ["AT"] = "Austria", ["SE"] = "Swedia",
        ["NO"] = "Norwegia", ["DK"] = "Denmark", ["FI"] = "Finlandia", ["PL"] = "Polandia",
        ["CZ"] = "Ceko", ["GR"] = "Yunani", ["HU"] = "Hungaria", ["RO"] = "Rumania",
        ["BG"] = "Bulgaria", ["RU"] = "Rusia", ["UA"] = "Ukraina", ["ZA"] = "Afrika Selatan",
        ["NG"] = "Nigeria", ["KE"] = "Kenya", ["ET"] = "Etiopia", ["MA"] = "Maroko",
        ["DZ"] = "Aljazair", ["TN"] = "Tunisia", ["LY"] = "Libya", ["SD"] = "Sudan",
        ["KZ"] = "Kazakhstan", ["UZ"] = "Uzbekistan", ["AF"] = "Afganistan", ["HK"] = "Hong Kong",
        ["TW"] = "Taiwan", ["MO"] = "Makau"
    };

    /// <summary>A city record in the global offline dataset with precomputed search keys.</summary>
    private sealed class OfflineCity
    {
        internal readonly string CityName;
        internal readonly string RegionName;
        internal readonly string CountryName;
        internal readonly double Latitude;
        internal readonly double Longitude;
        internal readonly string CountryCode;
        internal readonly int? ElevationMeters;
        internal readonly string? ElevationSource;
        internal readonly string FeatureCode;
        internal readonly long Population;
        internal readonly string AliasSearchText;
        internal readonly string TimeZoneId;
        internal readonly string SearchName;
        internal readonly string ContextSearchText;
        internal readonly ulong WordPrefixMask;

        internal OfflineCity(
            string cityName,
            string regionName,
            string countryName,
            double latitude,
            double longitude,
            string countryCode,
            int? elevationMeters,
            string? elevationSource,
            string featureCode,
            long population,
            string aliasSearchText,
            string timeZoneId,
            string searchName,
            string contextSearchText,
            ulong wordPrefixMask)
        {
            CityName = cityName;
            RegionName = regionName;
            CountryName = countryName;
            Latitude = latitude;
            Longitude = longitude;
            CountryCode = countryCode;
            ElevationMeters = elevationMeters;
            ElevationSource = elevationSource;
            FeatureCode = featureCode;
            Population = population;
            AliasSearchText = aliasSearchText;
            TimeZoneId = timeZoneId;
            SearchName = searchName;
            ContextSearchText = contextSearchText;
            WordPrefixMask = wordPrefixMask;
        }
    }

    /// <summary>A compact Indonesian place record; regency and province are interned.</summary>
    private struct IndonesiaPlace
    {
        internal const int UnknownElevation = int.MinValue;
        internal string Name;
        internal ushort RegencyId;
        internal byte ProvinceId;
        internal double Latitude;
        internal double Longitude;
        internal int ElevationMeters;
        internal string? ElevationSource;
        internal string FeatureCode;
        internal long Population;
        internal string DistrictSearch;
        internal string RegionCodeSearch;
        internal string TimeZoneId;
        internal string SearchName;
        internal string AliasSearchText;
        internal ulong WordPrefixMask;
    }

    private sealed record SearchCandidate(int Rank, long Population, string DisplayName, OfflineLocationSuggestion Suggestion);
}

/// <summary>A settlement suggestion returned by search.</summary>
internal sealed record OfflineLocationSuggestion(
    string CityName,
    string RegionName,
    string CountryName,
    string CountryCode,
    string DisplayName,
    double Latitude,
    double Longitude,
    int? ElevationMeters,
    string? ElevationSource = null,
    string? TimeZoneId = null);

/// <summary>The result of a nearest-settlement lookup.</summary>
internal sealed record OfflineLocationResult(
    string CityName,
    string RegionName,
    string CountryName,
    string CountryCode,
    string DisplayName,
    double DistanceKm,
    int? ElevationMeters,
    string? RegencyName = null,
    bool IsIndonesiaLayer = false,
    string? ElevationSource = null,
    string? TimeZoneId = null);
