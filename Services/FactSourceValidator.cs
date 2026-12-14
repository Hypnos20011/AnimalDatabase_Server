using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public static class FactSourceValidator
{
    private static readonly HashSet<string> AllowedFacts = new(StringComparer.OrdinalIgnoreCase)
    {
        "length", "height", "weight", "lifespan", "wingspan", "leg_span"
    };
    private static readonly HashSet<string> AllowedSourceKinds = new(StringComparer.OrdinalIgnoreCase)
    {
        "dataset", "wikipedia", "eol", "ai", "manual"
    };

    public static async Task<string?> ValidateAndNormalizeAsync(CreateAnimalRequest request,
        ITraitDatasetStore traitDatasetStore, CancellationToken cancellationToken = default)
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

            if (!AllowedFacts.Contains(source.Fact))
            {
                return "Fact source fact must be one of length, height, weight, lifespan, wingspan, or leg_span.";
            }

            var fact = source.Fact.Trim().ToLowerInvariant();
            if (!seenFacts.Add(fact))
            {
                return "A fact source can be provided only once per fact.";
            }

            if (!AllowedSourceKinds.Contains(source.SourceKind))
            {
                return "Fact source sourceKind must be dataset, wikipedia, eol, ai, or manual.";
            }

            var sourceKind = source.SourceKind.Trim().ToLowerInvariant();
            var datasetKey = string.IsNullOrWhiteSpace(source.DatasetKey) ? null : source.DatasetKey.Trim();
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
                    || !sourceUri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                    && !sourceUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)))
            {
                return "Fact source sourceUrl must be an http or https link no longer than 500 characters.";
            }

            if (sourceKind == "dataset")
            {
                if (datasetKey is null || datasetKey.Length > 20)
                {
                    return "Fact source datasetKey is required for dataset sources.";
                }

                if (!await traitDatasetStore.ContainsDatasetAsync(datasetKey, cancellationToken))
                {
                    return "Fact source datasetKey must match an imported dataset.";
                }
            }
            else if (datasetKey is not null)
            {
                return "Fact source datasetKey is only allowed for dataset sources.";
            }

            if (HasNoValue(request, fact))
            {
                return "A fact source cannot be provided when that fact has no value.";
            }

            source.Fact = fact;
            source.SourceKind = sourceKind;
            source.DatasetKey = datasetKey;
            if (string.IsNullOrEmpty(source.SourceUrl))
            {
                source.SourceUrl = null;
            }
        }

        return null;
    }

    private static bool HasNoValue(CreateAnimalRequest request, string fact)
    {
        var (min, max) = fact switch
        {
            "length" => (request.LengthMmMin, request.LengthMmMax),
            "height" => (request.HeightMmMin, request.HeightMmMax),
            "weight" => (request.WeightGramsMin, request.WeightGramsMax),
            "lifespan" => (request.LifespanMonthsMin, request.LifespanMonthsMax),
            "wingspan" => (request.WingspanMmMin, request.WingspanMmMax),
            "leg_span" => (request.LegSpanMmMin, request.LegSpanMmMax),
            _ => ((decimal?)null, null)
        };
        return min is null && max is null;
    }
}