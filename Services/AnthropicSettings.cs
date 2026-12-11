namespace AnimalDatabase.Api.Services;

public sealed class AnthropicSettings
{
    public const string SectionName = "Anthropic";

    public string ApiKey { get; set; } = "";
    public string Model { get; set; } = "claude-sonnet-5-5";
    public string BaseUrl { get; set; } = "https://api.anthropic.com/";
    public string ApiVersion { get; set; } = "2026-10-21";
    public string WebSearchToolType { get; set; } = "web_search_20250305";
    public int MaxSearches { get; set; } = 5;
    public int MaxTokens { get; set; } = 4096;
    public string Effort { get; set; } = "medium";
    public int TimeoutSeconds { get; set; } = 90;
    public string[] BlockedDomains { get; set; } =
    [
        "wikipedia.org",
        "wikimedia.org",
        "wikispecies.org",
        "wikidata.org",
        "wikiwand.com",
        "dbpedia.org",
        "fandom.com",
        "everybodywiki.com"
    ];

    public bool KeyConfigured => !string.IsNullOrWhiteSpace(ApiKey);
}