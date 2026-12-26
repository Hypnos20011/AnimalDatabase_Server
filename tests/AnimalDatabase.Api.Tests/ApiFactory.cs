using System.Net;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace AnimalDatabase.Api.Tests;

internal sealed class ApiFactory : WebApplicationFactory<Program>
{
    public const string PeerHeader = "X-Test-Peer";
    public const string TestKey = "test-admin-key-for-rate-limits";
    public const string TesterKey = "test-tester-key-for-rate-limits";

    private readonly string _environment;
    private readonly Dictionary<string, string?> _settings;
    private readonly IImageCreditLookup? _imageCreditLookup;
    private readonly IImageLicenseBackfill? _imageLicenseBackfill;
    private readonly IIucnBackfill? _iucnBackfill;
    private readonly IIucnBackfillStore? _iucnBackfillStore;
    private readonly IIucnStatusService? _iucnStatusService;
    private readonly IIucnRefreshQueue? _iucnRefreshQueue;
    private readonly IAnimalRepository? _animalRepository;
    private readonly ICommonsPhotoCandidates? _commonsPhotoCandidates;
    private readonly IPhotoCandidateProvider? _inaturalistPhotoCandidates;
    private readonly IAiTextDrafts? _aiTextDrafts;
    private readonly IHabitatTypeReviewRepository? _habitatTypeReviewRepository;
    private readonly IRangeSuggestionService? _rangeSuggestionService;
    private readonly IExtinctAnimalRepository? _dinosaurRepository;

    public ApiFactory(string environment = "Testing", Dictionary<string, string?>? settings = null,
        IImageCreditLookup? imageCreditLookup = null, IImageLicenseBackfill? imageLicenseBackfill = null,
        IIucnBackfill? iucnBackfill = null, IIucnBackfillStore? iucnBackfillStore = null,
        IIucnStatusService? iucnStatusService = null, IIucnRefreshQueue? iucnRefreshQueue = null,
        IAnimalRepository? animalRepository = null, ICommonsPhotoCandidates? commonsPhotoCandidates = null,
        IAiTextDrafts? aiTextDrafts = null, IPhotoCandidateProvider? inaturalistPhotoCandidates = null,
        IHabitatTypeReviewRepository? habitatTypeReviewRepository = null,
        IRangeSuggestionService? rangeSuggestionService = null,
        IExtinctAnimalRepository? dinosaurRepository = null)
    {
        _environment = environment;
        _imageCreditLookup = imageCreditLookup;
        _imageLicenseBackfill = imageLicenseBackfill;
        _iucnBackfill = iucnBackfill;
        _iucnBackfillStore = iucnBackfillStore;
        _iucnStatusService = iucnStatusService;
        _iucnRefreshQueue = iucnRefreshQueue;
        _animalRepository = animalRepository;
        _commonsPhotoCandidates = commonsPhotoCandidates;
        _inaturalistPhotoCandidates = inaturalistPhotoCandidates;
        _aiTextDrafts = aiTextDrafts;
        _habitatTypeReviewRepository = habitatTypeReviewRepository;
        _rangeSuggestionService = rangeSuggestionService;
        _dinosaurRepository = dinosaurRepository;
        _settings = new Dictionary<string, string?>
        {
            ["ConnectionStrings:AnimalDatabase"] = "Server=127.0.0.1;Port=1;Database=none;User=none",
            ["Admin:ApiKey"] = TestKey,
            ["Admin:TesterKey"] = TesterKey
        };
        foreach (var pair in settings ?? new Dictionary<string, string?>())
        {
            _settings[pair.Key] = pair.Value;
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(_environment);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(_settings));
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<ISearchRepository, InMemorySearchRepository>();
            services.AddSingleton<IAnimalRepository>(_animalRepository ?? new EmptyAnimalRepository());
            services.AddSingleton<IExtinctAnimalRepository>(_dinosaurRepository ?? new EmptyExtinctAnimalRepository());
            services.RemoveAll<IRangeSuggestionService>();
            services.AddSingleton<IRangeSuggestionService>(_rangeSuggestionService ?? new FakeRangeSuggestionService());
            if (_habitatTypeReviewRepository is not null)
            {
                services.RemoveAll<IHabitatTypeReviewRepository>();
                services.AddSingleton(_habitatTypeReviewRepository);
            }
            services.RemoveAll<IPhotoCandidateProvider>();
            var commonsCandidates = _commonsPhotoCandidates ?? new EmptyCommonsPhotoCandidates();
            services.AddSingleton<ICommonsPhotoCandidates>(commonsCandidates);
            services.AddSingleton<IPhotoCandidateProvider>(commonsCandidates);
            services.AddSingleton<IPhotoCandidateProvider>(_inaturalistPhotoCandidates
                ?? new EmptyINaturalistPhotoCandidates());
            if (_aiTextDrafts is not null)
            {
                services.AddSingleton(_aiTextDrafts);
                services.AddSingleton<IAiTextDrafts>(_aiTextDrafts);
            }
            services.AddSingleton<IImageCreditLookup, TestImageCreditLookup>();
            services.AddSingleton<IImageLicenseBackfill, TestImageLicenseBackfill>();
            if (_imageCreditLookup is not null)
            {
                services.AddSingleton(_imageCreditLookup);
            }

            if (_imageLicenseBackfill is not null)
            {
                services.AddSingleton(_imageLicenseBackfill);
            }

            if (_iucnBackfill is not null)
            {
                services.AddSingleton(_iucnBackfill);
            }

            if (_iucnBackfillStore is not null)
            {
                services.AddSingleton(_iucnBackfillStore);
            }

            if (_iucnStatusService is not null)
            {
                services.AddSingleton(_iucnStatusService);
            }

            if (_iucnRefreshQueue is not null)
            {
                services.AddSingleton(_iucnRefreshQueue);
            }

            services.AddSingleton<IStartupFilter, TestPeerStartupFilter>();
        });
    }

    private sealed class TestPeerStartupFilter : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
        {
            return app =>
            {
                app.Use(async (context, nextMiddleware) =>
                {
                    var peer = context.Request.Headers[PeerHeader].ToString();
                    context.Connection.RemoteIpAddress = IPAddress.Parse(string.IsNullOrEmpty(peer) ? "127.0.0.1" : peer);
                    await nextMiddleware();
                });
                next(app);
            };
        }
    }

    private sealed class InMemorySearchRepository : ISearchRepository
    {
        public Task<bool> AddAsync(CreateSearchRequest request, CancellationToken cancellationToken = default) =>
            Task.FromResult(true);

        public Task<IReadOnlyList<TopSearch>> GetTopAsync(int limit, int? days,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<TopSearch>>(Array.Empty<TopSearch>());
    }

    private sealed class EmptyAnimalRepository : IAnimalRepository
    {
        public Task<IReadOnlyList<Animal>> GetAllAsync(Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<PagedResult<Animal>> GetPageAsync(Role? viewer, int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<Animal>.Create([], page, pageSize, 0));
        public Task<Animal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult<Animal?>(null);
        public Task<IReadOnlyList<string>> GetEndemicPlacesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);
        public Task<IReadOnlyList<AnimalImage>> GetImagesByAnimalIdAsync(int animalId, Role? viewer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<AnimalImage>>([]);
        public Task<IReadOnlyList<string>> GetImageUrlsByAnimalIdAsync(int animalId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<string>>([]);
        public Task<IReadOnlyDictionary<string, UsedOnAnimal>> FindUsedImagesAsync(IReadOnlySet<string> identityKeys,
            Role? viewer, int? excludedAnimalId = null, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, UsedOnAnimal>>(new Dictionary<string, UsedOnAnimal>());
        public Task<AnimalCreateResult> CreateAsync(CreateAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalWriteResult> UpdateAsync(int id, CreateAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<Animal>> GetPendingAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Animal>>([]);
        public Task<PagedResult<Animal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<Animal>.Create([], page, pageSize, 0));
        public Task<AnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<AnimalReviewResult> RejectAsync(int id, string? note,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class EmptyExtinctAnimalRepository : IExtinctAnimalRepository
    {
        public Task<IReadOnlyList<ExtinctAnimal>> GetAllAsync(Role? viewer, string? period, string? diet, string? group,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimal>>([]);
        public Task<PagedResult<ExtinctAnimal>> GetPageAsync(Role? viewer, string? period, string? diet, string? group,
            int page, int pageSize, CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<ExtinctAnimal>.Create([], page, pageSize, 0));

        public Task<ExtinctAnimal?> GetByIdAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult<ExtinctAnimal?>(null);

        public Task<bool> IsVisibleAsync(int id, Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(false);

        public Task<IReadOnlyList<ExtinctAnimalImage>> GetImagesByExtinctAnimalIdAsync(int dinosaurId, Role? viewer,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimalImage>>([]);

        public Task<ExtinctAnimalCreateResult> CreateAsync(CreateExtinctAnimalRequest request, IReadOnlyList<AnimalImage> images,
            Role submitter, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<ExtinctAnimalWriteResult> UpdateAsync(int id, CreateExtinctAnimalRequest request,
            IReadOnlyList<AnimalImage> images, Role editor, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ExtinctAnimalDeleteResult> DeleteAsync(int id, bool pendingTesterOnly,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<ExtinctAnimal>> GetPendingAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimal>>([]);
        public Task<PagedResult<ExtinctAnimal>> GetPendingPageAsync(int page, int pageSize,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(PagedResult<ExtinctAnimal>.Create([], page, pageSize, 0));

        public Task<IReadOnlyList<ExtinctAnimalNameRow>> ListNamesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExtinctAnimalNameRow>>([]);

        public Task<ExtinctAnimalReviewResult> ApproveAsync(int id, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ExtinctAnimalReviewResult> RejectAsync(int id, string? note,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class EmptyCommonsPhotoCandidates : ICommonsPhotoCandidates
    {
        public string Source => "commons";

        public Task<CommonsPhotoCandidatesResponse> GetAsync(string scientificName, string? cursor, int? animalId,
            Role? viewer, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(scientificName))
            {
                throw new ImageCreditLookupException(400, "Enter a scientific name first.");
            }

            return Task.FromResult(new CommonsPhotoCandidatesResponse(null, null, false, null, 0, 0, [], null,
                new CommonsCandidatesHidden(0, 0)));
        }
    }

    private sealed class EmptyINaturalistPhotoCandidates : IPhotoCandidateProvider
    {
        public string Source => "inaturalist";

        public Task<CommonsPhotoCandidatesResponse> GetAsync(string scientificName, string? cursor, int? animalId,
            Role? viewer, CancellationToken cancellationToken = default) =>
            Task.FromResult(new CommonsPhotoCandidatesResponse(null, null, true, Source, 0, 0, [], null,
                new CommonsCandidatesHidden(0, 0)) { Source = Source });
    }
}
