using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web;

namespace AnimalDatabase.Api.Tests;

public sealed class FixtureHttpHandler : HttpMessageHandler
{
    private readonly Dictionary<string, string> _overrides = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();

    public List<string> RequestedKeys { get; } = new();

    public List<Uri> RequestedUris { get; } = new();

    public List<string> MissingKeys { get; } = new();

    public Exception? Failure { get; set; }

    private readonly Dictionary<string, Queue<HttpStatusCode>> _failures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Queue<Exception>> _exceptions = new(StringComparer.OrdinalIgnoreCase);

    public void Override(string key, string json) => _overrides[key] = json;

    public void FailNext(string key, HttpStatusCode status)
    {
        if (!_failures.TryGetValue(key, out var queue))
        {
            queue = new Queue<HttpStatusCode>();
            _failures[key] = queue;
        }
        queue.Enqueue(status);
    }

    public void ThrowNext(string key, Exception exception)
    {
        if (!_exceptions.TryGetValue(key, out var queue))
        {
            queue = new Queue<Exception>();
            _exceptions[key] = queue;
        }

        queue.Enqueue(exception);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        var key = KeyFor(request.RequestUri!);
        string? json;
        Exception? exception = null;
        lock (_gate)
        {
            RequestedUris.Add(request.RequestUri!);
            RequestedKeys.Add(key);
            if (_failures.TryGetValue(key, out var queue) && queue.Count > 0)
            {
                return Task.FromResult(new HttpResponseMessage(queue.Dequeue()));
            }

            if (_exceptions.TryGetValue(key, out var exceptions) && exceptions.Count > 0)
            {
                exception = exceptions.Dequeue();
            }

            json = _overrides.TryGetValue(key, out var overridden) ? overridden : ReadFixture(key);
            if (json is null)
            {
                MissingKeys.Add(key);
            }
        }

        if (exception is not null)
        {
            throw exception;
        }

        if (json is null)
        {
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });
    }

    public static string KeyFor(Uri uri)
    {
        var query = HttpUtility.ParseQueryString(uri.Query);

        if (uri.Host.Equals("api.gbif.org", StringComparison.OrdinalIgnoreCase))
        {
            if (uri.AbsolutePath.Equals("/v1/species/match", StringComparison.Ordinal))
            {
                return "gbif-match/" + Clean(query["name"] ?? string.Empty);
            }

            var speciesId = Regex.Match(uri.AbsolutePath, @"^/v1/species/(\d+)/distributions$").Groups[1].Value;
            if (speciesId.Length > 0)
            {
                return $"gbif-distributions/{speciesId}";
            }

            if (uri.AbsolutePath.Equals("/v1/occurrence/search", StringComparison.Ordinal))
            {
                return query.GetValues("establishmentMeans") is { Length: > 0 }
                    ? "gbif-occurrences/introduced"
                    : "gbif-occurrences/total";
            }
        }

        if (uri.Host.Equals("www.marinespecies.org", StringComparison.OrdinalIgnoreCase))
        {
            var name = Regex.Match(uri.AbsolutePath, @"^/rest/AphiaRecordsByName/(.+)$").Groups[1].Value;
            if (name.Length > 0)
            {
                return "worms-name/" + Clean(Uri.UnescapeDataString(name));
            }

            var aphiaId = Regex.Match(uri.AbsolutePath, @"^/rest/AphiaDistributionsByAphiaID/(\d+)$").Groups[1].Value;
            if (aphiaId.Length > 0)
            {
                return $"worms-distributions/{aphiaId}";
            }
        }

        if (uri.Host.Equals("api.iucnredlist.org", StringComparison.OrdinalIgnoreCase))
        {
            var assessmentId = Regex.Match(uri.AbsolutePath, @"^/api/v4/assessment/(\d+)$").Groups[1].Value;
            if (assessmentId.Length > 0)
            {
                return $"iucn-assessment/{assessmentId}";
            }
        }

        if (uri.Host.Equals("api.openverse.org", StringComparison.OrdinalIgnoreCase))
        {
            var id = Regex.Match(uri.AbsolutePath, @"^/v1/images/([0-9a-f-]+)/?$").Groups[1].Value;
            return $"openverse/{id}";
        }

        if (uri.Host.Equals("commons.wikimedia.org", StringComparison.OrdinalIgnoreCase))
        {
            return "commons/" + Clean(query["titles"] ?? string.Empty);
        }

        if (uri.Host.Equals("eol.org", StringComparison.OrdinalIgnoreCase))
        {
            if (uri.AbsolutePath.StartsWith("/api/search/", StringComparison.Ordinal))
            {
                return "eol-search/" + Clean(query["q"] ?? string.Empty);
            }

            var textsPage = query["texts_page"];
            return "eol-page/" + Path.GetFileNameWithoutExtension(uri.AbsolutePath) + (textsPage is null or "1" ? "" : "-p" + textsPage);
        }

        if (uri.Host.Equals("query.wikidata.org", StringComparison.OrdinalIgnoreCase))
        {
            var sparql = query["query"] ?? string.Empty;
            if (Regex.IsMatch(sparql, "wdt:P225\\s+\""))
            {
                var name = Regex.Match(sparql, "wdt:P225\\s+\"(?<name>(?:\\\\.|[^\"\\\\])*)\"")
                    .Groups["name"].Value.Replace("\\\"", "\"", StringComparison.Ordinal)
                    .Replace("\\\\", "\\", StringComparison.Ordinal);
                return $"sparql/p225/{Clean(name)}";
            }

            var qid = Regex.Match(sparql, @"wd:(Q\d+)").Groups[1].Value;
            return $"sparql/{qid}";
        }

        if (uri.Host.Equals("www.iucnredlist.org", StringComparison.OrdinalIgnoreCase))
        {
            var taxonId = Regex.Match(uri.AbsolutePath, @"^/species/(\d+)$").Groups[1].Value;
            return $"iucn/{taxonId}";
        }

        if (uri.Host.Equals("www.wikidata.org", StringComparison.OrdinalIgnoreCase))
        {
            return $"{query["props"]}/{query["ids"]}";
        }

        const string summaryPath = "/api/rest_v1/page/summary/";
        if (uri.AbsolutePath.StartsWith(summaryPath, StringComparison.Ordinal))
        {
            return "summary/" + Clean(Uri.UnescapeDataString(uri.AbsolutePath[summaryPath.Length..]));
        }

        if (query["generator"] == "search")
        {
            return "search/" + Clean((query["gsrsearch"] ?? string.Empty).ToLowerInvariant());
        }

        return $"{query["prop"]}/{Clean(query["titles"] ?? string.Empty)}";
    }

    private static string Clean(string value) => Regex.Replace(value.Replace(' ', '_'), @"[:*?""<>|]", "_");

    private static string? ReadFixture(string key)
    {
        var path = Path.Combine(
            AppContext.BaseDirectory,
            "Fixtures",
            key.Replace('/', Path.DirectorySeparatorChar) + ".json");
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }
}
