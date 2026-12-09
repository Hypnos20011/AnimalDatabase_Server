namespace AnimalDatabase.Api.Services;

public sealed class IucnSettings
{
    public const string SectionName = "Iucn";

    public string ApiToken { get; set; } = string.Empty;
    public string AuthScheme { get; set; } = string.Empty;
    public string BaseUrl { get; set; } = "https://api.iucnredlist.org/";
    public int DelayBetweenRequestsMs { get; set; } = 1500;
    public int RequestTimeoutSeconds { get; set; } = 10;
    public int VersionCacheHours { get; set; } = 24;

    public bool TokenConfigured => !string.IsNullOrWhiteSpace(ApiToken);
}