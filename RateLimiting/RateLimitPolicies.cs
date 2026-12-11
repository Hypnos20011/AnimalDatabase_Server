namespace AnimalDatabase.Api.RateLimiting;

public static class RateLimitPolicies
{
    public const string WikipediaImport = "wikipedia-import";
    public const string SearchLog = "search-log";
    public const string AdminCheck = "admin-check";
    public const string CommonsCandidates = "commons-candidates";
    public const string AiTextDraft = "ai-text-draft";
}