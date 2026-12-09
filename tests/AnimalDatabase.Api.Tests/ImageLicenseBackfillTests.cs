using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Tests;

public class ImageLicenseBackfillTests
{
    [Fact]
    public async Task Backfill_fills_only_missing_fields_skips_other_hosts_and_resumes_idempotently()
    {
        var store = new MemoryBackfillStore(
        [
            new ImageLicenseBackfillPhoto
            {
                Id = 1,
                Url = "https://upload.wikimedia.org/wikipedia/commons/1/11/Photo1.jpg",
                Attribution = "Artist / CC BY-SA 4.0"
            },
            new ImageLicenseBackfillPhoto
            {
                Id = 2,
                Url = "https://live.staticflickr.com/photo.jpg",
                Attribution = "Flickr artist"
            },
            new ImageLicenseBackfillPhoto
            {
                Id = 3,
                Url = "https://upload.wikimedia.org/wikipedia/commons/2/22/Photo2.jpg",
                Attribution = "<b>Local photographer</b>",
                LicenseName = "Entered license"
            },
            new ImageLicenseBackfillPhoto
            {
                Id = 4,
                Url = "https://upload.wikimedia.org/wikipedia/commons/3/33/NoDeriv.jpg"
            },
            new ImageLicenseBackfillPhoto
            {
                Id = 5,
                Url = "https://upload.wikimedia.org/wikipedia/commons/4/44/Missing.jpg"
            },
            new ImageLicenseBackfillPhoto
            {
                Id = 6,
                Url = "https://upload.wikimedia.org/wikipedia/commons/5/55/Failed.jpg"
            },
            new ImageLicenseBackfillPhoto
            {
                Id = 7,
                Url = "https://upload.wikimedia.org/wikipedia/commons/6/66/PublicDomain.jpg"
            }
        ]);
        var lookup = new TrackingCreditLookup();
        var worker = new ImageLicenseBackfillWorker(store, lookup, new MediaSettings
        {
            DelayBetweenDownloadsSeconds = 0
        });
        await worker.StartAsync(CancellationToken.None);

        Assert.True(worker.TryStart());
        await lookup.FirstLookupStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.False(worker.TryStart());
        await WaitUntilDone(worker);

        var status = await worker.GetStatusAsync(CancellationToken.None);
        Assert.Equal("done", status.Status);
        Assert.Equal(7, status.Examined);
        Assert.Equal(4, status.Filled);
        Assert.Equal(1, status.AlreadyHadLicense);
        Assert.Equal(1, status.NotWikimedia);
        Assert.Equal(1, status.NotFound);
        Assert.Equal(1, status.Failed);
        Assert.Equal(1, status.NdExisting);
        Assert.Equal(0, status.Remaining);
        Assert.Equal(1, lookup.MaximumConcurrentLookups);
        Assert.Equal("CC BY-SA 4.0", store.Photos[1].LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by-sa/4.0/", store.Photos[1].LicenseUrl);
        Assert.Equal("Artist", store.Photos[1].Attribution);
        Assert.Equal("Entered license", store.Photos[3].LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by/2.0/", store.Photos[3].LicenseUrl);
        Assert.Equal("Local photographer", store.Photos[3].Attribution);
        Assert.Equal("CC BY-ND 4.0", store.Photos[4].LicenseName);
        Assert.Equal("https://upload.wikimedia.org/wikipedia/commons/1/11/Photo1.jpg", store.Photos[1].Url);
        Assert.Equal("Public domain", store.Photos[7].LicenseName);
        Assert.Null(store.Photos[7].LicenseUrl);

        Assert.True(worker.TryStart());
        await WaitUntilDone(worker);
        Assert.Equal(9, lookup.TotalLookups);
        Assert.Equal("CC BY-SA 4.0", store.Photos[1].LicenseName);
        Assert.Equal(4, await store.CountMissingLicensesAsync(CancellationToken.None));
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Backfill_fills_license_for_a_wikipedia_local_upload()
    {
        const string fileName = "Synodontis-nigriventris-Zebra-ZA-GLA31-133.jpg";
        var store = new MemoryBackfillStore(
        [
            new ImageLicenseBackfillPhoto
            {
                Id = 79,
                Url = "https://upload.wikimedia.org/wikipedia/de/7/70/Synodontis-nigriventris-Zebra-ZA-GLA31-133.jpg",
                Attribution = "<a href=\"https://de.wikipedia.org/wiki/Benutzer:Haps\">Benutzer:Haps</a> / CC-by-sa 3.0"
            }
        ]);
        var handler = new FixtureHttpHandler();
        handler.Override($"imageinfo/File_{fileName}", """
        {
          "query": {
            "pages": [{
              "imageinfo": [{
                "descriptionurl": "https://de.wikipedia.org/wiki/Datei:Synodontis-nigriventris-Zebra-ZA-GLA31-133.jpg",
                "extmetadata": {
                  "Artist": { "value": "<a href=\"https://de.wikipedia.org/wiki/Benutzer:Haps\">Benutzer:Haps</a>" },
                  "LicenseShortName": { "value": "CC-by-sa 3.0" },
                  "LicenseUrl": { "value": "https://creativecommons.org/licenses/by-sa/3.0/" }
                }
              }]
            }]
          }
        }
        """);
        var lookup = new ImageCreditLookup(
            new HttpClient(handler) { BaseAddress = new Uri("https://api.openverse.org/") },
            new MediaSettings());
        var worker = new ImageLicenseBackfillWorker(store, lookup, new MediaSettings
        {
            DelayBetweenDownloadsSeconds = 0
        });
        await worker.StartAsync(CancellationToken.None);

        Assert.True(worker.TryStart());
        await WaitUntilDone(worker);

        var photo = store.Photos[79];
        Assert.Equal(1, (await worker.GetStatusAsync(CancellationToken.None)).Filled);
        Assert.Equal("CC-by-sa 3.0", photo.LicenseName);
        Assert.Equal("https://creativecommons.org/licenses/by-sa/3.0/", photo.LicenseUrl);
        Assert.Equal("Benutzer:Haps", photo.Attribution);
        Assert.Equal("de.wikipedia.org", Assert.Single(handler.RequestedUris).Host);
        await worker.StopAsync(CancellationToken.None);
    }

    private static async Task WaitUntilDone(ImageLicenseBackfillWorker worker)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if ((await worker.GetStatusAsync(CancellationToken.None)).Status == "done")
            {
                return;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("The image licence backfill did not finish in time.");
    }

    private sealed class MemoryBackfillStore(IEnumerable<ImageLicenseBackfillPhoto> photos) :
        IImageLicenseBackfillStore
    {
        public Dictionary<int, ImageLicenseBackfillPhoto> Photos { get; } =
            photos.ToDictionary(photo => photo.Id);

        public Task<IReadOnlyList<ImageLicenseBackfillPhoto>> GetMissingLicensePhotosAsync(
            CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<ImageLicenseBackfillPhoto>>(
            Photos.Values
                .Where(photo => string.IsNullOrEmpty(photo.LicenseName) || string.IsNullOrEmpty(photo.LicenseUrl))
                .OrderBy(photo => photo.Id)
                .Select(photo => new ImageLicenseBackfillPhoto
                {
                    Id = photo.Id,
                    Url = photo.Url,
                    Attribution = photo.Attribution,
                    LicenseName = photo.LicenseName,
                    LicenseUrl = photo.LicenseUrl
                })
                .ToList());

        public Task UpdateLicenseFieldsAsync(int id, string? licenseName, string? licenseUrl, string? attribution,
            CancellationToken cancellationToken)
        {
            var photo = Photos[id];
            if (string.IsNullOrEmpty(photo.LicenseName))
            {
                photo.LicenseName = licenseName;
            }

            if (string.IsNullOrEmpty(photo.LicenseUrl))
            {
                photo.LicenseUrl = licenseUrl;
            }

            if (attribution is not null)
            {
                photo.Attribution = attribution;
            }

            return Task.CompletedTask;
        }

        public Task<int> CountMissingLicensesAsync(CancellationToken cancellationToken) => Task.FromResult(
            Photos.Values.Count(photo => string.IsNullOrEmpty(photo.LicenseName) || string.IsNullOrEmpty(photo.LicenseUrl)));
    }

    private sealed class TrackingCreditLookup : IImageCreditLookup
    {
        private int _active;
        private int _total;
        private int _maximumConcurrent;

        public TaskCompletionSource FirstLookupStarted { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int MaximumConcurrentLookups => _maximumConcurrent;
        public int TotalLookups => _total;

        public Task<ImageCredit> LookupAsync(string input, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<AnimalImage>> PrepareForSaveAsync(IReadOnlyList<CreateAnimalImageRequest> images,
            IReadOnlyList<AnimalImage>? storedImages = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AnimalImage>>([]);

        public async Task<ImageCredit?> LookupWikimediaAsync(string fileUrl, bool allowNoDerivatives,
            CancellationToken cancellationToken = default)
        {
            Assert.True(allowNoDerivatives);
            var current = Interlocked.Increment(ref _active);
            Interlocked.Increment(ref _total);
            UpdateMaximum(current);
            FirstLookupStarted.TrySetResult();
            try
            {
                await Task.Delay(5, cancellationToken);
                var name = Path.GetFileName(new Uri(fileUrl).AbsolutePath);
                if (name == "Missing.jpg")
                {
                    return null;
                }

                if (name == "Failed.jpg")
                {
                    throw new HttpRequestException("mock failure");
                }

                var (licenseName, licenseUrl) = name switch
                {
                    "NoDeriv.jpg" => ("CC BY-ND 4.0", "https://creativecommons.org/licenses/by-nd/4.0/"),
                    "Photo2.jpg" => ("CC BY 2.0", "https://creativecommons.org/licenses/by/2.0/"),
                    "PublicDomain.jpg" => ("Public domain", (string?)null),
                    _ => ("CC BY-SA 4.0", "https://creativecommons.org/licenses/by-sa/4.0/")
                };
                return new ImageCredit
                {
                    Url = fileUrl,
                    LicenseName = licenseName,
                    LicenseUrl = licenseUrl
                };
            }
            finally
            {
                Interlocked.Decrement(ref _active);
            }
        }

        private void UpdateMaximum(int current)
        {
            while (current > _maximumConcurrent)
            {
                var previous = _maximumConcurrent;
                if (Interlocked.CompareExchange(ref _maximumConcurrent, current, previous) == previous)
                {
                    return;
                }
            }
        }
    }
}