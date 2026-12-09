using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

internal sealed class TestImageCreditLookup : IImageCreditLookup
{
    public Task<ImageCredit> LookupAsync(string input, CancellationToken cancellationToken = default) =>
        Task.FromResult(new ImageCredit { Url = input });

    public Task<IReadOnlyList<AnimalImage>> PrepareForSaveAsync(IReadOnlyList<CreateAnimalImageRequest> images,
        IReadOnlyList<AnimalImage>? storedImages = null, CancellationToken cancellationToken = default)
    {
        storedImages ??= [];
        IReadOnlyList<AnimalImage> prepared = images.Select(image =>
        {
            var storedImage = storedImages.FirstOrDefault(existing =>
                AnimalImageIdentity.Matches(image.Url, existing.Url));
            return new AnimalImage
            {
                Id = storedImage?.Id ?? 0,
                Kind = image.Kind,
                Url = AnimalImageIdentity.Normalize(image.Url),
                Caption = image.Caption,
                Attribution = image.Attribution,
                SourcePageUrl = image.SourcePageUrl,
                LicenseName = image.LicenseName,
                LicenseUrl = image.LicenseUrl,
                OpenverseId = storedImage?.OpenverseId,
                FocusX = image.FocusX,
                FocusY = image.FocusY
            };
        }).ToArray();
        return Task.FromResult(prepared);
    }

    public Task<ImageCredit?> LookupWikimediaAsync(string fileUrl, bool allowNoDerivatives,
        CancellationToken cancellationToken = default) => Task.FromResult<ImageCredit?>(null);
}

internal sealed class TestImageLicenseBackfill : IImageLicenseBackfill
{
    public bool TryStart() => true;

    public Task<ImageLicenseBackfillStatus> GetStatusAsync(CancellationToken cancellationToken) =>
        Task.FromResult(new ImageLicenseBackfillStatus());
}