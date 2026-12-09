using System.ComponentModel.DataAnnotations;

namespace AnimalDatabase.Api.Models;

public class CreateAnimalRequest : IValidatableObject
{
    [Required] [MaxLength(120)] public string CommonName { get; set; } = string.Empty;

    [MaxLength(150)] public string? ScientificName { get; set; }

    [MaxLength(120)] public string? Family { get; set; }

    [MaxLength(40)] public string? TaxonomicClass { get; set; }

    public bool IsDomesticated { get; set; }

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

    [MaxLength(255)] public string? RangeRegion { get; set; }

    [MaxLength(20000)] public string? Profile { get; set; }

    // https only, matching the form in the frontend; the check lives in Validate below.
    [MaxLength(500)] [Url] public string? SourceUrl { get; set; }

    public List<CreateAnimalImageRequest> Images { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (HabitatTypes is null)
        {
            yield return new ValidationResult("Habitat types must be provided as an array.", [nameof(HabitatTypes)]);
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