using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public static class ExtinctAnimalFactSourceValidator
{
    public static readonly string[] AllowedFacts =
    [
        "length", "height", "weight", "wingspan", "lived", "diet", "period", "range"
    ];

    private static readonly HashSet<string> AllowedSourceKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "wikipedia", "manual", "ai", "paleobiodb"
    };

    public static string? ValidateAndNormalize(CreateExtinctAnimalRequest request)
    {
        if (request.FactSources is null)
        {
            return null;
        }

        var seenFacts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var source in request.FactSources)
        {
            if (source is null)
            {
                return "Each fact source must be an object.";
            }

            if (!AllowedFacts.Contains(source.Fact, StringComparer.OrdinalIgnoreCase))
            {
                return
                    "Fact source fact must be one of length, height, weight, wingspan, lived, diet, period, or range.";
            }

            var fact = source.Fact.Trim().ToLowerInvariant();
            if (!seenFacts.Add(fact))
            {
                return "A fact source can be provided only once per fact.";
            }

            if (!AllowedSourceKinds.Contains(source.SourceKind))
            {
                return "A fact source sourceKind must be wikipedia, manual, ai, or paleobiodb.";
            }

            if (!string.IsNullOrWhiteSpace(source.DatasetKey))
            {
                return "Fact source datasetKey is not used for extinct animals.";
            }

            if (source.Label?.Length > 200)
            {
                return "Fact source label must be 200 characters or fewer.";
            }

            if (source.Detail?.Length > 100)
            {
                return "Fact source detail must be 100 characters or fewer.";
            }

            if (!string.IsNullOrEmpty(source.SourceUrl)
                && (source.SourceUrl.Length > 500
                    || !Uri.TryCreate(source.SourceUrl, UriKind.Absolute, out var sourceUri)
                    || !sourceUri.IsWellFormedOriginalString()
                    || string.IsNullOrEmpty(sourceUri.Host)
                    || (!sourceUri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                        && !sourceUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))))
            {
                return "Fact source sourceUrl must be an http or https link no longer than 500 characters.";
            }

            if (!HasValue(request, fact))
            {
                return "A fact source cannot be provided when that fact has no value.";
            }

            source.Fact = fact;
            source.SourceKind = source.SourceKind.Trim().ToLowerInvariant();
            source.DatasetKey = null;
            if (string.IsNullOrEmpty(source.SourceUrl))
            {
                source.SourceUrl = null;
            }
        }

        return null;
    }

    public static bool HasValue(CreateExtinctAnimalRequest request, string fact)
    {
        return fact switch
        {
            "length" => request.LengthMmMin is not null || request.LengthMmMax is not null,
            "height" => request.HeightMmMin is not null || request.HeightMmMax is not null,
            "weight" => request.WeightGramsMin is not null || request.WeightGramsMax is not null,
            "wingspan" => request.WingspanMmMin is not null || request.WingspanMmMax is not null,
            "lived" => request.LivedMyaMin is not null || request.LivedMyaMax is not null,
            "diet" => !string.IsNullOrWhiteSpace(request.Diet),
            "period" => !string.IsNullOrWhiteSpace(request.Period),
            "range" => !string.IsNullOrWhiteSpace(request.FossilRegion) || request.FossilAreas.Count > 0,
            _ => false
        };
    }
}
