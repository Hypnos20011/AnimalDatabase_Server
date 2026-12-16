namespace AnimalDatabase.Api.Models;

public sealed record RangeAreaOption(string Id, string Name, string Kind);

public static class RangeAreaCatalog
{
    public const int MaxPerAnimal = 12;
    public const string LegacyOceaniaId = "oceania";

    public static IReadOnlyList<RangeAreaOption> Areas { get; } = Array.AsReadOnly(new[]
    {
        new RangeAreaOption("worldwide", "Worldwide", "worldwide"),
        new RangeAreaOption("africa", "Africa", "continent"),
        new RangeAreaOption("antarctica", "Antarctica", "continent"),
        new RangeAreaOption("asia", "Asia", "continent"),
        new RangeAreaOption("southeast asia", "Southeast Asia", "region"),
        new RangeAreaOption("europe", "Europe", "continent"),
        new RangeAreaOption("north america", "North America", "continent"),
        new RangeAreaOption("south america", "South America", "continent"),
        new RangeAreaOption("australia", "Australia", "region"),
        new RangeAreaOption("new zealand", "New Zealand", "region"),
        new RangeAreaOption("new guinea", "New Guinea", "region"),
        new RangeAreaOption("pacific islands", "Pacific Islands", "region"),
        new RangeAreaOption("atlantic ocean", "Atlantic Ocean", "ocean"),
        new RangeAreaOption("pacific ocean", "Pacific Ocean", "ocean"),
        new RangeAreaOption("indian ocean", "Indian Ocean", "ocean"),
        new RangeAreaOption("arctic ocean", "Arctic Ocean", "ocean"),
        new RangeAreaOption("southern ocean", "Southern Ocean", "ocean")
    });

    public static IReadOnlyList<RangeAreaOption> FossilAreas { get; } = Array.AsReadOnly(new[]
    {
        new RangeAreaOption("worldwide", "Worldwide", "worldwide"),
        new RangeAreaOption("africa", "Africa", "continent"),
        new RangeAreaOption("antarctica", "Antarctica", "continent"),
        new RangeAreaOption("asia", "Asia", "continent"),
        new RangeAreaOption("europe", "Europe", "continent"),
        new RangeAreaOption("north america", "North America", "continent"),
        new RangeAreaOption("south america", "South America", "continent"),
        new RangeAreaOption(LegacyOceaniaId, "Oceania", "continent"),
        new RangeAreaOption("atlantic ocean", "Atlantic Ocean", "ocean"),
        new RangeAreaOption("pacific ocean", "Pacific Ocean", "ocean"),
        new RangeAreaOption("indian ocean", "Indian Ocean", "ocean"),
        new RangeAreaOption("arctic ocean", "Arctic Ocean", "ocean"),
        new RangeAreaOption("southern ocean", "Southern Ocean", "ocean")
    });

    public static bool IsAllowed(string? id)
    {
        return id is not null && Areas.Any(area => area.Id.Equals(id, StringComparison.Ordinal));
    }

    public static bool IsAllowedInAnimalRequest(string? id)
    {
        return IsAllowed(id) || string.Equals(id, LegacyOceaniaId, StringComparison.Ordinal);
    }

    public static bool IsFossilAreaAllowed(string? id)
    {
        return id is not null && FossilAreas.Any(area => area.Id.Equals(id, StringComparison.Ordinal));
    }
}