using System.Threading.Channels;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services.Media;

namespace AnimalDatabase.Api.Services;

public interface IImageLicenseBackfill
{
    bool TryStart();

    Task<ImageLicenseBackfillStatus> GetStatusAsync(CancellationToken cancellationToken);
}

public sealed class ImageLicenseBackfillWorker : BackgroundService, IImageLicenseBackfill
{
    private readonly object _gate = new();
    private readonly IImageCreditLookup _lookup;
    private readonly MediaSettings _settings;

    private readonly Channel<bool> _starts = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
        SingleWriter = false
    });

    private readonly IImageLicenseBackfillStore _store;
    private ImageLicenseBackfillStatus _status = new();

    public ImageLicenseBackfillWorker(IImageLicenseBackfillStore store, IImageCreditLookup lookup,
        MediaSettings settings)
    {
        _store = store;
        _lookup = lookup;
        _settings = settings;
    }

    public bool TryStart()
    {
        lock (_gate)
        {
            if (_status.Status == "running")
            {
                return false;
            }

            _status = new ImageLicenseBackfillStatus { Status = "running" };
            _starts.Writer.TryWrite(true);
            return true;
        }
    }

    public async Task<ImageLicenseBackfillStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        var status = GetSnapshot();
        if (status.Status == "idle" ||
            (status.Status == "running" && status.Examined == 0 && status.Remaining == 0))
        {
            status.Remaining = await _store.CountMissingLicensesAsync(cancellationToken);
        }

        return status;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var _ in _starts.Reader.ReadAllAsync(stoppingToken))
            {
                await ProcessAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task ProcessAsync(CancellationToken cancellationToken)
    {
        try
        {
            var photos = await _store.GetMissingLicensePhotosAsync(cancellationToken);
            Increment(status => status.Remaining = photos.Count);
            var hasMadeCommonsRequest = false;
            foreach (var photo in photos)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Increment(status => status.Examined++);
                try
                {
                    if (!ImageCreditLookup.IsWikimediaFileUrl(photo.Url))
                    {
                        Increment(status => status.NotWikimedia++);
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(photo.LicenseName) || !string.IsNullOrWhiteSpace(photo.LicenseUrl))
                    {
                        Increment(status => status.AlreadyHadLicense++);
                    }

                    if (hasMadeCommonsRequest && _settings.DelayBetweenDownloadsSeconds > 0)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(_settings.DelayBetweenDownloadsSeconds),
                            cancellationToken);
                    }

                    hasMadeCommonsRequest = true;
                    var credit = await _lookup.LookupWikimediaAsync(photo.Url, true, cancellationToken);
                    if (credit is null)
                    {
                        Increment(status => status.NotFound++);
                    }
                    else
                    {
                        if (ImageCreditLookup.IsNoDerivatives(credit.LicenseName))
                        {
                            Increment(status => status.NdExisting++);
                        }

                        var fillsLicenseName = string.IsNullOrWhiteSpace(photo.LicenseName)
                                               && !string.IsNullOrWhiteSpace(credit.LicenseName);
                        var fillsLicenseUrl = string.IsNullOrWhiteSpace(photo.LicenseUrl)
                                              && !string.IsNullOrWhiteSpace(credit.LicenseUrl);
                        if (fillsLicenseName || fillsLicenseUrl)
                        {
                            Increment(status => status.Filled++);
                        }

                        var cleanedAttribution = ImageCreditLookup.CleanAttribution(photo.Attribution,
                            credit.LicenseName);
                        await _store.UpdateLicenseFieldsAsync(photo.Id, credit.LicenseName, credit.LicenseUrl,
                            cleanedAttribution == photo.Attribution ? null : cleanedAttribution, cancellationToken);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch
                {
                    Increment(status => status.Failed++);
                }
                finally
                {
                    Increment(status => status.Remaining--);
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            Increment(status => status.Failed++);
        }
        finally
        {
            lock (_gate)
            {
                _status.Status = "done";
            }
        }
    }

    private ImageLicenseBackfillStatus GetSnapshot()
    {
        lock (_gate)
        {
            return new ImageLicenseBackfillStatus
            {
                Status = _status.Status,
                Examined = _status.Examined,
                Filled = _status.Filled,
                AlreadyHadLicense = _status.AlreadyHadLicense,
                NotWikimedia = _status.NotWikimedia,
                NotFound = _status.NotFound,
                Failed = _status.Failed,
                NdExisting = _status.NdExisting,
                Remaining = _status.Remaining
            };
        }
    }

    private void Increment(Action<ImageLicenseBackfillStatus> update)
    {
        lock (_gate)
        {
            update(_status);
        }
    }
}