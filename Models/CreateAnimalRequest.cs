using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Security;
using Microsoft.AspNetCore.Http;

namespace AnimalDatabase.Api.Models;

public class CreateAnimalRequest : IValidatableObject
{
    public const int MaxImagesPerAnimal = 10;

    [Required] [MaxLength(120)] public string CommonName { get; set; } = string.Empty;

    [MaxLength(150)] public string? ScientificName { get; set; }

    [MaxLength(120)] public string? Family { get; set; }

    [MaxLength(40)] public string? TaxonomicClass { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? LengthMmMin { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? LengthMmMax { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? WingspanMmMin { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? WingspanMmMax { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? LegSpanMmMin { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? LegSpanMmMax { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? HeightMmMin { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? HeightMmMax { get; set; }

    [Range(typeof(decimal), "0", "9999999999.999", ParseLimitsInInvariantCulture = true)]
    public decimal? WeightGramsMin { get; set; }

    [Range(typeof(decimal), "0", "9999999999.999", ParseLimitsInInvariantCulture = true)]
    public decimal? WeightGramsMax { get; set; }

    [Range(typeof(decimal), "0", "99999.9", ParseLimitsInInvariantCulture = true)]
    public decimal? LifespanMonthsMin { get; set; }

    [Range(typeof(decimal), "0", "99999.9", ParseLimitsInInvariantCulture = true)]
    public decimal? LifespanMonthsMax { get; set; }

    [MaxLength(40)]
    [AllowedValues("least concern", "near threatened", "vulnerable", "endangered", "critically endangered",
        "extinct in the wild", "extinct", "data deficient", "not evaluated", null)]
    public string? IucnStatus { get; set; }

    [Range(1, int.MaxValue)] public int? IucnTaxonId { get; set; }

    [MaxLength(255)] public string? Habitat { get; set; }

    public List<string> HabitatTypes { get; set; } = new();

    public List<string> RangeAreas { get; set; } = new();

    public List<string> RangeCountries { get; set; } = new();

    [MaxLength(255)] public string? RangeRegion { get; set; }

    public List<string> UnknownFacts { get; set; } = new();

    [MaxLength(20000)] public string? Profile { get; set; }

    // https only, matching the form in the frontend; the check lives in Validate below.
    [MaxLength(500)] [Url] public string? SourceUrl { get; set; }

    public List<CreateAnimalImageRequest> Images { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var isTester = validationContext.GetService(typeof(IHttpContextAccessor)) is IHttpContextAccessor accessor
                       && accessor.HttpContext?.Items.TryGetValue(RequireRoleAttribute.RoleItemKey, out var role) == true
                       && role is Role.Tester;
        if (Images is null)
        {
            yield return new ValidationResult("Photos must be provided as an array.", [nameof(Images)]);
        }
        else if (Images.Count > MaxImagesPerAnimal)
        {
            yield return new ValidationResult($"An animal can have at most {MaxImagesPerAnimal} photos.",
                [nameof(Images)]);
        }

        if (HabitatTypes is null)
        {
            yield return new ValidationResult("Habitat types must be provided as an array.", [nameof(HabitatTypes)]);
        }
        else if (HabitatTypes.Count == 0)
        {
            yield return new ValidationResult("Choose at least one habitat type.", [nameof(HabitatTypes)]);
        }
        else if (HabitatTypes.Count > HabitatTypeCatalog.MaxPerAnimal)
        {
            yield return new ValidationResult(
                $"No more than {HabitatTypeCatalog.MaxPerAnimal} habitat types are allowed.", [nameof(HabitatTypes)]);
        }

        if (HabitatTypes is not null && HabitatTypes.Any(habitatType => !HabitatTypeCatalog.IsAllowed(habitatType)))
        {
            yield return new ValidationResult(
                $"Each habitat type must exactly match one of: {string.Join(", ", HabitatTypeCatalog.Allowed)}.",
                [nameof(HabitatTypes)]);
        }

        var seenHabitatTypes = new HashSet<string?>(StringComparer.Ordinal);
        if (HabitatTypes is not null && HabitatTypes.Any(habitatType => !seenHabitatTypes.Add(habitatType)))
        {
            yield return new ValidationResult("Habitat types must not contain duplicates.", [nameof(HabitatTypes)]);
        }

        if (string.IsNullOrWhiteSpace(Habitat))
        {
            yield return new ValidationResult("Habitat is required.", [nameof(Habitat)]);
        }

        if (string.IsNullOrWhiteSpace(RangeRegion))
        {
            yield return new ValidationResult("Range / region is required.", [nameof(RangeRegion)]);
        }

        // Testers can submit animals but cannot write game facts; their values are ignored by the controller.
        if (!isTester)
        {
            if (RangeAreas is null)
            {
                yield return new ValidationResult("Range areas must be provided as an array.", [nameof(RangeAreas)]);
            }
            else
            {
                if (RangeAreas.Count > RangeAreaCatalog.MaxPerAnimal)
                {
                    yield return new ValidationResult(
                        $"No more than {RangeAreaCatalog.MaxPerAnimal} range areas are allowed.",
                        [nameof(RangeAreas)]);
                }

                if (RangeAreas.Any(area => !RangeAreaCatalog.IsAllowed(area)))
                {
                    yield return new ValidationResult("Each range area must be a valid range area id.",
                        [nameof(RangeAreas)]);
                }

                var seenAreas = new HashSet<string?>(StringComparer.Ordinal);
                if (RangeAreas.Any(area => !seenAreas.Add(area)))
                {
                    yield return new ValidationResult("Range areas must not contain duplicates.",
                        [nameof(RangeAreas)]);
                }

                if (RangeAreas.Count > 1 && RangeAreas.Contains("worldwide", StringComparer.Ordinal))
                {
                    yield return new ValidationResult("Worldwide can't be combined with other areas.",
                        [nameof(RangeAreas)]);
                }
            }

            if (RangeCountries is null)
            {
                yield return new ValidationResult("Range countries must be provided as an array.",
                    [nameof(RangeCountries)]);
            }
            else
            {
                if (RangeCountries.Count > CountryCatalog.MaxPerAnimal)
                {
                    yield return new ValidationResult(
                        $"No more than {CountryCatalog.MaxPerAnimal} range countries are allowed.",
                        [nameof(RangeCountries)]);
                }

                if (RangeCountries.Any(country => !CountryCatalog.IsAllowed(country)))
                {
                    yield return new ValidationResult("Each country must be a valid ISO country code.",
                        [nameof(RangeCountries)]);
                }

                var seenCountries = new HashSet<string?>(StringComparer.Ordinal);
                if (RangeCountries.Any(country => !seenCountries.Add(country)))
                {
                    yield return new ValidationResult("Range countries must not contain duplicates.",
                        [nameof(RangeCountries)]);
                }
            }
        }

        if (UnknownFacts is null)
        {
            yield return new ValidationResult("Unknown facts must be provided as an array.", [nameof(UnknownFacts)]);
        }
        else
        {
            if (UnknownFacts.Any(fact => !UnknownFactCatalog.TryGetLabel(fact, out _)))
            {
                yield return new ValidationResult("Each unknown fact must be a valid fact key.",
                    [nameof(UnknownFacts)]);
            }

            var seenUnknownFacts = new HashSet<string?>(StringComparer.Ordinal);
            if (UnknownFacts.Any(fact => !seenUnknownFacts.Add(fact)))
            {
                yield return new ValidationResult("Unknown facts must not contain duplicates.",
                    [nameof(UnknownFacts)]);
            }

            foreach (var fact in UnknownFacts.Distinct(StringComparer.Ordinal))
            {
                if (!UnknownFactCatalog.TryGetLabel(fact, out var label))
                {
                    continue;
                }

                var range = fact switch
                {
                    "length" => (LengthMmMin, LengthMmMax),
                    "wingspan" => (WingspanMmMin, WingspanMmMax),
                    "legSpan" => (LegSpanMmMin, LegSpanMmMax),
                    "height" => (HeightMmMin, HeightMmMax),
                    "weight" => (WeightGramsMin, WeightGramsMax),
                    "lifespan" => (LifespanMonthsMin, LifespanMonthsMax),
                    _ => ((decimal?)null, (decimal?)null)
                };
                if (range.Item1 is not null || range.Item2 is not null)
                {
                    yield return new ValidationResult($"{label} can't have both a value and Unknown.",
                        [nameof(UnknownFacts)]);
                }
            }
        }

        (string Label, decimal? Min, decimal? Max, string Member)[] ranges =
        [
            ("Length", LengthMmMin, LengthMmMax, nameof(LengthMmMin)),
            ("Wingspan", WingspanMmMin, WingspanMmMax, nameof(WingspanMmMin)),
            ("Leg span", LegSpanMmMin, LegSpanMmMax, nameof(LegSpanMmMin)),
            ("Height", HeightMmMin, HeightMmMax, nameof(HeightMmMin)),
            ("Weight", WeightGramsMin, WeightGramsMax, nameof(WeightGramsMin)),
            ("Lifespan", LifespanMonthsMin, LifespanMonthsMax, nameof(LifespanMonthsMin))
        ];

        if (!string.IsNullOrEmpty(SourceUrl) &&
            !(Uri.TryCreate(SourceUrl, UriKind.Absolute, out var source) && source.Scheme == Uri.UriSchemeHttps))
        {
            yield return new ValidationResult("Source link: only https:// links are allowed.", [nameof(SourceUrl)]);
        }

        foreach (var range in ranges)
        {
            if (range.Min > range.Max)
            {
                yield return new ValidationResult(
                    $"{range.Label}: the minimum can't be larger than the maximum.", [range.Member]);
            }
        }
    }
}