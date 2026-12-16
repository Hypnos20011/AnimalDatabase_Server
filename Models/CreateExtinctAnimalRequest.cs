using System.ComponentModel.DataAnnotations;
using AnimalDatabase.Api.Security;

namespace AnimalDatabase.Api.Models;

public class CreateExtinctAnimalRequest : IValidatableObject
{
    public const int MaxImagesPerExtinctAnimal = 10;
    private string? _diet;
    private string? _group;
    private string? _locomotion;
    private string? _period;

    [Required] [MaxLength(120)] public string CommonName { get; set; } = string.Empty;

    [MaxLength(150)] public string? ScientificName { get; set; }

    [MaxLength(200)] public string? NameMeaning { get; set; }

    [MaxLength(80)] public string? Clade { get; set; }

    [MaxLength(120)] public string? Family { get; set; }

    public string? Group
    {
        get => _group;
        set => _group = ExtinctAnimalGroupCatalog.Normalize(value);
    }

    public string? Period
    {
        get => _period;
        set => _period = ExtinctAnimalPeriodCatalog.Normalize(value);
    }

    [MaxLength(120)] public string? PeriodStage { get; set; }

    [Range(typeof(decimal), "0", "99999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? LivedMyaMin { get; set; }

    [Range(typeof(decimal), "0", "99999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? LivedMyaMax { get; set; }

    public string? Diet
    {
        get => _diet;
        set => _diet = ExtinctAnimalDietCatalog.Normalize(value);
    }

    public string? Locomotion
    {
        get => _locomotion;
        set => _locomotion = ExtinctAnimalLocomotionCatalog.Normalize(value);
    }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? LengthMmMin { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? LengthMmMax { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? HeightMmMin { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? HeightMmMax { get; set; }

    [Range(typeof(decimal), "0", "9999999999.999", ParseLimitsInInvariantCulture = true)]
    public decimal? WeightGramsMin { get; set; }

    [Range(typeof(decimal), "0", "9999999999.999", ParseLimitsInInvariantCulture = true)]
    public decimal? WeightGramsMax { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? WingspanMmMin { get; set; }

    [Range(typeof(decimal), "0", "9999999.99", ParseLimitsInInvariantCulture = true)]
    public decimal? WingspanMmMax { get; set; }

    public List<string> FossilAreas { get; set; } = new();

    [MaxLength(255)] public string? FossilRegion { get; set; }

    [Range(1, 9999)] public int? DiscoveredYear { get; set; }

    [Range(1, 9999)] public int? ExtinctYear { get; set; }

    [MaxLength(200)] public string? NamedBy { get; set; }

    public List<string> UnknownFacts { get; set; } = new();

    [MaxLength(20000)] public string? Profile { get; set; }

    [MaxLength(500)] [Url] public string? SourceUrl { get; set; }

    public List<CreateAnimalImageRequest> Images { get; set; } = new();

    public List<AnimalFactSource>? FactSources { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Period) || !ExtinctAnimalPeriodCatalog.IsAllowed(Period))
        {
            yield return new ValidationResult(
                $"Period must be one of: {string.Join(", ", ExtinctAnimalPeriodCatalog.Allowed)}.",
                [nameof(Period)]);
        }

        if (string.IsNullOrWhiteSpace(Group) || !ExtinctAnimalGroupCatalog.IsAllowed(Group))
        {
            yield return new ValidationResult(
                $"Group must be one of: {string.Join(", ", ExtinctAnimalGroupCatalog.Allowed)}.",
                [nameof(Group)]);
        }

        if (string.IsNullOrWhiteSpace(Diet) || !ExtinctAnimalDietCatalog.IsAllowed(Diet))
        {
            yield return new ValidationResult(
                $"Diet must be one of: {string.Join(", ", ExtinctAnimalDietCatalog.Allowed)}.",
                [nameof(Diet)]);
        }

        if (string.IsNullOrWhiteSpace(Locomotion) || !ExtinctAnimalLocomotionCatalog.IsAllowed(Locomotion))
        {
            yield return new ValidationResult(
                $"Locomotion must be one of: {string.Join(", ", ExtinctAnimalLocomotionCatalog.Allowed)}.",
                [nameof(Locomotion)]);
        }

        var isTester = validationContext.GetService(typeof(IHttpContextAccessor)) is IHttpContextAccessor accessor
                       && accessor.HttpContext?.Items.TryGetValue(RequireRoleAttribute.RoleItemKey, out var role) ==
                       true
                       && role is Role.Tester;

        if (string.IsNullOrWhiteSpace(FossilRegion))
        {
            yield return new ValidationResult("Fossil region is required.", [nameof(FossilRegion)]);
        }
        else
        {
            FossilRegion = FossilRegion.Trim();
        }

        if (Images is null)
        {
            yield return new ValidationResult("Photos must be provided as an array.", [nameof(Images)]);
        }
        else if (Images.Count > MaxImagesPerExtinctAnimal)
        {
            yield return new ValidationResult($"An extinct animal can have at most {MaxImagesPerExtinctAnimal} photos.",
                [nameof(Images)]);
        }

        if (!isTester)
        {
            if (FossilAreas is null)
            {
                yield return new ValidationResult("Fossil areas must be provided as an array.", [nameof(FossilAreas)]);
            }
            else
            {
                if (FossilAreas.Count > RangeAreaCatalog.MaxPerAnimal)
                {
                    yield return new ValidationResult(
                        $"No more than {RangeAreaCatalog.MaxPerAnimal} fossil areas are allowed.",
                        [nameof(FossilAreas)]);
                }

                if (FossilAreas.Any(area => !RangeAreaCatalog.IsFossilAreaAllowed(area)))
                {
                    yield return new ValidationResult("Each fossil area must be a valid range area id.",
                        [nameof(FossilAreas)]);
                }

                var seenAreas = new HashSet<string?>(StringComparer.Ordinal);
                if (FossilAreas.Any(area => !seenAreas.Add(area)))
                {
                    yield return new ValidationResult("Fossil areas must not contain duplicates.",
                        [nameof(FossilAreas)]);
                }

                if (FossilAreas.Count > 1 && FossilAreas.Contains("worldwide", StringComparer.Ordinal))
                {
                    yield return new ValidationResult("Worldwide can't be combined with other areas.",
                        [nameof(FossilAreas)]);
                }
            }
        }

        if (UnknownFacts is null)
        {
            yield return new ValidationResult("Unknown facts must be provided as an array.", [nameof(UnknownFacts)]);
        }
        else
        {
            if (UnknownFacts.Any(fact => !ExtinctAnimalUnknownFactCatalog.TryGetLabel(fact, out _)))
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
                if (!ExtinctAnimalUnknownFactCatalog.TryGetLabel(fact, out var label))
                {
                    continue;
                }

                var range = fact switch
                {
                    "length" => (LengthMmMin, LengthMmMax),
                    "wingspan" => (WingspanMmMin, WingspanMmMax),
                    "height" => (HeightMmMin, HeightMmMax),
                    "weight" => (WeightGramsMin, WeightGramsMax),
                    "lived" => (LivedMyaMin, LivedMyaMax),
                    _ => ((decimal?)null, (decimal?)null)
                };
                if (range.Item1 is not null || range.Item2 is not null)
                {
                    yield return new ValidationResult($"{label} can't have both a value and Unknown.",
                        [nameof(UnknownFacts)]);
                }
            }
        }

        if (!string.IsNullOrEmpty(SourceUrl) &&
            !(Uri.TryCreate(SourceUrl, UriKind.Absolute, out var source) && source.Scheme == Uri.UriSchemeHttps))
        {
            yield return new ValidationResult("Source link: only https:// links are allowed.", [nameof(SourceUrl)]);
        }

        (string Label, decimal? Min, decimal? Max, string Member)[] ranges =
        [
            ("Length", LengthMmMin, LengthMmMax, nameof(LengthMmMin)),
            ("Wingspan", WingspanMmMin, WingspanMmMax, nameof(WingspanMmMin)),
            ("Height", HeightMmMin, HeightMmMax, nameof(HeightMmMin)),
            ("Weight", WeightGramsMin, WeightGramsMax, nameof(WeightGramsMin)),
            ("Lived", LivedMyaMin, LivedMyaMax, nameof(LivedMyaMin))
        ];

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
