using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

internal sealed class TestImageCreditLookup : IImageCreditLookup
{
    public Task<ImageCredit> LookupAsync(string input, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ImageCredit { Url = input });

    public Task PrepareForSaveAsync(IReadOnlyList<CreateAnimalImageRequest> images,
        CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<ImageCredit?> LookupWikimediaAsync(string fileUrl, bool allowNoDerivatives,
        CancellationToken cancellationToken = default) => Task.FromResult<ImageCredit?>(null);
}

internal sealed class TestImageLicenseBackfill : IImageLicenseBackfill
{
    public bool TryStart() => true;

    public Task<ImageLicenseBackfillStatus> GetStatusAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new ImageLicenseBackfillStatus());
}