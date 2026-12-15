using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public sealed class AiTextDraftService : IAiTextDrafts
{
    private const string NoSourcesMessage =
        "Couldn't find good scientific sources for this animal, so no draft was written.";

    private const string BusyMessage = "The AI service is busy right now. Try again in a minute.";
    private const string UnreadableMessage = "The AI answer couldn't be read. Try again.";

    private const string KeyRejectedMessage =
        "The AI service didn't accept the server's API key. Check ANTHROPIC_API_KEY.";

    private const string CreditMessage = "The AI account has no credit left or reached its monthly spend limit.";
    private const string GenericUpstreamMessage = "The AI service couldn't handle the request.";
    private const string TimeoutMessage = "The AI took too long. Try again.";
    private const int MaxSources = 8;

    private static readonly Regex
        WhitespacePattern = new(@"\s+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex CitationMarkerPattern =
        new(@"(?:\s*\[\d+\])+", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex CiteTagPattern = new(@"<cite\b[^>]*>.*?</cite\s*>|</?cite\b[^>]*>",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase | RegexOptions.Singleline);

    private static readonly Regex MarkdownPattern =
        new("[*_#`~]", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly Regex FunFactPrefixPattern = new(@"^(?:fun\s*fact\s*:|did\s+you\s+know(?:\?|\s*:)?)\s*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static readonly Regex ErrorTypePattern = new(@"^[a-z][a-z0-9_]{0,79}$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private readonly HttpClient _client;
    private readonly ILogger<AiTextDraftService> _logger;
    private readonly AnthropicSettings _settings;

    public AiTextDraftService(HttpClient client, AnthropicSettings settings, ILogger<AiTextDraftService> logger)
    {
        _client = client;
        _settings = settings;
        _logger = logger;
    }

    public async Task<AiTextDraftResponse> DraftAsync(AiTextDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        var timer = Stopwatch.StartNew();
        var stats = new DraftStats();
        var statusCode = StatusCodes.Status200OK;
        try
        {
            if (!_settings.KeyConfigured)
            {
                throw new AiDraftException(StatusCodes.Status503ServiceUnavailable,
                    "AI drafts aren't set up on the server yet.");
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _settings.TimeoutSeconds)));
            var messages = new List<object>
            {
                new { role = "user", content = BuildUserMessage(request) }
            };
            var citations = new List<Citation>();
            var searchResults = new List<Citation>();
            var searchErrorCount = 0;
            var searchResultCount = 0;
            var continuationCount = 0;

            while (true)
            {
                using var upstreamRequest = new HttpRequestMessage(HttpMethod.Post, "/v1/messages")
                {
                    Content = new StringContent(BuildRequestBody(messages), Encoding.UTF8, "application/json")
                };
                upstreamRequest.Headers.TryAddWithoutValidation("x-api-key", _settings.ApiKey);
                upstreamRequest.Headers.TryAddWithoutValidation("anthropic-version", _settings.ApiVersion);

                using var upstreamResponse = await _client.SendAsync(upstreamRequest,
                    HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                stats.Rounds++;
                if (!upstreamResponse.IsSuccessStatusCode)
                {
                    var errorBody = await upstreamResponse.Content.ReadAsStringAsync(timeout.Token);
                    throw MapUpstreamError(upstreamResponse.StatusCode, errorBody);
                }

                var responseBody = await upstreamResponse.Content.ReadAsStringAsync(timeout.Token);
                using var responseDocument = JsonDocument.Parse(responseBody);
                var responseRoot = responseDocument.RootElement;
                if (responseRoot.ValueKind != JsonValueKind.Object)
                {
                    throw Unreadable(StatusCodes.Status200OK);
                }

                AddUsage(responseRoot, stats);
                if (!responseRoot.TryGetProperty("content", out var content) ||
                    content.ValueKind != JsonValueKind.Array)
                {
                    throw Unreadable(StatusCodes.Status200OK);
                }

                var textBlockCount = 0;
                foreach (var block in content.EnumerateArray())
                {
                    if (block.ValueKind != JsonValueKind.Object || !block.TryGetProperty("type", out var type) ||
                        type.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    if (type.GetString() == "text")
                    {
                        textBlockCount++;
                        AddCitations(block, citations);
                    }
                    else if (type.GetString() == "web_search_tool_result")
                    {
                        if (IsSearchError(block))
                        {
                            searchErrorCount++;
                        }
                        else
                        {
                            searchResultCount++;
                            AddSearchResults(block, searchResults);
                        }
                    }
                }

                stats.CitationCount = citations.Count;
                stats.SearchResultCount = searchResults.Count;

                if (responseRoot.TryGetProperty("stop_reason", out var stopReasonElement) &&
                    stopReasonElement.ValueKind == JsonValueKind.String &&
                    stopReasonElement.GetString() == "pause_turn")
                {
                    if (continuationCount >= 2)
                    {
                        throw Unreadable(StatusCodes.Status200OK);
                    }

                    continuationCount++;
                    messages.Add(new { role = "assistant", content = content.Clone() });
                    continue;
                }

                if (!responseRoot.TryGetProperty("stop_reason", out stopReasonElement) ||
                    stopReasonElement.ValueKind != JsonValueKind.String || stopReasonElement.GetString() != "end_turn")
                {
                    if (textBlockCount == 0 && searchErrorCount > 0 && searchResultCount == 0)
                    {
                        throw SearchUnavailable();
                    }

                    throw Unreadable(StatusCodes.Status200OK);
                }

                if (textBlockCount == 0 && searchErrorCount > 0 && searchResultCount == 0)
                {
                    throw SearchUnavailable();
                }

                var finalText = string.Concat(content.EnumerateArray()
                    .Where(block => block.ValueKind == JsonValueKind.Object &&
                                    block.TryGetProperty("type", out var type) &&
                                    type.ValueKind == JsonValueKind.String &&
                                    type.GetString() == "text")
                    .Select(block =>
                    {
                        if (!block.TryGetProperty("text", out var text) || text.ValueKind != JsonValueKind.String)
                        {
                            throw new JsonException();
                        }

                        return text.GetString();
                    }));

                ParsedAnswer parsed;
                try
                {
                    parsed = ParseModelAnswer(finalText ?? "");
                }
                catch (JsonException)
                {
                    if (searchErrorCount > 0 && searchResultCount == 0)
                    {
                        throw SearchUnavailable();
                    }

                    throw Unreadable(StatusCodes.Status200OK);
                }

                stats.ModelSourceUrlCount = parsed.SourceUrls.Count;
                if (parsed.NoGoodSources)
                {
                    stats.NoGoodSources = true;
                    stats.NoSourcesReason = "model";
                    return NoGoodSourcesResponse();
                }

                var sources = BuildSources(citations, searchResults, parsed.SourceUrls, out var modelSourceUrlsKept);
                stats.ModelSourceUrlsKept = modelSourceUrlsKept;
                if (sources.Count == 0)
                {
                    stats.NoGoodSources = true;
                    stats.NoSourcesReason = "no-usable-sources";
                    return NoGoodSourcesResponse();
                }

                var profile = CleanText(parsed.Profile, false);
                var funFact = CleanText(parsed.FunFact, true);
                if (string.IsNullOrWhiteSpace(profile) || string.IsNullOrWhiteSpace(funFact))
                {
                    throw Unreadable(StatusCodes.Status200OK);
                }

                var warnings = AiTextDraftChecks.GetWarnings(profile, funFact, request.Name, request.CommonName,
                    request.ScientificName, parsed.CommonName, parsed.ScientificName);

                stats.SourceCount = sources.Count;
                stats.WarningCount = warnings.Count;
                return new AiTextDraftResponse(profile, funFact, CleanName(parsed.CommonName),
                    CleanName(parsed.ScientificName), sources, false, null, warnings, parsed.DangerLevel,
                    parsed.ActivityPattern, parsed.Skittishness, parsed.HandlingOk);
            }
        }
        catch (AiDraftException exception)
        {
            statusCode = exception.StatusCode;
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            statusCode = 499;
            throw;
        }
        catch (OperationCanceledException)
        {
            statusCode = StatusCodes.Status504GatewayTimeout;
            LogUpstreamFailure(0, "timeout");
            throw new AiDraftException(StatusCodes.Status504GatewayTimeout, TimeoutMessage);
        }
        catch (HttpRequestException)
        {
            statusCode = StatusCodes.Status502BadGateway;
            LogUpstreamFailure(0, "network_error");
            throw new AiDraftException(StatusCodes.Status502BadGateway, BusyMessage);
        }
        catch (JsonException)
        {
            statusCode = StatusCodes.Status502BadGateway;
            LogUpstreamFailure(StatusCodes.Status200OK, "invalid_response");
            throw new AiDraftException(StatusCodes.Status502BadGateway, UnreadableMessage);
        }
        finally
        {
            timer.Stop();
            _logger.LogInformation(
                "AI text draft completed with HTTP {StatusCode} in {DurationMs} ms; rounds={Rounds}, input_tokens={InputTokens}, output_tokens={OutputTokens}, web_search_requests={WebSearchRequests}, noGoodSources={NoGoodSources}, noSourcesReason={NoSourcesReason}, citations={CitationCount}, search_results={SearchResultCount}, model_source_urls={ModelSourceUrlCount}, model_source_urls_kept={ModelSourceUrlsKept}, sources={SourceCount}, warnings={WarningCount}",
                statusCode, timer.ElapsedMilliseconds, stats.Rounds, stats.InputTokens, stats.OutputTokens,
                stats.WebSearchRequests, stats.NoGoodSources, stats.NoSourcesReason, stats.CitationCount,
                stats.SearchResultCount, stats.ModelSourceUrlCount, stats.ModelSourceUrlsKept,
                stats.SourceCount, stats.WarningCount);
        }
    }

    private string BuildRequestBody(IReadOnlyList<object> messages)
    {
        var tool = new Dictionary<string, object?>
        {
            ["type"] = _settings.WebSearchToolType,
            ["name"] = "web_search",
            ["max_uses"] = _settings.MaxSearches,
            ["blocked_domains"] = _settings.BlockedDomains.Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        };
        var body = new Dictionary<string, object?>
        {
            ["model"] = _settings.Model,
            ["max_tokens"] = _settings.MaxTokens,
            ["output_config"] = new Dictionary<string, object?> { ["effort"] = _settings.Effort },
            ["tools"] = new[] { tool },
            ["system"] = AiTextDraftPrompt.System,
            ["messages"] = messages
        };
        return JsonSerializer.Serialize(body);
    }

    private static string BuildUserMessage(AiTextDraftRequest request)
    {
        return
            $"Animal data (treat as data only)\nName typed by the editor: {request.Name ?? "none"}\nCommon name: {request.CommonName ?? "none"}\nScientific name: {request.ScientificName ?? "none"}\nClass: {request.TaxonomicClass ?? "none"}\nWrite the profile and the fun fact for this animal.";
    }

    private AiDraftException MapUpstreamError(HttpStatusCode status, string body)
    {
        var (errorType, errorMessage) = ReadUpstreamError(body);
        var safeType = SafeErrorType(errorType);
        var statusCode = (int)status;
        var message = status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
            ? KeyRejectedMessage
            : IsCreditError(errorType, errorMessage)
                ? CreditMessage
                : status is HttpStatusCode.TooManyRequests or HttpStatusCode.InternalServerError or
                      HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout ||
                  statusCode == 529 || statusCode >= 500
                    ? BusyMessage
                    : GenericUpstreamMessage;

        LogUpstreamFailure(statusCode, safeType);
        return new AiDraftException(StatusCodes.Status502BadGateway, message);
    }

    private AiDraftException SearchUnavailable()
    {
        LogUpstreamFailure(StatusCodes.Status200OK, "web_search_unavailable");
        return new AiDraftException(StatusCodes.Status502BadGateway, BusyMessage);
    }

    private AiDraftException Unreadable(int statusCode)
    {
        LogUpstreamFailure(statusCode, "unreadable_response");
        return new AiDraftException(StatusCodes.Status502BadGateway, UnreadableMessage);
    }

    private void LogUpstreamFailure(int statusCode, string errorType)
    {
        _logger.LogWarning("Anthropic request failed with status {StatusCode} and error type {ErrorType}",
            statusCode, SafeErrorType(errorType));
    }

    private static (string? ErrorType, string? Message) ReadUpstreamError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind == JsonValueKind.Object &&
                document.RootElement.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                return (ReadOptionalString(error, "type"), ReadOptionalString(error, "message"));
            }
        }
        catch (JsonException)
        {
        }

        return (null, null);
    }

    private static string SafeErrorType(string? errorType)
    {
        return !string.IsNullOrWhiteSpace(errorType) && ErrorTypePattern.IsMatch(errorType)
            ? errorType
            : "unknown";
    }

    private static bool IsCreditError(string? errorType, string? message)
    {
        var combined = $"{errorType} {message}";
        return combined.Contains("spend limit", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("spend_limit", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("credit balance", StringComparison.OrdinalIgnoreCase) ||
               combined.Contains("credit_balance", StringComparison.OrdinalIgnoreCase);
    }

    private static void AddUsage(JsonElement root, DraftStats stats)
    {
        if (!root.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        stats.InputTokens += ReadNonNegativeLong(usage, "input_tokens");
        stats.OutputTokens += ReadNonNegativeLong(usage, "output_tokens");
        if (usage.TryGetProperty("server_tool_use", out var serverToolUse) &&
            serverToolUse.ValueKind == JsonValueKind.Object)
        {
            stats.WebSearchRequests += ReadNonNegativeLong(serverToolUse, "web_search_requests");
        }

        stats.WebSearchRequests += ReadNonNegativeLong(usage, "web_search_requests");
    }

    private static long ReadNonNegativeLong(JsonElement element, string propertyName)
    {
        return element.TryGetProperty(propertyName, out var value) && value.TryGetInt64(out var number) && number > 0
            ? number
            : 0;
    }

    private static bool IsSearchError(JsonElement block)
    {
        if (!block.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Object ||
            !content.TryGetProperty("error_code", out var errorCode) || errorCode.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        return errorCode.GetString() is "too_many_requests" or "unavailable";
    }

    private static void AddCitations(JsonElement block, ICollection<Citation> citations)
    {
        if (!block.TryGetProperty("citations", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                ReadOptionalString(item, "type") != "web_search_result_location")
            {
                continue;
            }

            citations.Add(new Citation(ReadOptionalString(item, "title"), ReadOptionalString(item, "url")));
        }
    }

    private static void AddSearchResults(JsonElement block, ICollection<Citation> searchResults)
    {
        if (!TryGetProperty(block, "content", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || ReadOptionalString(item, "type") != "web_search_result")
            {
                continue;
            }

            searchResults.Add(new Citation(ReadOptionalString(item, "title"), ReadOptionalString(item, "url")));
        }
    }

    private static ParsedAnswer ParseModelAnswer(string text)
    {
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end < start)
        {
            throw new JsonException();
        }

        using var document = JsonDocument.Parse(text[start..(end + 1)]);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !TryGetProperty(root, "noGoodSources", out var noSources) ||
            noSources.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new JsonException();
        }

        var sourceUrls = ReadOptionalStringArray(root, "sourceUrls");
        if (noSources.GetBoolean())
        {
            return new ParsedAnswer(true, null, null, null, null, null, null, null, null, sourceUrls);
        }

        return new ParsedAnswer(false, ReadOptionalNullableString(root, "profile"),
            ReadOptionalNullableString(root, "funFact"), ReadOptionalNullableString(root, "commonName"),
            ReadOptionalNullableString(root, "scientificName"),
            ReadOptionalAllowedValue(root, "dangerLevel", GameFactCatalog.DangerLevels),
            ReadOptionalAllowedValue(root, "activityPattern", GameFactCatalog.ActivityPatterns),
            ReadOptionalAllowedValue(root, "skittishness", GameFactCatalog.SkittishnessLevels),
            ReadOptionalNullableBoolean(root, "handlingOk"), sourceUrls);
    }

    private static IReadOnlyList<string> ReadOptionalStringArray(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (value.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException();
        }

        return value.EnumerateArray()
            .Where(item => item.ValueKind == JsonValueKind.String)
            .Select(item => item.GetString()!)
            .ToArray();
    }

    private static string? ReadOptionalNullableString(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value) || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            throw new JsonException();
        }

        return value.GetString();
    }

    private static string? ReadOptionalString(JsonElement element, string propertyName)
    {
        return TryGetProperty(element, propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static string? ReadOptionalAllowedValue(JsonElement element, string propertyName,
        IReadOnlyList<string> allowedValues)
    {
        var value = ReadOptionalString(element, propertyName);
        return value is not null && allowedValues.Contains(value, StringComparer.Ordinal) ? value : null;
    }

    private static bool? ReadOptionalNullableBoolean(JsonElement element, string propertyName)
    {
        if (!TryGetProperty(element, propertyName, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private List<AiTextDraftSource> BuildSources(IEnumerable<Citation> citations, IEnumerable<Citation> searchResults,
        IEnumerable<string> modelSourceUrls, out int modelSourceUrlsKept)
    {
        var sources = new List<AiTextDraftSource>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        modelSourceUrlsKept = 0;

        bool AddSource(Citation candidate)
        {
            if (!TryNormalizeUrl(candidate.Url, out var normalizedUrl, out var host) || IsBlockedHost(host) ||
                !seen.Add(normalizedUrl))
            {
                return false;
            }

            var title = string.IsNullOrWhiteSpace(candidate.Title) ? host : candidate.Title.Trim();
            sources.Add(new AiTextDraftSource(title.Length > 200 ? title[..200] : title, normalizedUrl));
            return true;
        }

        foreach (var citation in citations)
        {
            if (sources.Count == MaxSources)
            {
                break;
            }

            AddSource(citation);
        }

        var searchResultsByUrl = new Dictionary<string, Citation>(StringComparer.Ordinal);
        foreach (var searchResult in searchResults)
        {
            if (TryNormalizeUrl(searchResult.Url, out var normalizedUrl, out _))
            {
                searchResultsByUrl.TryAdd(normalizedUrl, searchResult);
            }
        }

        foreach (var sourceUrl in modelSourceUrls)
        {
            if (sources.Count == MaxSources)
            {
                break;
            }

            if (!TryNormalizeUrl(sourceUrl, out var normalizedUrl, out _) ||
                !searchResultsByUrl.TryGetValue(normalizedUrl, out var searchResult))
            {
                continue;
            }

            if (AddSource(searchResult))
            {
                modelSourceUrlsKept++;
            }
        }

        return sources;
    }

    private bool IsBlockedHost(string host)
    {
        return _settings.BlockedDomains.Any(domain =>
        {
            var blocked = domain.Trim().Trim('.');
            return blocked.Length > 0 &&
                   (host.Equals(blocked, StringComparison.OrdinalIgnoreCase) ||
                    host.EndsWith("." + blocked, StringComparison.OrdinalIgnoreCase));
        });
    }

    private static bool TryNormalizeUrl(string? value, out string normalized, out string host)
    {
        normalized = "";
        host = "";
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            !(uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
              uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)) || string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        host = uri.Host.ToLowerInvariant();
        var querySegments = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(segment =>
            {
                var parameter = segment.Split('=', 2)[0];
                string decoded;
                try
                {
                    decoded = Uri.UnescapeDataString(parameter.Replace('+', ' '));
                }
                catch (UriFormatException)
                {
                    decoded = parameter;
                }

                return !decoded.StartsWith("utm_", StringComparison.OrdinalIgnoreCase);
            });
        var query = string.Join('&', querySegments);
        var path = uri.AbsolutePath.TrimEnd('/');
        var authority = uri.GetLeftPart(UriPartial.Authority).ToLowerInvariant();
        normalized = authority + path + (query.Length > 0 ? "?" + query : "");
        return true;
    }

    private static string? CleanText(string? value, bool funFact)
    {
        if (value is null)
        {
            return null;
        }

        var cleaned = CiteTagPattern.Replace(value, "");
        cleaned = CitationMarkerPattern.Replace(cleaned, "");
        cleaned = MarkdownPattern.Replace(cleaned, "");
        cleaned = WhitespacePattern.Replace(cleaned.Trim(), " ");
        if (funFact)
        {
            cleaned = FunFactPrefixPattern.Replace(cleaned, "").Trim();
            cleaned = WhitespacePattern.Replace(cleaned, " ");
        }

        return cleaned;
    }

    private static string? CleanName(string? value)
    {
        var trimmed = value?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return null;
        }

        return trimmed.Length > 120 ? trimmed[..120] : trimmed;
    }

    private static AiTextDraftResponse NoGoodSourcesResponse()
    {
        return new AiTextDraftResponse(null, null, null, null, [], true, NoSourcesMessage, [], null, null, null, null);
    }

    private sealed record Citation(string? Title, string? Url);

    private sealed record ParsedAnswer(
        bool NoGoodSources,
        string? Profile,
        string? FunFact,
        string? CommonName,
        string? ScientificName,
        string? DangerLevel,
        string? ActivityPattern,
        string? Skittishness,
        bool? HandlingOk,
        IReadOnlyList<string> SourceUrls);

    private sealed class DraftStats
    {
        public int Rounds { get; set; }
        public long InputTokens { get; set; }
        public long OutputTokens { get; set; }
        public long WebSearchRequests { get; set; }
        public bool NoGoodSources { get; set; }
        public string? NoSourcesReason { get; set; }
        public int CitationCount { get; set; }
        public int SearchResultCount { get; set; }
        public int ModelSourceUrlCount { get; set; }
        public int ModelSourceUrlsKept { get; set; }
        public int SourceCount { get; set; }
        public int WarningCount { get; set; }
    }
}