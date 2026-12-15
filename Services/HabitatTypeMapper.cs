using System.Text.RegularExpressions;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public static class HabitatTypeMapper
{
    private static readonly RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
                                                                           | RegexOptions.Compiled;

    private static readonly HabitatKeyword[] Keywords =
    [
        new("tropical rainforest", @"\brainforests?\b"),
        new("forest", @"\bforests?\b|\bwoodlands?\b"),
        new("grassland", @"\bgrasslands?\b"),
        new("savanna", @"\bsavann(?:a|ah)s?\b"),
        new("desert", @"\bdeserts?\b"),
        new("mountains", @"\bmountains?\b"),
        new("wetland", @"\bwetlands?\b|\bswamps?\b|\bmarsh(?:es)?\b|\bbogs?\b|\bfens?\b"),
        new("freshwater", @"\bfresh[\s-]?waters?\b|\brivers?\b|\blakes?\b|\bstreams?\b|\bponds?\b"),
        new("ocean", @"\boceans?\b|(?<!deep[\s-])\bseas?\b"),
        new("deep sea", @"\bdeep[\s-]sea\b|\babyss(?:al)?\b|\bbathyal\b|\bdeep[\s-]waters?\b"),
        new("underground", @"\bunderground\b|\bsubterranean\b"),
        new("coral reef", @"\bcoral[\s-]+reefs?\b|\breefs?\b"),
        new("coast",
            @"\btide[\s-]pools?\b|\brocky[\s-]+shores?\b|\bcliffs?\b|\bbeaches?\b|\bshores?\b|\bcoasts?\b|\bcoastal\b"),
        new("mangroves", @"\bmangroves?\b"),
        new("caves", @"\bcaves?\b"),
        new("islands",
            @"\bisland[\s-]+(?:habitats?|ecosystems?|forests?|woodlands?|wetlands?|scrublands?|shrublands?|shores?|coasts?|mangroves?|caves?|reefs?)\b|\b(?:inhabits?|inhabiting)\s+(?:the\s+)?islands?\b|\b(?:lives?|living|dwells?|occurs?|found|native)\s+(?:on|among|across)\s+(?:the\s+)?islands?\b"),
        new("scrubland", @"\bscrublands?\b|\bscrub\b|\bshrubs?\b|\bshrublands?\b|\bheaths?\b|\bheathlands?\b"),
        new("tundra", @"\btundras?\b"),
        new("urban", @"\bcit(?:y|ies)\b|\burban\b|\bgardens?\b")
    ];

    public static List<string> Suggest(string? habitatText)
    {
        if (string.IsNullOrWhiteSpace(habitatText))
        {
            return [];
        }

        var matches = new List<(int Index, int Order, string HabitatType)>();
        for (var order = 0; order < Keywords.Length; order++)
        {
            var keyword = Keywords[order];
            var match = Regex.Match(habitatText, keyword.Pattern, Options);
            if (match.Success)
            {
                matches.Add((match.Index, order, keyword.HabitatType));
            }
        }

        return matches.OrderBy(match => match.Index)
            .ThenBy(match => match.Order)
            .Select(match => match.HabitatType)
            .Distinct(StringComparer.Ordinal)
            .Take(HabitatTypeCatalog.MaxPerAnimal)
            .ToList();
    }

    private sealed record HabitatKeyword(string HabitatType, string Pattern);
}