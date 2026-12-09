namespace AnimalDatabase.Api.Services;

public static class IucnStatusMapper
{
    public static bool TryMap(string? categoryCode, out string status)
    {
        status = categoryCode?.ToUpperInvariant() switch
        {
            "LC" or "LR/LC" => "least concern",
            "NT" or "LR/NT" => "near threatened",
            "VU" => "vulnerable",
            "EN" => "endangered",
            "CR" => "critically endangered",
            "EW" => "extinct in the wild",
            "EX" => "extinct",
            "DD" => "data deficient",
            _ => string.Empty
        };

        return status.Length > 0;
    }
}