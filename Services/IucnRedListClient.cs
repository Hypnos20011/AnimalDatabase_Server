using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services;

public sealed class IucnRedListClient : IIucnRedListClient
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan DefaultRetryAfter = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaximumRetryAfter = TimeSpan.FromMinutes(5);
    private readonly IucnUnauthorizedBreaker _breaker;
    private readonly IIucnDelay _delay;
    private readonly HttpClient _httpClient;
    private readonly IucnRequestGate _requestGate;
    private readonly IucnSettings _settings;
    private readonly TimeProvider _timeProvider;

    public IucnRedListClient(HttpClient httpClient, IOptions<IucnSettings> settings,
        IucnRequestGate requestGate, IucnUnauthorizedBreaker breaker, IIucnDelay delay, TimeProvider timeProvider)
    {
        _httpClient = httpClient;
        _settings = settings.Value;
        _requestGate = requestGate;
        _breaker = breaker;
        _delay = delay;
        _timeProvider = timeProvider;
    }

    public Task<IucnApiResult<string>> GetRedListVersionAsync(CancellationToken cancellationToken = default)
    {
        return SendAsync("api/v4/information/red_list_version", ParseVersion, cancellationToken);
    }

    public Task<IucnApiResult<IucnTaxonData>> GetTaxonBySisIdAsync(int sisId,
        CancellationToken cancellationToken = default)
    {
        return SendAsync($"api/v4/taxa/sis/{sisId}", ParseTaxon, cancellationToken);
    }

    public Task<IucnApiResult<IucnAssessmentRangeData>> GetAssessmentAsync(int assessmentId,
        CancellationToken cancellationToken = default)
    {
        return SendAsync($"api/v4/assessment/{assessmentId}", ParseAssessmentRange, cancellationToken);
    }

    public Task<IucnApiResult<IucnTaxonData>> FindTaxonByScientificNameAsync(string scientificName,
        CancellationToken cancellationToken = default)
    {
        if (!IucnScientificName.TryParse(scientificName, out var name))
        {
            return Task.FromResult(new IucnApiResult<IucnTaxonData>(IucnApiOutcome.NotFound));
        }

        var query = $"genus_name={Uri.EscapeDataString(name!.GenusName)}" +
                    $"&species_name={Uri.EscapeDataString(name.SpeciesName)}";
        if (name.InfraName is not null)
        {
            query += $"&infra_name={Uri.EscapeDataString(name.InfraName)}";
        }

        return SendAsync($"api/v4/taxa/scientific_name?{query}", ParseTaxon, cancellationToken);
    }

    private async Task<IucnApiResult<T>> SendAsync<T>(string relativeUri, Func<JsonElement, T?> parse,
        CancellationToken cancellationToken)
    {
        if (!_settings.TokenConfigured)
        {
            return new IucnApiResult<T>(IucnApiOutcome.Unavailable);
        }

        if (_breaker.IsOpen)
        {
            return new IucnApiResult<T>(IucnApiOutcome.Unauthorized);
        }

        for (var attempt = 0; attempt < 2; attempt++)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, relativeUri);
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                var authorization = string.Equals(_settings.AuthScheme, "Bearer", StringComparison.OrdinalIgnoreCase)
                    ? $"Bearer {_settings.ApiToken}"
                    : _settings.ApiToken;
                request.Headers.TryAddWithoutValidation("Authorization", authorization);

                await using var lease = await _requestGate.EnterAsync(cancellationToken);
                if (_breaker.IsOpen)
                {
                    return new IucnApiResult<T>(IucnApiOutcome.Unauthorized);
                }

                using var response = await _httpClient.SendAsync(request, cancellationToken);
                if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    _breaker.Open();
                    return new IucnApiResult<T>(IucnApiOutcome.Unauthorized);
                }

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    return new IucnApiResult<T>(IucnApiOutcome.NotFound);
                }

                if ((int)response.StatusCode == 429)
                {
                    if (attempt == 0)
                    {
                        await _delay.DelayAsync(GetRetryAfter(response), cancellationToken);
                        continue;
                    }

                    return new IucnApiResult<T>(IucnApiOutcome.RateLimited);
                }

                if ((int)response.StatusCode >= 500 || response.StatusCode == HttpStatusCode.RequestTimeout)
                {
                    if (attempt == 0)
                    {
                        await _delay.DelayAsync(RetryDelay, cancellationToken);
                        continue;
                    }

                    return new IucnApiResult<T>(IucnApiOutcome.Unavailable);
                }

                if (!response.IsSuccessStatusCode)
                {
                    return new IucnApiResult<T>(IucnApiOutcome.Unavailable);
                }

                var body = await response.Content.ReadAsStringAsync(cancellationToken);
                using var document = JsonDocument.Parse(body);
                var value = parse(document.RootElement);
                return value is null
                    ? new IucnApiResult<T>(IucnApiOutcome.Unavailable)
                    : new IucnApiResult<T>(IucnApiOutcome.Found, value);
            }
            catch (JsonException)
            {
                return new IucnApiResult<T>(IucnApiOutcome.Unavailable);
            }
            catch (HttpRequestException)
            {
                if (attempt == 0)
                {
                    await _delay.DelayAsync(RetryDelay, cancellationToken);
                    continue;
                }

                return new IucnApiResult<T>(IucnApiOutcome.Unavailable);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                if (attempt == 0)
                {
                    await _delay.DelayAsync(RetryDelay, cancellationToken);
                    continue;
                }

                return new IucnApiResult<T>(IucnApiOutcome.Unavailable);
            }
        }

        return new IucnApiResult<T>(IucnApiOutcome.Unavailable);
    }

    private TimeSpan GetRetryAfter(HttpResponseMessage response)
    {
        var retryAfter = response.Headers.RetryAfter;
        var wait = retryAfter?.Delta;
        if (wait is null && retryAfter?.Date is { } retryAt)
        {
            wait = retryAt - _timeProvider.GetUtcNow();
        }

        var capped = wait ?? DefaultRetryAfter;
        if (capped < TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return capped > MaximumRetryAfter ? MaximumRetryAfter : capped;
    }

    private static string? ParseVersion(JsonElement root)
    {
        return root.ValueKind == JsonValueKind.Object && root.TryGetProperty("red_list_version", out var version)
                                                      && version.ValueKind == JsonValueKind.String
            ? version.GetString()
            : null;
    }

    private static IucnTaxonData? ParseTaxon(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var taxon = root.TryGetProperty("taxon", out var taxonElement) &&
                    taxonElement.ValueKind == JsonValueKind.Object
            ? taxonElement
            : default;
        int? sisId = taxon.ValueKind == JsonValueKind.Object && taxon.TryGetProperty("sis_id", out var id)
                                                             && id.TryGetInt32(out var parsedId)
            ? parsedId
            : null;
        var scientificName = GetString(taxon, "scientific_name");
        var kingdomName = GetString(taxon, "kingdom_name");
        var assessments = new List<IucnAssessmentData>();
        if (root.TryGetProperty("assessments", out var assessmentArray)
            && assessmentArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var assessment in assessmentArray.EnumerateArray())
            {
                if (assessment.ValueKind == JsonValueKind.Object)
                {
                    assessments.Add(ParseAssessment(assessment));
                }
            }
        }

        return new IucnTaxonData(sisId, scientificName, kingdomName, assessments);
    }

    private static IucnAssessmentData ParseAssessment(JsonElement assessment)
    {
        int? assessmentId = assessment.TryGetProperty("assessment_id", out var id)
                            && id.TryGetInt32(out var parsedId)
            ? parsedId
            : null;
        var yearPublished = GetStringOrNumber(assessment, "year_published");
        var latest = assessment.TryGetProperty("latest", out var latestElement)
                     && latestElement.ValueKind == JsonValueKind.True;
        var possiblyExtinct = assessment.TryGetProperty("possibly_extinct", out var extinctElement)
                              && extinctElement.ValueKind == JsonValueKind.True;
        var category = GetString(assessment, "red_list_category_code");
        var dateText = GetString(assessment, "assessment_date");
        DateTimeOffset? assessmentDate = DateTimeOffset.TryParse(dateText, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal, out var parsedDate)
            ? parsedDate
            : null;
        var scopes = new List<string>();
        if (assessment.TryGetProperty("scopes", out var scopesElement) &&
            scopesElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var scope in scopesElement.EnumerateArray())
            {
                if (scope.ValueKind == JsonValueKind.Object && scope.TryGetProperty("code", out var code))
                {
                    var value = code.ValueKind == JsonValueKind.String ? code.GetString() : code.GetRawText();
                    if (!string.IsNullOrWhiteSpace(value))
                    {
                        scopes.Add(value);
                    }
                }
            }
        }

        return new IucnAssessmentData(assessmentId, yearPublished, latest, possiblyExtinct, category,
            assessmentDate, scopes);
    }

    private static IucnAssessmentRangeData? ParseAssessmentRange(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var assessmentId = GetInt32(root, "assessment_id");
        var yearPublished = GetInt32(root, "year_published");
        if (yearPublished is null && GetString(root, "year_published") is { } yearText &&
            int.TryParse(yearText, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedYear))
        {
            yearPublished = parsedYear;
        }

        var url = GetString(root, "url");
        var locations = new List<IucnAssessmentLocation>();
        if (root.TryGetProperty("locations", out var locationsElement) &&
            locationsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var location in locationsElement.EnumerateArray())
            {
                if (location.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var description = location.TryGetProperty("description", out var descriptionElement) &&
                                  descriptionElement.ValueKind == JsonValueKind.Object
                    ? GetString(descriptionElement, "en")
                    : null;
                locations.Add(new IucnAssessmentLocation(GetBoolean(location, "is_endemic"),
                    GetString(location, "origin"), GetString(location, "presence"), GetString(location, "code"),
                    description));
            }
        }

        var faos = new List<IucnFaoArea>();
        if (root.TryGetProperty("faos", out var faosElement) && faosElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var fao in faosElement.EnumerateArray())
            {
                if (fao.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var description = fao.TryGetProperty("description", out var descriptionElement) &&
                                  descriptionElement.ValueKind == JsonValueKind.Object
                    ? GetString(descriptionElement, "en")
                    : null;
                faos.Add(new IucnFaoArea(GetString(fao, "code"), description));
            }
        }

        return new IucnAssessmentRangeData(assessmentId, yearPublished, url, locations, faos);
    }

    private static int? GetInt32(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) &&
               value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var parsed)
            ? parsed
            : null;
    }

    private static bool? GetBoolean(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            ? value.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            }
            : null;
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
                                                         && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static string? GetStringOrNumber(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value)
            ? value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : value.ValueKind == JsonValueKind.Number
                    ? value.GetRawText()
                    : null
            : null;
    }
}