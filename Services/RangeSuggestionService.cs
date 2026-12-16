using System.Text.RegularExpressions;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services;

public sealed class RangeSuggestionService : IRangeSuggestionService
{
    private const int WorldwideContinentThreshold = 4;
    private const int MaximumSuggestedTextCountries = 8;
    private const int MaximumWarningNames = 5;
    private static readonly HashSet<string> SoutheastAsianCountryCodes = new(StringComparer.Ordinal)
    {
        "BN", "KH", "ID", "LA", "MY", "MM", "PH", "SG", "TH", "TL", "VN"
    };

    private const string GbifCaution =
        "GBIF records come from observations and are only a rough guide to where the animal lives.";

    private static readonly IReadOnlyDictionary<int, string> FaoOceanAreas = new Dictionary<int, string>
    {
        [18] = "arctic ocean",
        [21] = "atlantic ocean",
        [27] = "atlantic ocean",
        [31] = "atlantic ocean",
        [34] = "atlantic ocean",
        [37] = "atlantic ocean",
        [41] = "atlantic ocean",
        [47] = "atlantic ocean",
        [48] = "southern ocean",
        [51] = "indian ocean",
        [57] = "indian ocean",
        [58] = "southern ocean",
        [61] = "pacific ocean",
        [67] = "pacific ocean",
        [71] = "pacific ocean",
        [77] = "pacific ocean",
        [81] = "pacific ocean",
        [87] = "pacific ocean",
        [88] = "southern ocean"
    };

    private readonly GbifClient _gbifClient;
    private readonly IIucnRedListClient _iucnClient;
    private readonly ILogger<RangeSuggestionService> _logger;

    private readonly IMemoryCache _memoryCache;
    private readonly IRangeDatasetStore _rangeDatasetStore;
    private readonly RangeSettings _settings;
    private readonly WormsClient _wormsClient;

    public RangeSuggestionService(IMemoryCache memoryCache, IRangeDatasetStore rangeDatasetStore,
        GbifClient gbifClient, IIucnRedListClient iucnClient, WormsClient wormsClient,
        IOptions<RangeSettings> settings, ILogger<RangeSuggestionService> logger)
    {
        _memoryCache = memoryCache;
        _rangeDatasetStore = rangeDatasetStore;
        _gbifClient = gbifClient;
        _iucnClient = iucnClient;
        _wormsClient = wormsClient;
        _settings = settings.Value;
        _logger = logger;
    }

    public async Task<RangeSuggestionResult> GetSuggestionAsync(WikipediaImportResult import,
        bool iucnTokenConfigured, CancellationToken cancellationToken = default)
    {
        var sourcesTried = new List<RangeSourceTried>();
        if (!_settings.Enabled)
        {
            return new RangeSuggestionResult(null, sourcesTried);
        }

        using var overallBudget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        overallBudget.CancelAfter(TimeSpan.FromSeconds(20));
        try
        {
            var iucnSuggestion = await TryIucnAsync(import, iucnTokenConfigured, sourcesTried, overallBudget.Token,
                cancellationToken);
            if (iucnSuggestion is not null)
            {
                return new RangeSuggestionResult(iucnSuggestion, sourcesTried);
            }

            foreach (var datasetKey in DatasetsForClass(import.TaxonomicClass))
            {
                overallBudget.Token.ThrowIfCancellationRequested();
                var match = await TryDatasetAsync(datasetKey, import.ScientificName, sourcesTried,
                    overallBudget.Token, cancellationToken);
                if (match is null)
                {
                    continue;
                }

                var datasetSource = new RangeSourceTried
                {
                    Source = datasetKey,
                    Outcome = "found",
                    Reason = "Trusted dataset has range rows"
                };
                sourcesTried.Add(datasetSource);
                var countries = ConvertCountries(match.Countries.Select(country =>
                    new RangeSourceCountry(country.CountryName, country.CountryCode)), out var unresolvedCount);
                var warnings = new List<string>();
                AddUnresolvedWarning(warnings, unresolvedCount);
                if (datasetKey == "sealifebase_range")
                {
                    countries = await ApplyWormsExclusionsAsync(import.ScientificName, countries, warnings,
                        sourcesTried, overallBudget.Token, cancellationToken);
                }

                if (countries.Count == 0)
                {
                    datasetSource.Outcome = "nothing";
                    datasetSource.Reason = "No countries remained after filtering";
                    continue;
                }

                var attribution = new RangeSuggestionAttribution
                {
                    LicenceName = match.LicenceName,
                    LicenceUrl = match.LicenceUrl,
                    Citation = match.Citation,
                    NonCommercialOnly = match.NonCommercialOnly
                };
                if (datasetKey == "sealifebase_range" &&
                    sourcesTried.Any(source => source.Source == "worms" &&
                                               (source.Outcome == "found" ||
                                                source.Reason == "No introduced populations were listed")))
                {
                    attribution.SupplementalSources.Add(new RangeSuggestionAttributionSource
                    {
                        Label = "WoRMS distribution check",
                        SourceUrl = "https://www.marinespecies.org",
                        LicenceName = "CC BY 4.0",
                        LicenceUrl = "https://creativecommons.org/licenses/by/4.0/",
                        Citation = "WoRMS Editorial Board (2026). World Register of Marine Species. " +
                                   "https://doi.org/10.14284/170."
                    });
                }

                var suggestion = BuildSuggestion("dataset", datasetKey, match.DisplayName, match.SourceUrl,
                    "Native or endemic distribution records", countries, attribution, warnings);
                return new RangeSuggestionResult(suggestion, sourcesTried);
            }

            if (IsClass(import.TaxonomicClass, "amphibian"))
            {
                sourcesTried.Add(new RangeSourceTried
                {
                    Source = "amphibiaweb",
                    Outcome = "skipped",
                    Reason = "not available for automated access"
                });
            }

            var gbifSuggestion = await TryGbifAsync(import.ScientificName, sourcesTried, overallBudget.Token,
                cancellationToken);
            return new RangeSuggestionResult(gbifSuggestion, sourcesTried);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning("Range suggestion lookup exceeded its time budget");
            return new RangeSuggestionResult(null, sourcesTried);
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Range suggestion lookup failed ({ExceptionType})", exception.GetType().Name);
            return new RangeSuggestionResult(null, sourcesTried);
        }
    }

    private async Task<RangeSuggestion?> TryIucnAsync(WikipediaImportResult import, bool tokenConfigured,
        List<RangeSourceTried> sourcesTried, CancellationToken overallToken, CancellationToken requestToken)
    {
        if (import.IucnAssessmentId is not { } assessmentId)
        {
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "iucn",
                Outcome = "not_applicable",
                Reason = "No selected IUCN assessment"
            });
            return null;
        }

        if (!tokenConfigured)
        {
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "iucn",
                Outcome = "unavailable",
                Reason = "IUCN token is not configured"
            });
            return null;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(overallToken);
        budget.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _settings.IucnTimeoutSeconds)));
        try
        {
            var result = await GetCachedAssessmentAsync(assessmentId, budget.Token);
            if (result.Outcome != IucnApiOutcome.Found || result.Value is null)
            {
                sourcesTried.Add(new RangeSourceTried
                {
                    Source = "iucn",
                    Outcome = result.Outcome == IucnApiOutcome.NotFound ? "nothing" : "unavailable",
                    Reason = result.Outcome == IucnApiOutcome.NotFound
                        ? "No assessment range was available"
                        : "Assessment range was unavailable"
                });
                return null;
            }

            var eligible = result.Value.Locations.Where(location =>
                    string.Equals(location.Origin, "Native", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(location.Presence, "Extant", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var belowCountryCount = 0;
            var countries = new List<RangeSourceCountry>();
            foreach (var location in eligible)
            {
                if (RangeCountryCatalog.TryGetByCode(location.Code, out var country))
                {
                    countries.Add(new RangeSourceCountry(country.Name, country.Code, location.IsEndemic));
                }
                else
                {
                    belowCountryCount++;
                }
            }

            var normalizedCountries = ConvertCountries(countries, out var unresolvedCount);
            if (normalizedCountries.Count == 0)
            {
                sourcesTried.Add(new RangeSourceTried
                {
                    Source = "iucn",
                    Outcome = "nothing",
                    Reason = "No native, extant country locations were available"
                });
                return null;
            }

            var warnings = new List<string>();
            AddUnresolvedWarning(warnings, unresolvedCount);
            warnings.Add(
                "IUCN Red List terms prohibit commercial use and redistribution; review terms before publication.");
            if (belowCountryCount > 0)
            {
                warnings.Add($"{belowCountryCount} IUCN locations below country level were not used");
            }

            var oceanAreas = result.Value.Faos
                .Select(fao => int.TryParse(fao.Code, out var code) && FaoOceanAreas.TryGetValue(code, out var area)
                    ? area
                    : null)
                .Where(area => area is not null)
                .Select(area => area!)
                .Distinct(StringComparer.Ordinal)
                .ToArray();
            var keptLocationsAreEndemic = countries.Count > 0 && countries.All(country => country.IsEndemic == true);
            var detail = $"Native, Extant; {eligible.Length} locations" +
                         (result.Value.YearPublished is { } year ? $"; assessment {year}" : string.Empty);
            var citation = import.IucnRedListVersion is { Length: > 0 } version
                ? $"IUCN {version.Split('-', 2)[0]}. IUCN Red List of Threatened Species. " +
                  $"Version {version} <www.iucnredlist.org>"
                : "IUCN Red List of Threatened Species.";
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "iucn",
                Outcome = "found",
                Reason = "Native, extant country locations"
            });
            return BuildSuggestion("iucn", null, "IUCN Red List", result.Value.Url, detail, normalizedCountries,
                new RangeSuggestionAttribution
                {
                    LicenceName = "IUCN Red List terms of use (non-commercial; no reposting or redistribution)",
                    LicenceUrl = "https://www.iucnredlist.org/terms/terms-of-use",
                    Citation = citation,
                    NonCommercialOnly = true
                }, warnings, oceanAreas, keptLocationsAreEndemic);
        }
        catch (OperationCanceledException) when (requestToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (overallToken.IsCancellationRequested)
        {
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "iucn",
                Outcome = "unavailable",
                Reason = "Overall range lookup timed out"
            });
            throw;
        }
        catch (OperationCanceledException) when (!overallToken.IsCancellationRequested)
        {
            _logger.LogWarning("IUCN assessment range lookup exceeded its time budget");
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "iucn",
                Outcome = "unavailable",
                Reason = "Assessment range lookup timed out"
            });
            return null;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("IUCN assessment range lookup failed ({ExceptionType})", exception.GetType().Name);
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "iucn",
                Outcome = "unavailable",
                Reason = "Assessment range was unavailable"
            });
            return null;
        }
    }

    private async Task<IucnApiResult<IucnAssessmentRangeData>> GetCachedAssessmentAsync(int assessmentId,
        CancellationToken cancellationToken)
    {
        var cacheKey = $"range-iucn-assessment:{assessmentId}";
        if (_memoryCache.TryGetValue(cacheKey, out IucnAssessmentRangeData? cached) && cached is not null)
        {
            return new IucnApiResult<IucnAssessmentRangeData>(IucnApiOutcome.Found, cached);
        }

        var result = await _iucnClient.GetAssessmentAsync(assessmentId, cancellationToken);
        if (result.Outcome == IucnApiOutcome.Found && result.Value is not null && _settings.CacheHours > 0)
        {
            _memoryCache.Set(cacheKey, result.Value, TimeSpan.FromHours(_settings.CacheHours));
        }

        return result;
    }

    private async Task<RangeDatasetMatch?> TryDatasetAsync(string datasetKey, string? scientificName,
        List<RangeSourceTried> sourcesTried, CancellationToken cancellationToken, CancellationToken requestToken)
    {
        if (string.IsNullOrWhiteSpace(scientificName))
        {
            sourcesTried.Add(new RangeSourceTried
            {
                Source = datasetKey,
                Outcome = "not_applicable",
                Reason = "No scientific name was available"
            });
            return null;
        }

        try
        {
            var lookup = await _rangeDatasetStore.FindByScientificNameAsync(datasetKey, scientificName,
                cancellationToken);
            if (!lookup.Available)
            {
                sourcesTried.Add(new RangeSourceTried
                {
                    Source = datasetKey,
                    Outcome = "unavailable",
                    Reason = "Range dataset storage was unavailable"
                });
            }
            else if (lookup.Match is null)
            {
                sourcesTried.Add(new RangeSourceTried
                {
                    Source = datasetKey,
                    Outcome = "nothing",
                    Reason = "No range rows were found for this species"
                });
            }

            return lookup.Match;
        }
        catch (OperationCanceledException) when (requestToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            sourcesTried.Add(new RangeSourceTried
            {
                Source = datasetKey,
                Outcome = "unavailable",
                Reason = "Overall range lookup timed out"
            });
            throw;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning("Range dataset lookup exceeded its time budget");
            sourcesTried.Add(new RangeSourceTried
            {
                Source = datasetKey,
                Outcome = "unavailable",
                Reason = "Range dataset was unavailable"
            });
            return null;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Range dataset lookup failed ({ExceptionType})", exception.GetType().Name);
            sourcesTried.Add(new RangeSourceTried
            {
                Source = datasetKey,
                Outcome = "unavailable",
                Reason = "Range dataset was unavailable"
            });
            return null;
        }
    }

    private async Task<List<RangeSuggestionCountry>> ApplyWormsExclusionsAsync(string? scientificName,
        List<RangeSuggestionCountry> countries, List<string> warnings, List<RangeSourceTried> sourcesTried,
        CancellationToken overallToken, CancellationToken requestToken)
    {
        if (string.IsNullOrWhiteSpace(scientificName))
        {
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "worms",
                Outcome = "not_applicable",
                Reason = "No scientific name was available"
            });
            return countries;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(overallToken);
        budget.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _settings.WormsTimeoutSeconds)));
        try
        {
            var result = await _wormsClient.GetDistributionsAsync(scientificName, budget.Token);
            if (!result.Found)
            {
                sourcesTried.Add(new RangeSourceTried
                {
                    Source = "worms",
                    Outcome = "nothing",
                    Reason = "No accepted WoRMS match was available"
                });
                _logger.LogWarning("WoRMS has no accepted match for range filtering");
                return countries;
            }

            var alienRecords = result.Distributions.Where(distribution =>
                    distribution.EstablishmentMeans?.StartsWith("Alien", StringComparison.OrdinalIgnoreCase) == true)
                .ToArray();
            var nativeOrUnspecified = result.Distributions.Where(distribution =>
                    string.IsNullOrWhiteSpace(distribution.EstablishmentMeans) ||
                    distribution.EstablishmentMeans.StartsWith("Native", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var removedCountries = new List<string>();
            var filtered = countries.Where(country =>
            {
                var aliases = CountryAliases(country);
                var hasAlien = alienRecords.Any(distribution => MatchesCountry(distribution, aliases));
                var hasNativeOrUnspecified = nativeOrUnspecified.Any(distribution =>
                    MatchesCountry(distribution, aliases));
                if (hasAlien && !hasNativeOrUnspecified)
                {
                    removedCountries.Add(country.Name);
                    return false;
                }

                return true;
            }).ToList();

            if (alienRecords.Length > 0)
            {
                var alienPlaces = alienRecords
                    .Select(distribution => string.IsNullOrWhiteSpace(distribution.Locality)
                        ? distribution.HigherGeography
                        : distribution.Locality)
                    .Where(place => !string.IsNullOrWhiteSpace(place))
                    .Select(place => place!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                var shownAlienPlaces = alienPlaces.Take(3).ToArray();
                var removedNames = removedCountries.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var shownRemovedCountries = removedNames.Take(MaximumWarningNames - shownAlienPlaces.Length).ToArray();
                var placeText = JoinWarningNames(shownAlienPlaces, alienPlaces.Length);
                var removedText = removedNames.Length == 0
                    ? "none"
                    : JoinWarningNames(shownRemovedCountries, removedNames.Length);
                warnings.Add($"WoRMS lists introduced populations in: {placeText}; removed {removedText}.");
                sourcesTried.Add(new RangeSourceTried
                {
                    Source = "worms",
                    Outcome = "found",
                    Reason = "WoRMS introduced-population records were checked"
                });
            }
            else
            {
                _logger.LogWarning("WoRMS has no introduced distribution records; retaining SeaLifeBase countries");
                sourcesTried.Add(new RangeSourceTried
                {
                    Source = "worms",
                    Outcome = "nothing",
                    Reason = "No introduced populations were listed"
                });
            }

            return filtered;
        }
        catch (OperationCanceledException) when (requestToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (overallToken.IsCancellationRequested)
        {
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "worms",
                Outcome = "unavailable",
                Reason = "Overall range lookup timed out"
            });
            throw;
        }
        catch (OperationCanceledException) when (!overallToken.IsCancellationRequested)
        {
            _logger.LogWarning("WoRMS range lookup exceeded its time budget");
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "worms",
                Outcome = "unavailable",
                Reason = "WoRMS introduction data was unavailable"
            });
            return countries;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("WoRMS range lookup failed ({ExceptionType})", exception.GetType().Name);
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "worms",
                Outcome = "unavailable",
                Reason = "WoRMS introduction data was unavailable"
            });
            return countries;
        }
    }

    private async Task<RangeSuggestion?> TryGbifAsync(string? scientificName, List<RangeSourceTried> sourcesTried,
        CancellationToken overallToken, CancellationToken requestToken)
    {
        if (string.IsNullOrWhiteSpace(scientificName))
        {
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "gbif",
                Outcome = "not_applicable",
                Reason = "No scientific name was available"
            });
            return null;
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(overallToken);
        budget.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _settings.GbifTimeoutSeconds)));
        try
        {
            var result = await _gbifClient.FindRangeAsync(scientificName, _settings.GbifMinRecordsPerCountry,
                _settings.GbifMinShare, budget.Token);
            if (result is null || !result.TaxonAccepted || result.Countries.Count == 0)
            {
                sourcesTried.Add(new RangeSourceTried
                {
                    Source = "gbif",
                    Outcome = "nothing",
                    Reason = "No eligible GBIF country distributions were available"
                });
                return null;
            }

            var countries = ConvertCountries(result.Countries, out var unresolvedCount);
            if (countries.Count == 0)
            {
                sourcesTried.Add(new RangeSourceTried
                {
                    Source = "gbif",
                    Outcome = "nothing",
                    Reason = "No eligible GBIF country distributions were available"
                });
                return null;
            }

            var warnings = new List<string> { GbifCaution };
            AddUnresolvedWarning(warnings, unresolvedCount);
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "gbif",
                Outcome = "found",
                Reason = result.UsedOccurrences ? "Filtered occurrence country counts" : "Checklist distributions"
            });
            return BuildSuggestion("gbif", null, "GBIF", result.SourceUrl, result.Detail, countries,
                new RangeSuggestionAttribution
                {
                    LicenceName = "Data publisher licences vary (CC0, CC BY or CC BY-NC)",
                    LicenceUrl = "https://www.gbif.org/terms",
                    Citation = "GBIF.org",
                    NonCommercialOnly = false
                }, warnings);
        }
        catch (OperationCanceledException) when (requestToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException) when (overallToken.IsCancellationRequested)
        {
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "gbif",
                Outcome = "unavailable",
                Reason = "Overall range lookup timed out"
            });
            throw;
        }
        catch (OperationCanceledException) when (!overallToken.IsCancellationRequested)
        {
            _logger.LogWarning("GBIF range lookup exceeded its time budget");
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "gbif",
                Outcome = "unavailable",
                Reason = "GBIF range lookup timed out"
            });
            return null;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("GBIF range lookup failed ({ExceptionType})", exception.GetType().Name);
            sourcesTried.Add(new RangeSourceTried
            {
                Source = "gbif",
                Outcome = "unavailable",
                Reason = "GBIF range data was unavailable"
            });
            return null;
        }
    }

    private static List<RangeSuggestionCountry> ConvertCountries(IEnumerable<RangeSourceCountry> rawCountries,
        out int unresolvedCount)
    {
        var countries = new List<RangeSuggestionCountry>();
        foreach (var rawCountry in rawCountries)
        {
            if (RangeCountryCatalog.TryResolve(rawCountry.Code, rawCountry.Name, out var country))
            {
                countries.Add(new RangeSuggestionCountry(country.Name, country.Continent, rawCountry.IsEndemic,
                    country.Code));
                continue;
            }

            var displayName = EndemicRangeNormalizer.Normalize(rawCountry.Name);
            if (string.IsNullOrWhiteSpace(displayName))
            {
                continue;
            }

            countries.Add(new RangeSuggestionCountry(displayName, null, rawCountry.IsEndemic, null));
        }

        var normalized = countries
            .GroupBy(country => country.Name, StringComparer.OrdinalIgnoreCase)
            .Select(group => group.First())
            .OrderBy(country => country.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(country => country.Name, StringComparer.Ordinal)
            .ToList();
        unresolvedCount = normalized.Count(country => country.Continent is null);
        return normalized;
    }

    private static RangeSuggestion BuildSuggestion(string sourceKind, string? datasetKey, string label,
        string? sourceUrl, string? detail, IReadOnlyList<RangeSuggestionCountry> countries,
        RangeSuggestionAttribution attribution, List<string> warnings, IEnumerable<string>? additionalAreas = null,
        bool allIucnLocationsEndemic = false)
    {
        var continents = countries.Select(country => country.Continent)
            .Where(continent => continent is not null)
            .Select(continent => continent!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        var areaIds = countries.Select(AreaForCountry)
            .Where(area => area is not null)
            .Select(area => area!)
            .ToHashSet(StringComparer.Ordinal);
        if (additionalAreas is not null)
        {
            areaIds.UnionWith(additionalAreas.Where(RangeAreaCatalog.IsAllowed));
        }

        if (continents.Length >= WorldwideContinentThreshold)
        {
            areaIds.Add("worldwide");
        }

        if (areaIds.Count > RangeAreaCatalog.MaxPerAnimal)
        {
            areaIds = new HashSet<string>(["worldwide"], StringComparer.Ordinal);
        }

        var areas = RangeAreaCatalog.Areas.Where(area => areaIds.Contains(area.Id))
            .Select(area => area.Id)
            .ToList();
        var countryNames = countries.Select(country => country.Name)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(country => country, StringComparer.OrdinalIgnoreCase)
            .ThenBy(country => country, StringComparer.Ordinal)
            .ToList();
        var endemicHint = countryNames.Count is >= 1 and <= 3 || (allIucnLocationsEndemic && countryNames.Count <= 6);
        var suggestedKind = endemicHint ? RangeKindCatalog.EndemicTo : RangeKindCatalog.FoundIn;
        var suggestedRegion = BuildSuggestedRegion(countryNames, suggestedKind);

        return new RangeSuggestion
        {
            SourceKind = sourceKind,
            DatasetKey = datasetKey,
            Label = label,
            SourceUrl = sourceUrl,
            Detail = detail,
            Countries = countryNames,
            CountryCount = countryNames.Count,
            Areas = areas,
            SuggestedRangeKind = suggestedKind,
            SuggestedRangeRegion = suggestedRegion,
            Warnings = warnings.Distinct(StringComparer.Ordinal).ToList(),
            Attribution = attribution
        };
    }

    private static string? AreaForCountry(RangeSuggestionCountry country)
    {
        if (country.Continent == "oceania")
        {
            return country.Code switch
            {
                "AU" or "NF" or "CX" or "CC" => "australia",
                "NZ" => "new zealand",
                "PG" => "new guinea",
                _ => "pacific islands"
            };
        }

        if (country.Continent == "asia")
        {
            return country.Code is not null && SoutheastAsianCountryCodes.Contains(country.Code)
                ? "southeast asia"
                : "asia";
        }

        return country.Continent;
    }

    private static string? BuildSuggestedRegion(IReadOnlyList<string> countries, string rangeKind)
    {
        if (countries.Count == 0 || countries.Count > MaximumSuggestedTextCountries)
        {
            return null;
        }

        string joined;
        if (countries.Count == 1)
        {
            joined = countries[0];
        }
        else if (countries.Count == 2)
        {
            joined = $"{countries[0]} and {countries[1]}";
        }
        else
        {
            joined = $"{string.Join(", ", countries.Take(countries.Count - 1))} and {countries[^1]}";
        }

        var normalized = EndemicRangeNormalizer.Normalize(joined);
        var maximumLength = rangeKind == RangeKindCatalog.EndemicTo
            ? RangeKindCatalog.MaxEndemicRangeLength
            : 255;
        return normalized is not null && normalized.Length <= maximumLength ? normalized : null;
    }

    private static void AddUnresolvedWarning(List<string> warnings, int count)
    {
        if (count > 0)
        {
            warnings.Add($"{count} country names could not be resolved to the country catalog");
        }
    }

    private static string JoinWarningNames(IReadOnlyList<string> names, int totalCount)
    {
        if (names.Count == 0)
        {
            return "unspecified areas";
        }

        var text = string.Join(", ", names);
        return totalCount > names.Count ? $"{text} (and {totalCount - names.Count} more)" : text;
    }

    private static IReadOnlyList<string> CountryAliases(RangeSuggestionCountry country)
    {
        if (country.Code is not null && RangeCountryCatalog.TryGetByCode(country.Code, out var catalogCountry))
        {
            return new[] { catalogCountry.Name }.Concat(catalogCountry.Aliases).ToArray();
        }

        return [country.Name];
    }

    private static bool MatchesCountry(WormsDistribution distribution, IReadOnlyList<string> aliases)
    {
        var text = $"{distribution.Locality} {distribution.HigherGeography}";
        return aliases.Any(alias => Regex.IsMatch(text,
            $"(?<![\\p{{L}}\\p{{N}}]){Regex.Escape(alias)}(?![\\p{{L}}\\p{{N}}])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
    }

    private static IReadOnlyList<string> DatasetsForClass(string? taxonomicClass)
    {
        if (IsClass(taxonomicClass, "mammal"))
        {
            return ["mdd", "sealifebase_range"];
        }

        if (IsClass(taxonomicClass, "fish"))
        {
            return ["fishbase_range", "sealifebase_range"];
        }

        if (IsClass(taxonomicClass, "bird") || IsClass(taxonomicClass, "reptile") ||
            IsClass(taxonomicClass, "invertebrate"))
        {
            return ["sealifebase_range"];
        }

        return [];
    }

    private static bool IsClass(string? actual, string expected)
    {
        return string.Equals(actual?.Trim(), expected, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record RangeSuggestionCountry(string Name, string? Continent, bool? IsEndemic, string? Code);
}