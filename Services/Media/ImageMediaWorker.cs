using System.Diagnostics;
using System.Net;
using Amazon.S3;
using AnimalDatabase.Api.Data;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services.Media;

public sealed class ImageMediaWorker : BackgroundService
{
    private readonly IImageDownloader _downloader;
    private readonly ILogger<ImageMediaWorker> _logger;
    private readonly ImagePipeline _pipeline;
    private readonly MediaWorkQueue _queue;
    private readonly MediaSettings _settings;
    private readonly IMediaStorage _storage;
    private readonly IImageMediaStore _store;

    public ImageMediaWorker(IOptions<MediaSettings> settings, IImageMediaStore store, IMediaStorage storage,
        IImageDownloader downloader, ImagePipeline pipeline, MediaWorkQueue queue,
        ILogger<ImageMediaWorker> logger)
    {
        _settings = settings.Value;
        _store = store;
        _storage = storage;
        _downloader = downloader;
        _pipeline = pipeline;
        _queue = queue;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var tempRootPrepared = false;
        var verifyReadyObjects = true;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!tempRootPrepared)
                {
                    PrepareTempRoot();
                    tempRootPrepared = true;
                }

                await ProcessPassAsync(stoppingToken, verifyReadyObjects);
                verifyReadyObjects = false;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                _logger.LogWarning("Image media pass failed ({ExceptionType}); retrying in one minute.",
                    exception.GetType().Name);
                await _queue.WaitAsync(TimeSpan.FromMinutes(1), stoppingToken);
                continue;
            }

            await _queue.WaitAsync(TimeSpan.FromMinutes(10), stoppingToken);
        }
    }

    private async Task ProcessPassAsync(CancellationToken cancellationToken, bool verifyReadyObjects)
    {
        var timer = Stopwatch.StartNew();
        await _store.SyncAsync(cancellationToken);
        await RemoveOrphansAsync(cancellationToken);
        if (verifyReadyObjects)
        {
            await RequeueMissingVariantsAsync(cancellationToken);
        }

        var due = await _store.GetDueAsync(cancellationToken);
        var completed = 0;
        var failed = 0;
        for (var index = 0; index < due.Count; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var record = due[index];
            var itemTimer = Stopwatch.StartNew();
            try
            {
                var processed = await ProcessOneAsync(record, cancellationToken);
                await _store.MarkReadyAsync(record.Id, processed, cancellationToken);
                completed++;
                _logger.LogInformation(
                    "Image media item {ImageId} finished with status {Status}, {Bytes} bytes, in {ElapsedMs} ms.",
                    record.Id, "ready", processed.BytesTotal, itemTimer.ElapsedMilliseconds);
                _logger.LogDebug("Image media item {ImageId} wrote {VariantCount} variants.",
                    record.Id, processed.VariantWidths.Split(',').Length);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                var failure = exception as MediaProcessingException;
                var error = failure?.Message ?? "Image processing failed";
                var transient = failure?.Transient == true || IsTransient(exception);
                await _store.MarkFailureAsync(record.Id, error, transient, _settings.MaxAttempts,
                    failure?.RetryAfter, record.Attempts, cancellationToken);
                failed++;
                _logger.LogInformation(
                    "Image media item {ImageId} finished with status {Status}, {Bytes} bytes, in {ElapsedMs} ms.",
                    record.Id, transient && record.Attempts + 1 < _settings.MaxAttempts ? "pending" : "failed",
                    0, itemTimer.ElapsedMilliseconds);
                _logger.LogWarning("Image media item {ImageId} failed after {ElapsedMs} ms: {FailureReason}.",
                    record.Id, itemTimer.ElapsedMilliseconds, error);
            }

            if (index + 1 < due.Count && _settings.DelayBetweenDownloadsSeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(_settings.DelayBetweenDownloadsSeconds), cancellationToken);
            }
        }

        var summary = await _store.GetSummaryAsync(cancellationToken);
        _logger.LogInformation(
            "Image media pass completed: {ProcessedCount} processed, {ReadyCount} ready, {FailedCount} failed, {PendingCount} pending in {ElapsedMs} ms.",
            completed + failed, summary.Ready, summary.Failed, summary.Pending, timer.ElapsedMilliseconds);
    }

    private async Task<ProcessedImage> ProcessOneAsync(ImageMediaRecord record, CancellationToken cancellationToken)
    {
        if (!Uri.TryCreate(record.SourceUrl, UriKind.Absolute, out var source))
        {
            throw new MediaProcessingException("Image URL is invalid", false);
        }

        var candidate = WikimediaSourceUri.GetOriginal(source);
        DownloadedImage downloaded;
        try
        {
            downloaded = await _downloader.DownloadAsync(candidate, cancellationToken);
        }
        catch (MediaProcessingException exception) when (!exception.Transient && candidate != source)
        {
            if (_settings.DelayBetweenDownloadsSeconds > 0)
            {
                await Task.Delay(TimeSpan.FromSeconds(_settings.DelayBetweenDownloadsSeconds), cancellationToken);
            }

            downloaded = await _downloader.DownloadAsync(source, cancellationToken);
        }

        await using (downloaded)
        {
            return await _pipeline.ProcessAsync(downloaded, cancellationToken);
        }
    }

    private async Task RequeueMissingVariantsAsync(CancellationToken cancellationToken)
    {
        foreach (var record in await _store.GetReadyAsync(cancellationToken))
        {
            if (!MediaPresentationFactory.IsValidHash(record.ContentHash) || record.VariantWidths is null)
            {
                await _store.MarkPendingAsync(record.Id, cancellationToken);
                continue;
            }

            var widths = record.VariantWidths.Split(',', StringSplitOptions.RemoveEmptyEntries);
            var found = widths.Length > 0;
            foreach (var value in widths)
            {
                if (!int.TryParse(value, out var width) || width <= 0 ||
                    !await _storage.ExistsAsync(MediaPresentationFactory.ObjectKey(record.ContentHash!, width),
                        cancellationToken))
                {
                    found = false;
                    break;
                }
            }

            if (!found)
            {
                await _store.MarkPendingAsync(record.Id, cancellationToken);
            }
        }
    }

    private async Task RemoveOrphansAsync(CancellationToken cancellationToken)
    {
        var orphans = await _store.GetOrphansAsync(cancellationToken);
        foreach (var group in orphans.GroupBy(item => item.ContentHash))
        {
            if (MediaPresentationFactory.IsValidHash(group.Key) && !group.Any(item => item.ContentHashInUse))
            {
                var widths = group.SelectMany(item =>
                        (item.VariantWidths ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
                    .Select(value => int.TryParse(value, out var width) ? width : 0)
                    .Where(width => width > 0)
                    .Distinct();
                foreach (var width in widths)
                {
                    await _storage.DeleteAsync(MediaPresentationFactory.ObjectKey(group.Key!, width),
                        cancellationToken);
                }
            }
        }

        await _store.DeleteOrphansAsync(orphans.Select(item => item.Id).ToArray(), cancellationToken);
    }

    private void PrepareTempRoot()
    {
        Directory.CreateDirectory(_settings.TempRoot);
        foreach (var file in Directory.EnumerateFiles(_settings.TempRoot, "source-*.tmp"))
        {
            File.Delete(file);
        }
    }

    private static bool IsTransient(Exception exception)
    {
        return exception switch
        {
            IOException or TimeoutException or HttpRequestException => true,
            AmazonS3Exception s3Exception => s3Exception.StatusCode == HttpStatusCode.RequestTimeout ||
                                             s3Exception.StatusCode == HttpStatusCode.TooManyRequests ||
                                             (int)s3Exception.StatusCode >= 500,
            _ => false
        };
    }
}