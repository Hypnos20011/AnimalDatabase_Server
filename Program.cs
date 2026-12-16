using System.Text.Json;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Hosting;
using AnimalDatabase.Api.OpenApi;
using AnimalDatabase.Api.RateLimiting;
using AnimalDatabase.Api.Security;
using AnimalDatabase.Api.Services;
using AnimalDatabase.Api.Services.Media;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<AnimalRepository>();
builder.Services.AddSingleton<IAnimalRepository>(sp => sp.GetRequiredService<AnimalRepository>());
builder.Services.AddSingleton<IExtinctAnimalRepository, ExtinctAnimalRepository>();
builder.Services.AddTransient<IExtinctAnimalWikipediaDrafts, ExtinctAnimalWikipediaDraftService>();
builder.Services.AddSingleton<IHabitatTypeReviewRepository>(sp => sp.GetRequiredService<AnimalRepository>());
builder.Services.AddSingleton<ISearchRepository, SearchRepository>();
builder.Services.AddSingleton<IStatsRepository, StatsRepository>();
builder.Services.AddSingleton<ITraitDatasetStore, TraitDatasetStore>();
builder.Services.AddSingleton<IRangeDatasetStore, RangeDatasetStore>();
builder.Services.AddSingleton<IImageMediaStore, ImageMediaStore>();
builder.Services.AddSingleton<IImageLicenseBackfillStore, ImageLicenseBackfillStore>();
builder.Services.AddOptions<IucnSettings>().Bind(builder.Configuration.GetSection(IucnSettings.SectionName));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<IucnSettings>>().Value);
builder.Services.AddOptions<RangeSettings>().Bind(builder.Configuration.GetSection(RangeSettings.SectionName));
builder.Services.AddOptions<AnthropicSettings>().Bind(builder.Configuration.GetSection(AnthropicSettings.SectionName));
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<AnthropicSettings>>().Value);
builder.Services.AddHostedService<AnthropicKeyWarningHostedService>();
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<IIucnDelay, IucnDelay>();
builder.Services.AddSingleton<IucnRequestGate>();
builder.Services.AddSingleton<IucnUnauthorizedBreaker>();
builder.Services.AddSingleton<IIucnBackfillStore, IucnBackfillStore>();
builder.Services.AddSingleton<IIucnStatusService, IucnStatusService>();
builder.Services.AddSingleton<IucnRefreshQueue>();
builder.Services.AddSingleton<IIucnRefreshQueue>(sp => sp.GetRequiredService<IucnRefreshQueue>());
builder.Services.AddSingleton<IucnBackfillWorker>();
builder.Services.AddSingleton<IIucnBackfill>(sp => sp.GetRequiredService<IucnBackfillWorker>());
builder.Services.AddHostedService(sp => sp.GetRequiredService<IucnBackfillWorker>());
builder.Services.AddHostedService<IucnRefreshWorker>();
builder.Services.AddHostedService<IucnTokenWarningHostedService>();
builder.Services.AddHttpClient<IIucnRedListClient, IucnRedListClient>((sp, client) =>
{
    var settings = sp.GetRequiredService<IOptions<IucnSettings>>().Value;
    client.BaseAddress = new Uri(settings.BaseUrl);
    client.Timeout = TimeSpan.FromSeconds(Math.Max(1, settings.RequestTimeoutSeconds));
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<GbifClient>(client =>
{
    client.BaseAddress = new Uri("https://api.gbif.org/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)");
    client.Timeout = TimeSpan.FromSeconds(10);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<WormsClient>(client =>
{
    client.BaseAddress = new Uri("https://www.marinespecies.org/rest/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)");
    client.Timeout = TimeSpan.FromSeconds(10);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<IRangeSuggestionService, RangeSuggestionService>();
var mediaWorkerEnabled = builder.Configuration.GetValue<bool>("Media:WorkerEnabled") &&
                         !builder.Environment.IsEnvironment("Testing");
builder.Services.AddSingleton(new MediaWorkQueue(mediaWorkerEnabled));
builder.Services.AddSingleton<IMediaQueue>(sp => sp.GetRequiredService<MediaWorkQueue>());
builder.Services.AddSingleton<IValidateOptions<MediaSettings>, MediaSettingsValidator>();
builder.Services.AddOptions<MediaSettings>()
    .Bind(builder.Configuration.GetSection(MediaSettings.SectionName))
    .PostConfigure(settings =>
    {
        var allowedHostsText = builder.Configuration["MEDIA_ALLOWED_HOSTS"];
        var allowedHosts = string.IsNullOrWhiteSpace(allowedHostsText)
            ? builder.Configuration.GetSection("Media:AllowedHosts").Get<string[]>()
            : allowedHostsText.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (allowedHosts is { Length: > 0 })
        {
            settings.AllowedHosts = allowedHosts;
        }

        var widths = builder.Configuration.GetSection("Media:Widths").Get<int[]>();
        if (widths is { Length: > 0 })
        {
            settings.Widths = widths;
        }
    })
    .ValidateOnStart();
builder.Services.AddSingleton(sp => sp.GetRequiredService<IOptions<MediaSettings>>().Value);
builder.Services.AddSingleton<IS3ObjectClient>(sp =>
    new AwsS3ObjectClient(sp.GetRequiredService<MediaSettings>().S3));
builder.Services.AddSingleton<IMediaStorage>(sp =>
{
    var settings = sp.GetRequiredService<MediaSettings>();
    return settings.Provider.Equals("S3", StringComparison.OrdinalIgnoreCase)
        ? new S3MediaStorage(sp.GetRequiredService<IS3ObjectClient>(), settings.PublicBaseUrl)
        : new LocalMediaStorage(settings);
});
builder.Services.AddSingleton<IImageDownloader, SafeImageDownloader>();
builder.Services.AddSingleton<ImagePipeline>();
if (mediaWorkerEnabled)
{
    builder.Services.AddHostedService<ImageMediaWorker>();
}

builder.Services.AddHttpClient<IPaleobiologyDatabase, PaleobiologyDatabaseClient>(client =>
{
    client.BaseAddress = new Uri("https://paleobiodb.org/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)");
    client.Timeout = TimeSpan.FromSeconds(15);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = true });
builder.Services.AddHttpClient<WikipediaImporter>(client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)");
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.AddHttpClient("image-credits", client =>
{
    client.BaseAddress = new Uri("https://api.openverse.org/");
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)");
    client.Timeout = TimeSpan.FromSeconds(15);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient("commons-candidates", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)");
    client.Timeout = TimeSpan.FromSeconds(15);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient("inaturalist", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd(NaturalistApiClient.UserAgent);
    client.Timeout = TimeSpan.FromSeconds(15);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient("anthropic-drafts", (sp, client) =>
{
    var settings = sp.GetRequiredService<AnthropicSettings>();
    client.BaseAddress = new Uri(settings.BaseUrl);
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)");
    client.Timeout = TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds) + 5);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton<IAiTextDrafts>(sp => new AiTextDraftService(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("anthropic-drafts"),
    sp.GetRequiredService<AnthropicSettings>(),
    sp.GetRequiredService<ILogger<AiTextDraftService>>()));
builder.Services.AddSingleton<INaturalistApiClient>(sp => new NaturalistApiClient(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("inaturalist"),
    sp.GetRequiredService<IMemoryCache>(),
    sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<CommonsPhotoCandidates>(sp => new CommonsPhotoCandidates(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("commons-candidates"),
    sp.GetRequiredService<IMemoryCache>(),
    sp.GetRequiredService<IAnimalRepository>(),
    sp.GetRequiredService<ILogger<CommonsPhotoCandidates>>(),
    sp.GetRequiredService<TimeProvider>()));
builder.Services.AddSingleton<ICommonsPhotoCandidates>(sp => sp.GetRequiredService<CommonsPhotoCandidates>());
builder.Services.AddSingleton<IPhotoCandidateProvider>(sp => sp.GetRequiredService<CommonsPhotoCandidates>());
builder.Services.AddSingleton<INaturalistPhotoCandidates>();
builder.Services.AddSingleton<IPhotoCandidateProvider>(sp => sp.GetRequiredService<INaturalistPhotoCandidates>());
builder.Services.AddTransient<ImageCreditLookup>(sp => new ImageCreditLookup(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("image-credits"),
    sp.GetRequiredService<MediaSettings>(),
    sp.GetRequiredService<INaturalistApiClient>()));
builder.Services.AddTransient<IImageCreditLookup>(sp => sp.GetRequiredService<ImageCreditLookup>());
builder.Services.AddSingleton<ImageLicenseBackfillWorker>();
builder.Services.AddSingleton<IImageLicenseBackfill>(sp => sp.GetRequiredService<ImageLicenseBackfillWorker>());
builder.Services.AddHostedService<ImageLicenseBackfillWorker>(sp =>
    sp.GetRequiredService<ImageLicenseBackfillWorker>());

builder.Services.AddHttpClient<EolClient>(client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd(
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)");
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.Configure<JsonOptions>(options =>
{
    options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
});

builder.Services.AddControllers();
builder.Services.AddHttpContextAccessor();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddConfiguredCors();

builder.Services.AddOptions<ForwardedHeadersOptions>()
    .Configure<IConfiguration>((options, configuration) => ClientIp.ConfigureForwardedHeaders(options, configuration));
builder.Services.AddApiRateLimiting(builder.Configuration);

DefaultTypeMap.MatchNamesWithUnderscores = true;

var app = builder.Build();

var spaRoot = SpaHosting.ResolveRoot(app.Configuration, app.Environment);

app.UseCloudflareClientIp();
app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options => options.UseVersionedAssets());
}

var mediaSettings = app.Services.GetRequiredService<MediaSettings>();
if (app.Environment.IsDevelopment() && mediaSettings.Provider.Equals("Local", StringComparison.OrdinalIgnoreCase))
{
    if (mediaSettings.Local.Root.Equals("/app/media", StringComparison.Ordinal))
    {
        mediaSettings.Local.Root = Path.Combine(app.Environment.ContentRootPath, "media");
    }

    Directory.CreateDirectory(mediaSettings.Local.Root);
    var contentTypes = new FileExtensionContentTypeProvider();
    contentTypes.Mappings[".webp"] = "image/webp";
    app.UseStaticFiles(new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(Path.GetFullPath(mediaSettings.Local.Root)),
        RequestPath = new PathString("/media"),
        ContentTypeProvider = contentTypes,
        OnPrepareResponse = context =>
            context.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable"
    });
}

app.UseMiddleware<SectionFilesAdminOnlyMiddleware>();

if (spaRoot is not null)
{
    app.UseSpaFiles(spaRoot);
}

app.UseRouting();
app.UseCors();
app.UseRateLimiter();
app.UseMiddleware<ExtinctAdminOnlyMiddleware>();
app.MapControllers();
app.MapReservedNotFound();

if (spaRoot is not null)
{
    app.MapSpaFallback(spaRoot);
}

app.Run();