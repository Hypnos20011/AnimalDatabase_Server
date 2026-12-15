using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public class WikipediaImporter
{
    private const string RankFamily = "Q35409";
    private const string RankGenus = "Q34740";
    private const string RankSpecies = "Q7432";
    private const string RankSubspecies = "Q68947";
    private const string RankKingdom = "Q36732";
    private const string FunFactMarker = "\n\nFun fact: ";
    private const string AdultRole = "Q78101716";
    private static readonly TimeSpan AttemptTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(400);
    private static readonly TimeSpan RetryBudget = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan OptionalBudget = TimeSpan.FromSeconds(25);

    private static readonly Dictionary<string, string> IucnStatuses = new()
    {
        ["Q211005"] = IucnStatusCatalog.LeastConcern,
        ["Q719675"] = IucnStatusCatalog.NearThreatened,
        ["Q278113"] = IucnStatusCatalog.Vulnerable,
        ["Q11394"] = IucnStatusCatalog.Endangered,
        ["Q219127"] = IucnStatusCatalog.CriticallyEndangered,
        ["Q239509"] = IucnStatusCatalog.ExtinctInTheWild,
        ["Q237350"] = IucnStatusCatalog.Extinct,
        ["Q3245245"] = IucnStatusCatalog.DataDeficient,
        ["Q3350324"] = IucnStatusCatalog.NotEvaluated
    };

    private static readonly Dictionary<string, string> IucnCodes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["LC"] = IucnStatusCatalog.LeastConcern,
        ["NT"] = IucnStatusCatalog.NearThreatened,
        ["VU"] = IucnStatusCatalog.Vulnerable,
        ["EN"] = IucnStatusCatalog.Endangered,
        ["CR"] = IucnStatusCatalog.CriticallyEndangered,
        ["EW"] = IucnStatusCatalog.ExtinctInTheWild,
        ["EX"] = IucnStatusCatalog.Extinct,
        ["DD"] = IucnStatusCatalog.DataDeficient,
        ["NE"] = IucnStatusCatalog.NotEvaluated
    };

    private static readonly (string Class, string[] Taxa)[] ClassRules =
    [
        ("mammal", ["Mammalia"]),
        ("bird", ["Aves"]),
        ("reptile", ["Reptilia", "Squamata", "Testudines", "Crocodilia", "Rhynchocephalia", "Sauropsida"]),
        ("amphibian", ["Amphibia", "Lissamphibia"]),
        ("fish",
        [
            "Actinopterygii", "Actinopteri", "Teleostei", "Chondrichthyes", "Elasmobranchii", "Holocephali", "Myxini",
            "Hyperoartia", "Petromyzontida", "Agnatha", "Dipnoi", "Actinistia", "Coelacanthiformes"
        ])
    ];

    private static readonly Dictionary<string, decimal> MassToGrams = new()
    {
        ["Q11570"] = 1000m,
        ["Q41803"] = 1m,
        ["Q191118"] = 1000000m,
        ["Q100995"] = 453.59237m
    };

    private static readonly Dictionary<string, decimal> LengthToMm = new()
    {
        ["Q174728"] = 10m,
        ["Q11573"] = 1000m,
        ["Q174789"] = 1m,
        ["Q218593"] = 25.4m,
        ["Q3710"] = 304.8m
    };

    private static readonly Dictionary<string, decimal> TimeToMonths = new()
    {
        ["Q577"] = 12m,
        ["Q1092296"] = 12m,
        ["Q5151"] = 1m,
        ["Q23387"] = 12m / 52m,
        ["Q573"] = 12m / 365m
    };

    private static readonly string[] BelowFamilyRanks =
    [
        "species", "subspecies", "genus", "subgenus", "tribus", "subtribus", "subfamilia", "supertribus", "infratribus",
        "sectio", "series"
    ];

    private readonly Stopwatch _clock = new();

    private readonly HttpClient _http;
    private readonly ILogger<WikipediaImporter> _logger;

    public WikipediaImporter(HttpClient http, ILogger<WikipediaImporter> logger)
    {
        _http = http;
        _logger = logger;
    }

    public static bool TryParseUrl(string input, out string language, out string title)
    {
        language = "en";
        title = string.Empty;
        if (!Uri.TryCreate(input.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        var match = Regex.Match(uri.Host, @"^(?:(?<lang>[a-z\-]+)\.)?(?:m\.)?wikipedia\.org$", RegexOptions.IgnoreCase);
        if (!match.Success || !uri.AbsolutePath.StartsWith("/wiki/", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (match.Groups["lang"].Success && match.Groups["lang"].Value != "www")
        {
            language = match.Groups["lang"].Value.ToLowerInvariant();
        }

        title = Uri.UnescapeDataString(uri.AbsolutePath["/wiki/".Length..]).Replace('_', ' ');
        return title.Length > 0;
    }

    public async Task<WikipediaImportResult?> ImportByNameAsync(string name)
    {
        _clock.Restart();
        var title = await SearchTitleAsync("en", name.Trim());
        return title is null ? null : await ImportCoreAsync("en", title);
    }

    public Task<WikipediaImportResult?> ImportAsync(string language, string title, string? preferredName = null)
    {
        _clock.Restart();
        return ImportCoreAsync(language, title);
    }

    private async Task<WikipediaImportResult?> ImportCoreAsync(string language, string title)
    {
        var encodedTitle = Uri.EscapeDataString(title.Replace(' ', '_'));
        using var summary =
            await GetJsonAsync($"https://{language}.wikipedia.org/api/rest_v1/page/summary/{encodedTitle}");
        if (summary is null)
        {
            return null;
        }

        var root = summary.RootElement;
        if (GetString(root, "type") == "disambiguation")
        {
            return null;
        }

        var pageTitle = GetString(root, "title") ?? title;
        var extract = GetString(root, "extract");
        var result = new WikipediaImportResult
        {
            CommonName = Truncate(pageTitle, 120),
            SourceUrl = root.TryGetProperty("content_urls", out var urls)
                        && urls.TryGetProperty("desktop", out var desktop)
                ? GetString(desktop, "page")
                : null
        };

        var english = language == "en";
        var qid = GetString(root, "wikibase_item");
        var imageTask = GetImageAsync(language, pageTitle);
        var claimsTask = qid is null ? Task.FromResult<JsonElement?>(null) : GetClaimsAsync(qid);
        var ancestorsTask = qid is null
            ? Task.FromResult(new AncestorResult(AncestorState.Unavailable, []))
            : GetAncestorsAsync(qid);
        var articleTask = GetArticleTextAsync(language, pageTitle);
        var wikitextTask = english ? GetWikitextAsync(language, pageTitle) : Task.FromResult<string?>(null);
        var imageInfoTask = english
            ? GetImageInfoAsync(language, pageTitle)
            : Task.FromResult(new Dictionary<string, ImageInfo>());
        await Task.WhenAll(imageTask, claimsTask, ancestorsTask, articleTask, wikitextTask, imageInfoTask);

        if (qid is null)
        {
            result.Warnings.Add("Couldn't check on Wikidata whether this is an animal.");
        }
        else
        {
            CheckAnimal(title, qid, ancestorsTask.Result, result);
        }

        var claims = claimsTask.Result;
        if (claims is not null)
        {
            await FillFromWikidataAsync(claims.Value, ancestorsTask.Result.Ancestors, result);
        }

        var wikitext = wikitextTask.Result;
        var article = articleTask.Result;
        var sections = article is null ? new List<WikipediaText.Section>() : WikipediaText.SplitSections(article);

        WikipediaText.Infobox? infobox = null;
        if (wikitext is not null)
        {
            infobox = WikipediaText.ReadInfobox(wikitext);
            result.ScientificName ??= infobox.ScientificName;
            if (result.IucnStatus is null
                && infobox.Status is not null
                && infobox.StatusSystem is not null
                && Regex.IsMatch(infobox.StatusSystem, @"^IUCN\s*3\.1$", RegexOptions.IgnoreCase)
                && IucnCodes.TryGetValue(infobox.Status, out var statusName))
            {
                result.IucnStatus = statusName;
            }

            if (result.Family is null)
            {
                result.Family =
                    Truncate(infobox.Family ?? await FindFamilyFromTaxonomyAsync(language, infobox.TaxonomyStart), 120);
            }
        }

        if (result.ScientificName is null && claims is not null)
        {
            var wikidataName = GetStringClaims(claims.Value, "P225").FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(wikidataName))
            {
                var nameIsGenus = !wikidataName.Contains(' ');
                result.Warnings.Add(nameIsGenus
                    ? "Wikidata returned a genus-only scientific name; the species binomial is required."
                    : "Wikidata's scientific name was not verified as a species-level taxon and was ignored.");
            }
        }

        if (english)
        {
            result.CommonName = ChooseCommonName(result, pageTitle, wikitext, claims);
            var genus = claims is not null && GetItemClaims(claims.Value, "P105").Contains(RankGenus);
            FillFromText(result, sections, genus);
        }

        result.ImageUrl = ChooseImage(imageTask.Result, imageInfoTask.Result, wikitext);
        FillImageAttribution(result, imageInfoTask.Result);
        if (result.ImageUrl is not null
            && (!string.IsNullOrWhiteSpace(result.LicenseName) || !string.IsNullOrWhiteSpace(result.LicenseUrl))
            && !LicenseCatalog.Classify(result.LicenseName, result.LicenseUrl).Allowed)
        {
            var licenseName = string.IsNullOrWhiteSpace(result.LicenseName) ? "unknown" : result.LicenseName;
            result.ImageUrl = null;
            result.Attribution = null;
            result.SourcePageUrl = null;
            result.LicenseName = null;
            result.LicenseUrl = null;
            result.Warnings.Add($"The Wikipedia photo can't be used ({licenseName}). Add another photo.");
        }

        result.Profile = FunFactMarker;
        result.SuggestedHabitatTypes = HabitatTypeMapper.Suggest(result.Habitat);

        return result;
    }

    private static string? ChooseCommonName(
        WikipediaImportResult result,
        string pageTitle,
        string? wikitext,
        JsonElement? claims)
    {
        var latinTitle = result.ScientificName is not null
                         && result.ScientificName.Equals(pageTitle, StringComparison.OrdinalIgnoreCase);
        if (!latinTitle)
        {
            return result.CommonName;
        }

        var candidates = new List<string>();
        if (wikitext is not null)
        {
            candidates.AddRange(WikipediaText.BoldLeadNames(wikitext));
        }

        if (claims is not null)
        {
            candidates.AddRange(GetEnglishTaxonNames(claims.Value));
        }

        candidates = candidates
            .Where(c => !c.Equals(pageTitle, StringComparison.OrdinalIgnoreCase)
                        && !c.Equals(result.ScientificName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (candidates.Count > 0)
        {
            return Capitalize(candidates[0]);
        }

        return result.CommonName;
    }

    private static IEnumerable<string> GetEnglishTaxonNames(JsonElement claims)
    {
        if (!claims.TryGetProperty("P1843", out var list))
        {
            return [];
        }

        return list.EnumerateArray()
            .Where(c => GetString(c, "rank") != "deprecated")
            .OrderBy(c => GetString(c, "rank") == "preferred" ? 0 : 1)
            .Select(c => c.TryGetProperty("mainsnak", out var snak)
                         && snak.TryGetProperty("datavalue", out var dv)
                         && dv.TryGetProperty("value", out var v)
                         && GetString(v, "language") is "en" or "en-gb" or "en-us"
                ? GetString(v, "text")
                : null)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Select(t => t!.Trim())
            .ToList();
    }

    private static void FillFromText(WikipediaImportResult result, List<WikipediaText.Section> sections, bool genus)
    {
        if (result.Habitat is null)
        {
            var (habitat, _) = WikipediaText.FindHabitatAndRange(sections);
            result.Habitat ??= habitat;
        }

        var species = result.ScientificName is not null && result.ScientificName.Trim().Contains(' ');
        if (!species && !genus)
        {
            return;
        }

        if (species && result.LengthMmMin is null && result.LengthMmMax is null)
        {
            var length = WikipediaText.FindMeasurement(sections, WikipediaText.Quantity.Length);
            if (length is not null)
            {
                result.LengthMmMin = length.Value.Min is { } min ? UnitConversion.RoundLengthMillimetres(min) : null;
                result.LengthMmMax = length.Value.Max is { } max ? UnitConversion.RoundLengthMillimetres(max) : null;
            }
        }

        if (species && result.HeightMmMin is null && result.HeightMmMax is null)
        {
            var height = WikipediaText.FindMeasurement(sections, WikipediaText.Quantity.Height);
            if (height is not null)
            {
                result.HeightMmMin = height.Value.Min is { } min ? UnitConversion.RoundLengthMillimetres(min) : null;
                result.HeightMmMax = height.Value.Max is { } max ? UnitConversion.RoundLengthMillimetres(max) : null;
            }
        }

        if (species && result.WeightGramsMin is null && result.WeightGramsMax is null)
        {
            var weight = WikipediaText.FindMeasurement(sections, WikipediaText.Quantity.Weight);
            if (weight is not null)
            {
                result.WeightGramsMin = weight.Value.Min is { } min ? UnitConversion.RoundGrams(min) : null;
                result.WeightGramsMax = weight.Value.Max is { } max ? UnitConversion.RoundGrams(max) : null;
            }
        }

        if (result.LifespanMonthsMin is null && result.LifespanMonthsMax is null)
        {
            var lifespan = WikipediaText.FindMeasurement(sections, WikipediaText.Quantity.Lifespan);
            if (lifespan is not null)
            {
                result.LifespanMonthsMin = lifespan.Value.Min is { } min
                    ? UnitConversion.RoundMonths(min)
                    : null;
                result.LifespanMonthsMax = lifespan.Value.Max is { } max
                    ? UnitConversion.RoundMonths(max)
                    : null;
            }
        }
    }

    private async Task FillFromWikidataAsync(JsonElement claims, List<(string? Rank, string Name)> ancestors,
        WikipediaImportResult result)
    {
        var wikidataName = GetStringClaims(claims, "P225").FirstOrDefault();
        var rank = GetItemClaims(claims, "P105").FirstOrDefault();
        if (rank is null or RankSpecies or RankSubspecies
            && IucnScientificName.TryParse(wikidataName, out _))
        {
            result.ScientificName = Truncate(wikidataName, 150);
        }

        var taxonId = GetStringClaims(claims, "P627").FirstOrDefault();
        if (int.TryParse(taxonId, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedTaxonId)
            && parsedTaxonId > 0)
        {
            result.IucnTaxonId = parsedTaxonId;
        }

        var status = GetItemClaims(claims, "P141").FirstOrDefault();
        if (status is not null)
        {
            result.IucnStatus = IucnStatuses.TryGetValue(status, out var statusName)
                ? statusName
                : await GetStatusFromLabelAsync(status);
        }

        var weights = GetQuantities(claims, "P2067", MassToGrams);
        if (weights.Count > 0)
        {
            result.WeightGramsMin = UnitConversion.RoundGrams(weights.Min());
            result.WeightGramsMax = UnitConversion.RoundGrams(weights.Max());
        }

        var lengths = GetQuantities(claims, "P2043", LengthToMm);
        if (lengths.Count > 0)
        {
            result.LengthMmMin = UnitConversion.RoundLengthMillimetres(lengths.Min());
            result.LengthMmMax = UnitConversion.RoundLengthMillimetres(lengths.Max());
        }

        var heights = GetQuantities(claims, "P2048", LengthToMm);
        if (heights.Count > 0)
        {
            result.HeightMmMin = UnitConversion.RoundLengthMillimetres(heights.Min());
            result.HeightMmMax = UnitConversion.RoundLengthMillimetres(heights.Max());
        }

        var lifespans = GetQuantities(claims, "P2250", TimeToMonths);
        if (lifespans.Count > 0)
        {
            result.LifespanMonthsMin = UnitConversion.RoundMonths(lifespans.Min());
            result.LifespanMonthsMax = UnitConversion.RoundMonths(lifespans.Max());
        }

        var family = ancestors.FirstOrDefault(a => a.Rank == RankFamily).Name;
        if (family is not null)
        {
            result.Family ??= Truncate(family, 120);
        }

        result.TaxonomicClass = ClassifyTaxa(ancestors.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase));
    }

    internal static string? ClassifyTaxa(HashSet<string> taxa)
    {
        foreach (var (cls, names) in ClassRules)
        {
            if (names.Any(taxa.Contains))
            {
                return cls;
            }
        }

        if (taxa.Contains("Sarcopterygii") && !taxa.Contains("Tetrapoda"))
        {
            return "fish";
        }

        if (taxa.Contains("Animalia") && !taxa.Contains("Vertebrata"))
        {
            return "invertebrate";
        }

        return null;
    }

    internal static string? ChooseImage(string? pageImage, Dictionary<string, ImageInfo> infos, string? wikitext)
    {
        var leadFile = pageImage is null ? null : FileNameFromUrl(pageImage);
        if (leadFile is null || !infos.TryGetValue(FileKey(leadFile), out var lead) || IsPhoto(lead))
        {
            return pageImage;
        }

        if (wikitext is null)
        {
            return pageImage;
        }

        foreach (var file in WikipediaText.ArticleFiles(wikitext))
        {
            if (infos.TryGetValue(FileKey(file), out var info)
                && info.Mime == "image/jpeg"
                && info.Width >= 500
                && info.Height >= 300
                && IsPhoto(info))
            {
                var url = info.Width > 1280 && info.ThumbUrl is not null ? info.ThumbUrl : info.Url;
                return url?.Split('?')[0] ?? pageImage;
            }
        }

        return pageImage;
    }

    internal static bool IsPhoto(ImageInfo info)
    {
        if (info.Mime is "image/svg+xml" or "image/gif" ||
            info.Title.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var text = $"{info.Title} {info.ObjectName} {info.Description} {info.Categories} {info.Artist}";
        if (Regex.IsMatch(text,
                @"\b(drawings?|drawn|illustrations?|illustrated|plates?|paintings?|painted|engravings?|engraved|lithograph\w*|woodcuts?|watercolou?rs?|diagrams?|maps?|svg|skeletons?|sketch\w*|artwork|line art|clip ?art|lydekker|bloch|museum specimens?|taxidermy|stamps?|scans? of)\b",
                RegexOptions.IgnoreCase))
        {
            return false;
        }

        return !Regex.IsMatch(info.Date ?? string.Empty, @"(?<!\d)(1[0-8]\d\d|19[0-4]\d)(?!\d)")
               && !Regex.IsMatch(info.Description ?? string.Empty,
                   @"\b(?:in|circa|c\.|ca\.|published|printed|dated)\s+(1[0-8]\d\d|19[0-4]\d)(?!\d)",
                   RegexOptions.IgnoreCase);
    }

    internal static void FillImageAttribution(WikipediaImportResult result, Dictionary<string, ImageInfo> infos)
    {
        if (result.ImageUrl is null)
        {
            return;
        }

        var file = FileNameFromUrl(result.ImageUrl);
        if (file is null || !infos.TryGetValue(FileKey(file), out var info))
        {
            return;
        }

        var credit = ImageCreditLookup.CreateCommonsCredit(result.ImageUrl, info.Artist, info.DescriptionUrl,
            info.LicenseName, info.LicenseUrl);
        result.Attribution = credit.Attribution;
        result.SourcePageUrl = credit.SourcePageUrl;
        result.LicenseName = credit.LicenseName;
        result.LicenseUrl = credit.LicenseUrl;
    }

    private static string? NormalizeSpace(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var trimmed = Regex.Replace(value, @"\s+", " ").Trim();
        return trimmed.Length == 0 ? null : trimmed;
    }

    internal static string? FileNameFromUrl(string url)
    {
        var match = Regex.Match(url, @"/(?:thumb/)?[0-9a-f]/[0-9a-f]{2}/([^/?]+)");
        return match.Success ? Uri.UnescapeDataString(match.Groups[1].Value) : null;
    }

    internal static string FileKey(string name)
    {
        var key = Regex.Replace(name.Trim(), @"^(?:File|Image):", string.Empty, RegexOptions.IgnoreCase)
            .Replace('_', ' ');
        key = Regex.Replace(key, @"\s+", " ");
        return key.Length > 0 ? char.ToUpperInvariant(key[0]) + key[1..] : key;
    }

    private async Task<string?> SearchTitleAsync(string language, string name)
    {
        using var doc = await GetJsonAsync(
            $"https://{language}.wikipedia.org/w/api.php?action=query&generator=search&gsrlimit=8&gsrnamespace=0&prop=pageprops&ppprop=disambiguation&format=json&formatversion=2&gsrsearch={Uri.EscapeDataString(name)}");
        if (doc is null
            || !doc.RootElement.TryGetProperty("query", out var query)
            || !query.TryGetProperty("pages", out var pages))
        {
            return null;
        }

        var titles = pages.EnumerateArray()
            .Where(p => !(p.TryGetProperty("pageprops", out var props) &&
                          props.TryGetProperty("disambiguation", out _)))
            .OrderBy(p => p.TryGetProperty("index", out var index) ? index.GetInt32() : int.MaxValue)
            .Select(p => GetString(p, "title"))
            .Where(t => t is not null)
            .Select(t => t!)
            .ToList();
        return titles.FirstOrDefault(t => t.Equals(name, StringComparison.OrdinalIgnoreCase)) ??
               titles.FirstOrDefault();
    }

    private void CheckAnimal(string title, string qid, AncestorResult result, WikipediaImportResult importResult)
    {
        if (result.State == AncestorState.Unavailable)
        {
            importResult.Warnings.Add("Couldn't check on Wikidata whether this is an animal.");
            return;
        }

        if (result.State == AncestorState.NotATaxon)
        {
            RejectNonAnimal(title, qid);
        }

        if (result.Ancestors.Any(ancestor => ancestor.Name.Equals("Animalia", StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var knownNonAnimalKingdoms = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Plantae", "Fungi", "Chromista", "Protista", "Protozoa", "Bacteria", "Archaea"
        };
        var hasNonAnimalKingdom = result.Ancestors.Any(ancestor => ancestor.Rank == RankKingdom
                                                                   || knownNonAnimalKingdoms.Contains(ancestor.Name));
        if (hasNonAnimalKingdom)
        {
            RejectNonAnimal(title, qid);
        }

        importResult.Warnings.Add("Couldn't confirm on Wikidata that this is an animal.");
    }

    private void RejectNonAnimal(string title, string qid)
    {
        _logger.LogInformation("Rejected non-animal Wikipedia import for {Title} ({Qid})", title, qid);
        throw new WikipediaNonAnimalException();
    }

    private async Task<AncestorResult> GetAncestorsAsync(string qid)
    {
        try
        {
            return await GetAncestorsCoreAsync(qid);
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Wikidata taxon query failed ({Error}) for {Qid}", exception.GetType().Name, qid);
            return new AncestorResult(AncestorState.Unavailable, []);
        }
    }

    private async Task<AncestorResult> GetAncestorsCoreAsync(string qid)
    {
        var query = $$"""
                      SELECT ?rank ?name WHERE {
                        wd:{{qid}} wdt:P171* ?taxon .
                        ?taxon wdt:P225 ?name .
                        OPTIONAL { ?taxon wdt:P105 ?rank . }
                      }
                      """;
        var ranks = new List<(string? Rank, string Name)>();
        using var doc = await TryGetJsonAsync(
            $"https://query.wikidata.org/sparql?format=json&query={Uri.EscapeDataString(query)}");
        if (doc is null
            || doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("results", out var results)
            || results.ValueKind != JsonValueKind.Object
            || !results.TryGetProperty("bindings", out var bindings)
            || bindings.ValueKind != JsonValueKind.Array)
        {
            _logger.LogWarning("Wikidata taxon query returned an invalid response for {Qid}", qid);
            return new AncestorResult(AncestorState.Unavailable, ranks);
        }

        if (bindings.GetArrayLength() == 0)
        {
            return new AncestorResult(AncestorState.NotATaxon, ranks);
        }

        foreach (var row in bindings.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var rank = row.TryGetProperty("rank", out var rankValue)
                       && rankValue.ValueKind == JsonValueKind.Object
                ? GetString(rankValue, "value")?.Split('/').Last()
                : null;
            var name = row.TryGetProperty("name", out var nameValue)
                       && nameValue.ValueKind == JsonValueKind.Object
                ? GetString(nameValue, "value")
                : null;
            if (!string.IsNullOrWhiteSpace(name))
            {
                ranks.Add((rank, name));
            }
        }

        return new AncestorResult(AncestorState.Loaded, ranks);
    }

    private async Task<string?> GetImageAsync(string language, string title)
    {
        using var doc = await GetJsonAsync(
            $"https://{language}.wikipedia.org/w/api.php?action=query&prop=pageimages&piprop=thumbnail&pithumbsize=1280&format=json&formatversion=2&titles={Uri.EscapeDataString(title)}");
        if (doc is null
            || !doc.RootElement.TryGetProperty("query", out var query)
            || !query.TryGetProperty("pages", out var pages)
            || pages.GetArrayLength() == 0
            || !pages[0].TryGetProperty("thumbnail", out var thumbnail))
        {
            return null;
        }

        var source = GetString(thumbnail, "source");
        return source?.Split('?')[0];
    }

    private async Task<Dictionary<string, ImageInfo>> GetImageInfoAsync(string language, string title)
    {
        var infos = new Dictionary<string, ImageInfo>(StringComparer.OrdinalIgnoreCase);
        using var doc = await TryGetJsonAsync(
            $"https://{language}.wikipedia.org/w/api.php?action=query&generator=images&gimlimit=50&prop=imageinfo&iiprop=url%7Csize%7Cmime%7Cextmetadata&iiurlwidth=1280&iiextmetadatafilter=ImageDescription%7CObjectName%7CCategories%7CDateTimeOriginal%7CArtist%7CLicenseShortName%7CLicenseUrl&iiextmetadatalanguage=en&format=json&formatversion=2&titles={Uri.EscapeDataString(title)}");
        if (doc is null
            || !doc.RootElement.TryGetProperty("query", out var query)
            || !query.TryGetProperty("pages", out var pages))
        {
            return infos;
        }

        foreach (var page in pages.EnumerateArray())
        {
            var fileTitle = GetString(page, "title");
            if (fileTitle is null
                || !page.TryGetProperty("imageinfo", out var list)
                || list.ValueKind != JsonValueKind.Array
                || list.GetArrayLength() == 0)
            {
                continue;
            }

            var ii = list[0];
            var meta = ii.TryGetProperty("extmetadata", out var m) ? m : default;
            infos[FileKey(fileTitle)] = new ImageInfo(
                FileKey(fileTitle),
                GetString(ii, "mime"),
                GetInt(ii, "width"),
                GetInt(ii, "height"),
                GetString(ii, "url"),
                GetString(ii, "thumburl"),
                MetaValue(meta, "ObjectName"),
                MetaValue(meta, "ImageDescription"),
                MetaValue(meta, "Categories"),
                MetaValue(meta, "Artist"),
                MetaValue(meta, "DateTimeOriginal"),
                GetString(ii, "descriptionurl"),
                MetaValue(meta, "LicenseShortName"),
                MetaValue(meta, "LicenseUrl"));
        }

        return infos;
    }

    internal static string? MetaValue(JsonElement meta, string name)
    {
        if (meta.ValueKind != JsonValueKind.Object || !meta.TryGetProperty(name, out var entry))
        {
            return null;
        }

        var value = GetString(entry, "value");
        return value is null ? null : WebUtility.HtmlDecode(Regex.Replace(value, "<[^>]+>", " "));
    }

    private async Task<string?> GetArticleTextAsync(string language, string title)
    {
        using var doc = await TryGetJsonAsync(
            $"https://{language}.wikipedia.org/w/api.php?action=query&prop=extracts&explaintext=1&format=json&formatversion=2&titles={Uri.EscapeDataString(title)}");
        if (doc is null
            || !doc.RootElement.TryGetProperty("query", out var query)
            || !query.TryGetProperty("pages", out var pages)
            || pages.GetArrayLength() == 0)
        {
            return null;
        }

        var text = GetString(pages[0], "extract");
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private async Task<string?> GetWikitextAsync(string language, string title)
    {
        using var doc = await TryGetJsonAsync(
            $"https://{language}.wikipedia.org/w/api.php?action=query&prop=revisions&rvprop=content&rvslots=main&format=json&formatversion=2&titles={Uri.EscapeDataString(title)}");
        if (doc is null
            || !doc.RootElement.TryGetProperty("query", out var query)
            || !query.TryGetProperty("pages", out var pages)
            || pages.GetArrayLength() == 0
            || !pages[0].TryGetProperty("revisions", out var revisions)
            || revisions.GetArrayLength() == 0
            || !revisions[0].TryGetProperty("slots", out var slots)
            || !slots.TryGetProperty("main", out var main))
        {
            return null;
        }

        return GetString(main, "content");
    }

    private async Task<string?> FindFamilyFromTaxonomyAsync(string language, string? start)
    {
        var name = start;
        for (var hop = 0; hop < 5 && !string.IsNullOrWhiteSpace(name); hop++)
        {
            var template = await GetWikitextAsync(language, $"Template:Taxonomy/{name}");
            if (template is null)
            {
                return null;
            }

            var (rank, link, parent) = WikipediaText.ReadTaxonomyTemplate(template);
            if (rank is null)
            {
                return null;
            }

            if (rank.Equals("familia", StringComparison.OrdinalIgnoreCase))
            {
                return link is not null && Regex.IsMatch(link, @"^[A-Z][a-z]+idae$") ? link : null;
            }

            if (!BelowFamilyRanks.Contains(rank, StringComparer.OrdinalIgnoreCase))
            {
                return null;
            }

            name = parent;
        }

        return null;
    }

    private async Task<JsonElement?> GetClaimsAsync(string qid)
    {
        try
        {
            return await GetClaimsCoreAsync(qid);
        }
        catch (Exception exception)
        {
            _logger.LogWarning("Wikidata claims request failed ({Error}) for {Qid}", exception.GetType().Name, qid);
            return null;
        }
    }

    private async Task<JsonElement?> GetClaimsCoreAsync(string qid)
    {
        using var doc = await TryGetJsonAsync(
            $"https://www.wikidata.org/w/api.php?action=wbgetentities&props=claims&format=json&ids={Uri.EscapeDataString(qid)}");
        if (doc is null
            || doc.RootElement.ValueKind != JsonValueKind.Object
            || !doc.RootElement.TryGetProperty("entities", out var entities)
            || entities.ValueKind != JsonValueKind.Object
            || !entities.TryGetProperty(qid, out var entity)
            || entity.ValueKind != JsonValueKind.Object
            || !entity.TryGetProperty("claims", out var claims)
            || claims.ValueKind != JsonValueKind.Object)
        {
            _logger.LogWarning("Wikidata claims returned an invalid response for {Qid}", qid);
            return null;
        }

        return claims.Clone();
    }

    private async Task<JsonDocument?> TryGetJsonAsync(string url)
    {
        if (_clock.Elapsed > OptionalBudget)
        {
            _logger.LogWarning("Skipping optional Wikipedia request after {Seconds}s: {Url}",
                (int)_clock.Elapsed.TotalSeconds, url);
            return null;
        }

        try
        {
            return await GetJsonAsync(url);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException)
        {
            _logger.LogWarning("Optional Wikipedia request failed ({Error}): {Url}", e.GetType().Name, url);
            return null;
        }
    }

    private async Task<JsonDocument?> GetJsonAsync(string url)
    {
        for (var attempt = 1;; attempt++)
        {
            var canRetry = attempt == 1 && _clock.Elapsed < RetryBudget;
            try
            {
                using var cts = new CancellationTokenSource(AttemptTimeout);
                using var response = await _http.GetAsync(url, cts.Token);
                if ((int)response.StatusCode >= 500 && canRetry)
                {
                    _logger.LogWarning("Wikipedia request failed with {Status}, retrying: {Url}",
                        (int)response.StatusCode, url);
                    await Task.Delay(RetryDelay);
                    continue;
                }

                if ((int)response.StatusCode >= 500)
                {
                    throw new HttpRequestException($"Wikipedia answered {(int)response.StatusCode}", null,
                        response.StatusCode);
                }

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Wikipedia request failed with {Status}: {Url}", (int)response.StatusCode, url);
                    return null;
                }

                await using var stream = await response.Content.ReadAsStreamAsync(cts.Token);
                return await JsonDocument.ParseAsync(stream, cancellationToken: cts.Token);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException && canRetry)
            {
                _logger.LogWarning("Wikipedia request failed ({Error}), retrying: {Url}", e.GetType().Name, url);
                await Task.Delay(RetryDelay);
            }
        }
    }

    private static IEnumerable<JsonElement> GetDataValues(JsonElement claims, string property)
    {
        if (!claims.TryGetProperty(property, out var list))
        {
            yield break;
        }

        foreach (var claim in list.EnumerateArray())
        {
            if (GetString(claim, "rank") == "deprecated")
            {
                continue;
            }

            if (claim.TryGetProperty("mainsnak", out var snak)
                && snak.TryGetProperty("datavalue", out var dataValue)
                && dataValue.TryGetProperty("value", out var value))
            {
                yield return value;
            }
        }
    }

    private async Task<string?> GetStatusFromLabelAsync(string qid)
    {
        using var doc = await GetJsonAsync(
            $"https://www.wikidata.org/w/api.php?action=wbgetentities&props=labels&languages=en&format=json&ids={qid}");
        if (doc is null
            || !doc.RootElement.TryGetProperty("entities", out var entities)
            || !entities.TryGetProperty(qid, out var entity)
            || !entity.TryGetProperty("labels", out var labels)
            || !labels.TryGetProperty("en", out var en))
        {
            return null;
        }

        var label = GetString(en, "value")?.Trim().ToLowerInvariant();
        if (label is null)
        {
            return null;
        }

        if (label.EndsWith(" species"))
        {
            label = label[..^" species".Length];
        }

        return IucnStatuses.Values.FirstOrDefault(v => v == label);
    }

    private static IEnumerable<string> GetStringClaims(JsonElement claims, string property)
    {
        return GetDataValues(claims, property)
            .Where(v => v.ValueKind == JsonValueKind.String)
            .Select(v => v.GetString()!);
    }

    private static IEnumerable<string> GetItemClaims(JsonElement claims, string property)
    {
        return GetDataValues(claims, property)
            .Where(v => v.ValueKind == JsonValueKind.Object)
            .Select(v => GetString(v, "id"))
            .Where(id => id is not null)
            .Select(id => id!);
    }

    private static List<decimal> GetQuantities(JsonElement claims, string property, Dictionary<string, decimal> factors)
    {
        var values = new List<decimal>();
        if (!claims.TryGetProperty(property, out var list))
        {
            return values;
        }

        foreach (var claim in list.EnumerateArray())
        {
            if (GetString(claim, "rank") == "deprecated" || !IsAdultOrUnspecified(claim))
            {
                continue;
            }

            if (!claim.TryGetProperty("mainsnak", out var snak)
                || !snak.TryGetProperty("datavalue", out var dataValue)
                || !dataValue.TryGetProperty("value", out var value)
                || value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var unit = GetString(value, "unit")?.Split('/').Last();
            if (unit is null || !factors.TryGetValue(unit, out var factor))
            {
                continue;
            }

            foreach (var key in new[] { "amount", "lowerBound", "upperBound" })
            {
                if (decimal.TryParse(GetString(value, key), NumberStyles.Float, CultureInfo.InvariantCulture,
                        out var number)
                    && number >= 0)
                {
                    values.Add(number * factor);
                }
            }
        }

        return values;
    }

    private static bool IsAdultOrUnspecified(JsonElement claim)
    {
        if (!claim.TryGetProperty("qualifiers", out var qualifiers)
            || !qualifiers.TryGetProperty("P3831", out var roles))
        {
            return true;
        }

        return roles.EnumerateArray().Any(role =>
            role.TryGetProperty("datavalue", out var dv)
            && dv.TryGetProperty("value", out var v)
            && GetString(v, "id") == AdultRole);
    }

    private static string? GetString(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(property, out var value)
               && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
    }

    private static int GetInt(JsonElement element, string property)
    {
        return element.ValueKind == JsonValueKind.Object
               && element.TryGetProperty(property, out var value)
               && value.ValueKind == JsonValueKind.Number
               && value.TryGetInt32(out var number)
            ? number
            : 0;
    }

    private static string Capitalize(string name)
    {
        var trimmed = name.Trim();
        return Truncate(trimmed.Length == 0 ? trimmed : char.ToUpper(trimmed[0]) + trimmed[1..], 120)!;
    }

    private static string? Truncate(string? value, int max)
    {
        return value is null ? null : value.Length <= max ? value : value[..max];
    }

    private enum AncestorState
    {
        Loaded,
        NotATaxon,
        Unavailable
    }

    private sealed record AncestorResult(AncestorState State, List<(string? Rank, string Name)> Ancestors);

    internal sealed record ImageInfo(
        string Title,
        string? Mime,
        int Width,
        int Height,
        string? Url,
        string? ThumbUrl,
        string? ObjectName,
        string? Description,
        string? Categories,
        string? Artist,
        string? Date,
        string? DescriptionUrl = null,
        string? LicenseName = null,
        string? LicenseUrl = null);
}