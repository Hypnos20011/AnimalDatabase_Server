using System.Net;

namespace AnimalDatabase.Api.Services.Media;

public sealed class SafeImageDownloader : IImageDownloader, IDisposable
{
    private const string UserAgent =
        "AnimalDatabase/1.0 (https://github.com/Hypnos20011/AnimalDatabase_Server; personal hobby project)";

    private readonly HttpClient _client;
    private readonly MediaUrlPolicy _policy;
    private readonly MediaSettings _settings;
    private readonly MediaSocketConnector _socketConnector;

    public SafeImageDownloader(MediaSettings settings, HttpMessageHandler? handler = null,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)
    {
        _settings = settings;
        _policy = new MediaUrlPolicy(settings, resolver);
        _socketConnector = new MediaSocketConnector(settings, _policy);
        if (handler is null)
        {
            var socketsHandler = new SocketsHttpHandler
            {
                AllowAutoRedirect = false,
                ConnectCallback = ConnectAsync,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2)
            };
            _client = new HttpClient(socketsHandler, true);
        }
        else
        {
            _client = new HttpClient(handler, false);
        }
    }

    public void Dispose()
    {
        _client.Dispose();
    }

    public async Task<DownloadedImage> DownloadAsync(Uri source, CancellationToken cancellationToken)
    {
        var current = source;
        var sentRequest = false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_settings.DownloadTimeoutSeconds));
        try
        {
            for (var redirects = 0;; redirects++)
            {
                await ValidateHostAsync(current, timeout.Token);
                if (sentRequest && _settings.DelayBetweenDownloadsSeconds > 0)
                {
                    await Task.Delay(TimeSpan.FromSeconds(_settings.DelayBetweenDownloadsSeconds), timeout.Token);
                }

                using var request = new HttpRequestMessage(HttpMethod.Get, current);
                request.Headers.UserAgent.ParseAdd(UserAgent);
                using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                    timeout.Token);
                sentRequest = true;
                if (IsRedirect(response.StatusCode))
                {
                    if (redirects >= 3 || response.Headers.Location is null)
                    {
                        throw new MediaProcessingException("Too many image redirects", false);
                    }

                    current = response.Headers.Location.IsAbsoluteUri
                        ? response.Headers.Location
                        : new Uri(current, response.Headers.Location);
                    continue;
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    throw new MediaProcessingException("Image host rate limited the request", true,
                        response.Headers.RetryAfter?.Delta ??
                        (response.Headers.RetryAfter?.Date is { } retryAt
                            ? retryAt - DateTimeOffset.UtcNow
                            : null));
                }

                if (response.StatusCode == HttpStatusCode.RequestTimeout || (int)response.StatusCode >= 500)
                {
                    throw new MediaProcessingException("Image host temporarily failed the request", true);
                }

                if (!response.IsSuccessStatusCode)
                {
                    throw new MediaProcessingException("Image host returned a permanent error", false);
                }

                if (response.Content.Headers.ContentLength is > 0 and var contentLength &&
                    contentLength > _settings.MaxDownloadBytes)
                {
                    throw new MediaProcessingException("Image exceeds the download size limit", false);
                }

                var mediaType = response.Content.Headers.ContentType?.MediaType?.ToLowerInvariant();
                if (mediaType is not ("image/jpeg" or "image/png" or "image/webp"))
                {
                    throw new MediaProcessingException("Image has an unsupported content type", false);
                }

                return await SaveResponseAsync(response, current, mediaType, timeout.Token);
            }
        }
        catch (MediaProcessingException)
        {
            throw;
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new MediaProcessingException("Image download timed out", true, innerException: exception);
        }
        catch (HttpRequestException exception)
        {
            var policyFailure = FindPolicyFailure(exception);
            if (policyFailure is not null)
            {
                throw policyFailure;
            }

            throw new MediaProcessingException("Image download failed temporarily", true, innerException: exception);
        }
    }

    private async Task ValidateHostAsync(Uri uri, CancellationToken cancellationToken)
    {
        _policy.ValidateUri(uri);
        await _policy.ResolvePublicAddressesAsync(uri.Host, cancellationToken);
    }

    private async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        return await _socketConnector.ConnectAsync(context.DnsEndPoint.Host, context.DnsEndPoint.Port,
            cancellationToken);
    }

    private async Task<DownloadedImage> SaveResponseAsync(HttpResponseMessage response, Uri source,
        string mediaType, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_settings.TempRoot);
        var path = Path.Combine(_settings.TempRoot, "source-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            await using var input = await response.Content.ReadAsStreamAsync(cancellationToken);
            var signature = new byte[12];
            var signatureLength = await ReadAtMostAsync(input, signature, cancellationToken);
            if (!HasValidSignature(signature.AsSpan(0, signatureLength), mediaType))
            {
                throw new MediaProcessingException("Image bytes do not match the content type", false);
            }

            await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                65536, FileOptions.Asynchronous | FileOptions.SequentialScan);
            await output.WriteAsync(signature.AsMemory(0, signatureLength), cancellationToken);
            var total = signatureLength;
            var buffer = new byte[65536];
            while (true)
            {
                var read = await input.ReadAsync(buffer, cancellationToken);
                if (read == 0)
                {
                    break;
                }

                total += read;
                if (total > _settings.MaxDownloadBytes)
                {
                    throw new MediaProcessingException("Image exceeds the download size limit", false);
                }

                await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            }

            await output.FlushAsync(cancellationToken);
            return new DownloadedImage(path, total, source);
        }
        catch
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }

            throw;
        }
    }

    private static async Task<int> ReadAtMostAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken);
            if (read == 0)
            {
                break;
            }

            total += read;
        }

        return total;
    }

    private static bool HasValidSignature(ReadOnlySpan<byte> bytes, string mediaType)
    {
        return mediaType switch
        {
            "image/jpeg" => bytes.Length >= 3 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff,
            "image/png" => bytes.Length >= 8 &&
                           bytes[..8].SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }),
            "image/webp" => bytes.Length >= 12 && bytes[..4].SequenceEqual("RIFF"u8) &&
                            bytes.Slice(8, 4).SequenceEqual("WEBP"u8),
            _ => false
        };
    }

    private static bool IsRedirect(HttpStatusCode statusCode)
    {
        return statusCode is
            HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or HttpStatusCode.RedirectMethod or
            HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect;
    }

    private static MediaProcessingException? FindPolicyFailure(Exception exception)
    {
        var current = exception;
        while (current is not null)
        {
            if (current is MediaProcessingException failure)
            {
                return failure;
            }

            current = current.InnerException;
        }

        return null;
    }
}