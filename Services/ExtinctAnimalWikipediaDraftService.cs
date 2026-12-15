using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Services;

public sealed class ExtinctAnimalWikipediaDraftService(WikipediaImporter importer) : IExtinctAnimalWikipediaDrafts
{
    public async Task<ExtinctAnimalWikipediaDraft?> ImportAsync(string query, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var isLink = query.Contains("wikipedia.org", StringComparison.OrdinalIgnoreCase);
        var result = isLink && WikipediaImporter.TryParseUrl(query, out var language, out var title)
            ? await importer.ImportAsync(language, title)
            : await importer.ImportByNameAsync(query);
        return result is null ? null : ExtinctAnimalWikipediaDraftMapper.Map(result);
    }
}
