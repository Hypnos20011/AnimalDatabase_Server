using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public static class IucnStatusMapper
{
    public static bool TryMap(string? categoryCode, out string status)
    {
        status = categoryCode?.ToUpperInvariant() switch
        {
            "LC" or "LR/LC" => IucnStatusCatalog.LeastConcern,
            "NT" or "LR/NT" => IucnStatusCatalog.NearThreatened,
            "VU" => IucnStatusCatalog.Vulnerable,
            "EN" => IucnStatusCatalog.Endangered,
            "CR" => IucnStatusCatalog.CriticallyEndangered,
            "EW" => IucnStatusCatalog.ExtinctInTheWild,
            "EX" => IucnStatusCatalog.Extinct,
            "DD" => IucnStatusCatalog.DataDeficient,
            _ => string.Empty
        };

        return status.Length > 0;
    }
}