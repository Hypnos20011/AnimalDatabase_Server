namespace AnimalDatabase.Api.Models;

public sealed record RangeAreaOption(string Id, string Name, string Kind);

public static class RangeAreaCatalog
{
    public const int MaxPerAnimal = 12;

    public static IReadOnlyList<RangeAreaOption> Areas { get; } = Array.AsReadOnly(new[]
    {
        new RangeAreaOption("worldwide", "Worldwide", "worldwide"),
        new RangeAreaOption("africa", "Africa", "continent"),
        new RangeAreaOption("antarctica", "Antarctica", "continent"),
        new RangeAreaOption("asia", "Asia", "continent"),
        new RangeAreaOption("europe", "Europe", "continent"),
        new RangeAreaOption("north america", "North America", "continent"),
        new RangeAreaOption("south america", "South America", "continent"),
        new RangeAreaOption("oceania", "Oceania", "continent"),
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
}