using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public sealed class PaleobiologyDatabaseClient(HttpClient http) : IPaleobiologyDatabase
{
    public async Task<ExtinctAnimalSuggestionResponse> LookupAsync(string scientificName,
        CancellationToken cancellationToken = default)
    {
        var name = Uri.EscapeDataString(scientificName.Trim());
        var taxonJson = await http.GetStringAsync(
            "data1.2/taxa/single.json?name=" + name + "&show=app,classext,ecospace,attr&vocab=pbdb",
            cancellationToken);
        string? occurrenceJson = null;
        try
        {
            occurrenceJson = await http.GetStringAsync(
                "data1.2/occs/list.json?taxon_name=" + name + "&show=loc&limit=200&vocab=pbdb",
                cancellationToken);
        }
        catch (HttpRequestException)
        {
            occurrenceJson = null;
        }

        var suggestion = PaleobiologyDatabaseParser.Parse(scientificName, taxonJson, occurrenceJson);
        if (occurrenceJson is null && suggestion.Found)
        {
            suggestion.Warnings.Add("Fossil occurrences could not be loaded.");
        }

        return suggestion;
    }
}
