using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Models;

public sealed record LicenseCatalogEntry(string Id, string Name, string? Url);

public enum LicenseRejectionReason
{
    NoDerivatives,
    NonCommercial,
    NotListed,
    Unknown
}

public sealed record LicenseClassificationResult(
    bool Allowed,
    string? Name,
    string? Url,
    LicenseRejectionReason? Reason);

public static class LicenseCatalog
{
    public static IReadOnlyList<LicenseCatalogEntry> Pickable { get; } = Array.AsReadOnly(new[]
    {
        new LicenseCatalogEntry("cc0", "CC0", "https://creativecommons.org/publicdomain/zero/1.0/"),
        new LicenseCatalogEntry("public-domain", "Public domain", null),
        new LicenseCatalogEntry("cc-by-2.0", "CC BY 2.0", "https://creativecommons.org/licenses/by/2.0/"),
        new LicenseCatalogEntry("cc-by-2.5", "CC BY 2.5", "https://creativecommons.org/licenses/by/2.5/"),
        new LicenseCatalogEntry("cc-by-3.0", "CC BY 3.0", "https://creativecommons.org/licenses/by/3.0/"),
        new LicenseCatalogEntry("cc-by-4.0", "CC BY 4.0", "https://creativecommons.org/licenses/by/4.0/"),
        new LicenseCatalogEntry("cc-by-sa-2.0", "CC BY-SA 2.0", "https://creativecommons.org/licenses/by-sa/2.0/"),
        new LicenseCatalogEntry("cc-by-sa-2.5", "CC BY-SA 2.5", "https://creativecommons.org/licenses/by-sa/2.5/"),
        new LicenseCatalogEntry("cc-by-sa-3.0", "CC BY-SA 3.0", "https://creativecommons.org/licenses/by-sa/3.0/"),
        new LicenseCatalogEntry("cc-by-sa-4.0", "CC BY-SA 4.0", "https://creativecommons.org/licenses/by-sa/4.0/"),
        new LicenseCatalogEntry("cc-by-nc-2.0", "CC BY-NC 2.0", "https://creativecommons.org/licenses/by-nc/2.0/"),
        new LicenseCatalogEntry("cc-by-nc-2.5", "CC BY-NC 2.5", "https://creativecommons.org/licenses/by-nc/2.5/"),
        new LicenseCatalogEntry("cc-by-nc-3.0", "CC BY-NC 3.0", "https://creativecommons.org/licenses/by-nc/3.0/"),
        new LicenseCatalogEntry("cc-by-nc-4.0", "CC BY-NC 4.0", "https://creativecommons.org/licenses/by-nc/4.0/"),
        new LicenseCatalogEntry("cc-by-nc-sa-2.0", "CC BY-NC-SA 2.0",
            "https://creativecommons.org/licenses/by-nc-sa/2.0/"),
        new LicenseCatalogEntry("cc-by-nc-sa-2.5", "CC BY-NC-SA 2.5",
            "https://creativecommons.org/licenses/by-nc-sa/2.5/"),
        new LicenseCatalogEntry("cc-by-nc-sa-3.0", "CC BY-NC-SA 3.0",
            "https://creativecommons.org/licenses/by-nc-sa/3.0/"),
        new LicenseCatalogEntry("cc-by-nc-sa-4.0", "CC BY-NC-SA 4.0",
            "https://creativecommons.org/licenses/by-nc-sa/4.0/")
    });

    public static LicenseClassificationResult Classify(string? name, string? url = null)
    {
        var nameClassification = ClassifyName(name);
        if (nameClassification.Reason == LicenseRejectionReason.NoDerivatives)
        {
            return nameClassification;
        }

        if (!string.IsNullOrWhiteSpace(url) && Uri.TryCreate(url, UriKind.Absolute, out var uri)
                                            && uri.Scheme is "http" or "https"
                                            && (uri.Host.Equals("creativecommons.org",
                                                    StringComparison.OrdinalIgnoreCase)
                                                || uri.Host.Equals("www.creativecommons.org",
                                                    StringComparison.OrdinalIgnoreCase)))
        {
            var urlClassification = ClassifyCreativeCommonsUrl(uri);
            if (urlClassification is not null)
            {
                return urlClassification;
            }
        }

        return ClassifyName(name);
    }

    private static LicenseClassificationResult? ClassifyCreativeCommonsUrl(Uri uri)
    {
        var path = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (path.Length == 3 && path[0].Equals("publicdomain", StringComparison.OrdinalIgnoreCase)
                             && path[1].Equals("zero", StringComparison.OrdinalIgnoreCase)
                             && Regex.IsMatch(path[2], @"^\d+\.\d+$", RegexOptions.CultureInvariant))
        {
            return Allowed(Pickable[0]);
        }

        if (path.Length == 3 && path[0].Equals("publicdomain", StringComparison.OrdinalIgnoreCase)
                             && path[1].Equals("mark", StringComparison.OrdinalIgnoreCase)
                             && path[2] == "1.0")
        {
            return Allowed(Pickable[1]);
        }

        if (path.Length is < 3 or > 4 || !path[0].Equals("licenses", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var family = path[1].ToLowerInvariant();
        var version = path[2];
        var port = path.Length == 4 ? path[3].ToLowerInvariant() : null;
        if (family.Contains("nd", StringComparison.Ordinal))
        {
            return Rejected(LicenseRejectionReason.NoDerivatives);
        }

        if (!Regex.IsMatch(version, @"^\d+\.\d+$", RegexOptions.CultureInvariant)
            || (port is not null && !Regex.IsMatch(port, "^[a-z]{2}$", RegexOptions.CultureInvariant)))
        {
            return Rejected(LicenseRejectionReason.NotListed);
        }

        var displayFamily = family switch
        {
            "by" => "CC BY",
            "by-sa" => "CC BY-SA",
            "by-nc" => "CC BY-NC",
            "by-nc-sa" => "CC BY-NC-SA",
            _ => null
        };
        if (displayFamily is null)
        {
            return Rejected(LicenseRejectionReason.NotListed);
        }

        var displayName = $"{displayFamily} {version}" + (port is null ? string.Empty : $" {port}");
        var licenseUrl = $"https://creativecommons.org/licenses/{family}/{version}/"
                         + (port is null ? string.Empty : $"{port}/");
        return new LicenseClassificationResult(true, displayName, licenseUrl, null);
    }

    private static LicenseClassificationResult ClassifyName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return Rejected(LicenseRejectionReason.Unknown);
        }

        var normalized = Regex.Replace(name.Trim().Replace('-', ' '), @"\s+", " ").ToUpperInvariant();
        if (normalized.Contains("NO DERIV", StringComparison.Ordinal)
            || normalized.Contains("NODERIV", StringComparison.Ordinal)
            || Regex.IsMatch(normalized, @"(^| )ND($| )", RegexOptions.CultureInvariant))
        {
            return Rejected(LicenseRejectionReason.NoDerivatives);
        }

        if (normalized is "CC0" or "PDM" or "PUBLIC DOMAIN" or "PUBLIC DOMAIN MARK")
        {
            return Allowed(normalized == "CC0" ? Pickable[0] : Pickable[1]);
        }

        var match = Regex.Match(normalized, @"^CC BY(?:( SA| NC(?: SA)?))? (\d+\.\d+)(?: ([A-Z]{2}))?$",
            RegexOptions.CultureInvariant);
        if (match.Success)
        {
            var family = match.Groups[1].Value switch
            {
                " SA" => "by-sa",
                " NC" => "by-nc",
                " NC SA" => "by-nc-sa",
                _ => "by"
            };
            var namePrefix = family switch
            {
                "by-sa" => "CC BY-SA",
                "by-nc" => "CC BY-NC",
                "by-nc-sa" => "CC BY-NC-SA",
                _ => "CC BY"
            };
            var version = match.Groups[2].Value;
            var port = match.Groups[3].Success ? match.Groups[3].Value.ToLowerInvariant() : null;
            var canonicalName = $"{namePrefix} {version}" + (port is null ? string.Empty : $" {port}");
            var canonicalUrl = $"https://creativecommons.org/licenses/{family}/{version}/"
                               + (port is null ? string.Empty : $"{port}/");
            return new LicenseClassificationResult(true, canonicalName, canonicalUrl, null);
        }

        if (normalized.Contains("GFDL", StringComparison.Ordinal)
            || normalized.Contains("FAL", StringComparison.Ordinal)
            || normalized is "ATTRIBUTION" or "NO RESTRICTIONS"
            || normalized.Contains("KOGL", StringComparison.Ordinal)
            || normalized.Contains("FAIR USE", StringComparison.Ordinal)
            || normalized.Contains("NON FREE", StringComparison.Ordinal))
        {
            return Rejected(LicenseRejectionReason.NotListed);
        }

        return Rejected(LicenseRejectionReason.Unknown);
    }

    private static LicenseClassificationResult Allowed(LicenseCatalogEntry entry)
    {
        return new LicenseClassificationResult(true, entry.Name, entry.Url, null);
    }

    private static LicenseClassificationResult Rejected(LicenseRejectionReason reason)
    {
        return new LicenseClassificationResult(false, null, null, reason);
    }
}