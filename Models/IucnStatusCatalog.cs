namespace AnimalDatabase.Api.Models;

public static class IucnStatusCatalog
{
    public const string LeastConcern = "least concern";
    public const string NearThreatened = "near threatened";
    public const string Vulnerable = "vulnerable";
    public const string Endangered = "endangered";
    public const string CriticallyEndangered = "critically endangered";
    public const string ExtinctInTheWild = "extinct in the wild";
    public const string Extinct = "extinct";
    public const string DataDeficient = "data deficient";
    public const string NotEvaluated = "not evaluated";

    private static readonly HashSet<string> AllowedStatuses = new(Allowed, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<string> Allowed { get; } = Array.AsReadOnly(
    [
        LeastConcern,
        NearThreatened,
        Vulnerable,
        Endangered,
        CriticallyEndangered,
        ExtinctInTheWild,
        Extinct,
        DataDeficient,
        NotEvaluated
    ]);

    public static bool IsAllowed(string status)
    {
        return AllowedStatuses.Contains(status.Trim());
    }

    public static string? Normalize(string? status)
    {
        if (string.IsNullOrWhiteSpace(status))
        {
            return null;
        }

        return status.Trim().ToLowerInvariant();
    }
}