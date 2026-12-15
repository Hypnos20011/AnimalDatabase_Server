using Microsoft.Extensions.Caching.Memory;

namespace AnimalDatabase.Api.Services;

public interface INaturalistApiClient
{
    Task<string> GetAsync(Uri uri, CancellationToken cancellationToken = default);
}

public sealed class NaturalistApiClient : INaturalistApiClient
{
    public const string UserAgent =
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project; iNaturalist photo picker)";

    private static readonly TimeSpan CacheDuration = TimeSpan.FromMinutes(10);
    private readonly IMemoryCache _cache;
    private readonly HttpClient _http;
    private readonly TimeSpan _minimumRequestInterval;
    private readonly SemaphoreSlim _requestGate = new(1, 1);
    private readonly TimeProvider _timeProvider;
    private DateTimeOffset? _lastRequestAt;

    public NaturalistApiClient(HttpClient http, IMemoryCache cache, TimeProvider? timeProvider = null,
        TimeSpan? minimumRequestInterval = null)
    {
        _http = http;
        _cache = cache;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _minimumRequestInterval = minimumRequestInterval ?? TimeSpan.FromSeconds(1);
        if (_http.DefaultRequestHeaders.UserAgent.Count == 0)
        {
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        }
    }

    public async Task<string> GetAsync(Uri uri, CancellationToken cancellationToken = default)
    {
        var cacheKey = "inaturalist-response:" + uri.AbsoluteUri;
        if (_cache.TryGetValue<string>(cacheKey, out var cached) && cached is not null)
        {
            return cached;
        }

        await _requestGate.WaitAsync(cancellationToken);
        try
        {
            if (_cache.TryGetValue(cacheKey, out cached) && cached is not null)
            {
                return cached;
            }

            if (_lastRequestAt is not null && _minimumRequestInterval > TimeSpan.Zero)
            {
                var wait = _lastRequestAt.Value + _minimumRequestInterval - _timeProvider.GetUtcNow();
                if (wait > TimeSpan.Zero)
                {
                    await Task.Delay(wait, _timeProvider, cancellationToken);
                }
            }

            _lastRequestAt = _timeProvider.GetUtcNow();
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                throw UpstreamFailure();
            }

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            _cache.Set(cacheKey, body, CacheDuration);
            return body;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ImageCreditLookupException)
        {
            throw;
        }
        catch (Exception exception) when (exception is HttpRequestException or OperationCanceledException)
        {
            throw UpstreamFailure();
        }
        finally
        {
            _requestGate.Release();
        }
    }

    private static ImageCreditLookupException UpstreamFailure()
    {
        return new ImageCreditLookupException(StatusCodes.Status502BadGateway,
            "iNaturalist is busy right now. Try again in a minute.");
    }
}