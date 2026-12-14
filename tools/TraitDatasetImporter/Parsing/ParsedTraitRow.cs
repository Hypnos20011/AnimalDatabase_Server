namespace TraitDatasetImporter.Parsing;

internal sealed record ParsedTraitRow(
    string? SourceName,
    string? SourceTaxonId = null,
    decimal? LengthMm = null,
    string? LengthKind = null,
    decimal? MassGrams = null,
    string? MassKind = null,
    decimal? LifespanMonths = null,
    string? LifespanOrigin = null,
    string? ActivityPattern = null,
    string? DataQuality = null,
    string? SampleSize = null);