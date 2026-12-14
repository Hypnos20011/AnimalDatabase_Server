namespace AnimalDatabase.Api.Services;

public sealed class RangeSettings
{
    public const string SectionName = "Range";

    public bool Enabled { get; set; } = true;
    public int GbifMinRecordsPerCountry { get; set; } = 5;
    public double GbifMinShare { get; set; } = 0.005;
    public int GbifTimeoutSeconds { get; set; } = 8;
    public int IucnTimeoutSeconds { get; set; } = 8;
    public int WormsTimeoutSeconds { get; set; } = 6;
    public int CacheHours { get; set; } = 12;
}