using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Data;

public interface IImageLicenseBackfillStore
{
    Task<IReadOnlyList<ImageLicenseBackfillPhoto>> GetMissingLicensePhotosAsync(CancellationToken cancellationToken);

    Task UpdateLicenseFieldsAsync(int id, string? licenseName, string? licenseUrl, string? attribution,
        CancellationToken cancellationToken);

    Task<int> CountMissingLicensesAsync(CancellationToken cancellationToken);
}