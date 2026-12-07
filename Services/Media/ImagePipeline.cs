using System.Security.Cryptography;
using System.Text;
using NetVips;

namespace AnimalDatabase.Api.Services.Media;

public sealed class ImagePipeline
{
    private readonly string _pipelineVersion;
    private readonly MediaSettings _settings;
    private readonly IMediaStorage _storage;

    public ImagePipeline(MediaSettings settings, IMediaStorage storage)
    {
        _settings = settings;
        _storage = storage;
        _pipelineVersion = $"webp-q{settings.Quality}-e4-w{string.Join('-', settings.Widths)}-v1";
        NetVips.Cache.Max = 0;
        NetVips.Cache.MaxMem = 0;
        NetVips.Cache.MaxFiles = 0;
        NetVips.NetVips.Concurrency = 1;
    }

    public async Task<ProcessedImage> ProcessAsync(DownloadedImage downloaded, CancellationToken cancellationToken)
    {
        try
        {
            using var header = Image.NewFromFile(downloaded.Path, access: Enums.Access.Sequential);
            var orientationText = header.GetFields().Contains("exif-ifd0-Orientation")
                ? Convert.ToString(header.Get("exif-ifd0-Orientation"), System.Globalization.CultureInfo.InvariantCulture)
                : null;
            var orientation = int.TryParse(orientationText?.Split(' ')[0], out var parsedOrientation)
                ? parsedOrientation
                : 1;
            var swapDimensions = orientation is 5 or 6 or 7 or 8;
            var rawWidth = header.Width;
            var rawHeight = header.Height;
            var sourceWidth = swapDimensions ? header.Height : header.Width;
            var sourceHeight = swapDimensions ? header.Width : header.Height;
            if (sourceWidth <= 0 || sourceHeight <= 0 || sourceWidth > _settings.MaxSide ||
                sourceHeight > _settings.MaxSide || (long)sourceWidth * sourceHeight > _settings.MaxPixels)
            {
                throw new MediaProcessingException("Image dimensions exceed configured limits", false);
            }

            var contentHash = await ComputeContentHashAsync(downloaded.Path, cancellationToken);
            var targetWidths = GetTargetWidths(sourceWidth);
            var bytesTotal = 0L;
            var actualWidths = new List<int>();
            var largestHeight = 0;
            foreach (var targetWidth in targetWidths)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var inputWidth = swapDimensions
                    ? (int)Math.Ceiling(targetWidth * rawWidth / (double)rawHeight)
                    : targetWidth;
                using var thumbnail = Image.Thumbnail(downloaded.Path, inputWidth, size: Enums.Size.Down,
                    noRotate: false, outputProfile: "srgb");
                var bytes = thumbnail.WebpsaveBuffer(q: _settings.Quality, effort: 4, smartSubsample: true,
                    keep: Enums.ForeignKeep.None);
                var key = MediaPresentationFactory.ObjectKey(contentHash, thumbnail.Width);
                await using var stream = new MemoryStream(bytes, false);
                await _storage.WriteAsync(key, stream, bytes.Length, cancellationToken);
                bytesTotal += bytes.Length;
                if (bytesTotal > int.MaxValue)
                {
                    throw new MediaProcessingException("Converted image variants exceed the storage limit", false);
                }

                actualWidths.Add(thumbnail.Width);
                largestHeight = thumbnail.Height;
            }

            if (actualWidths.Count == 0)
            {
                throw new MediaProcessingException("No usable image variants were produced", false);
            }

            return new ProcessedImage(contentHash, actualWidths[^1], largestHeight,
                string.Join(',', actualWidths), (int)bytesTotal);
        }
        catch (MediaProcessingException)
        {
            throw;
        }
        catch (VipsException exception)
        {
            throw new MediaProcessingException("Image could not be decoded or converted", false,
                innerException: exception);
        }
    }

    private int[] GetTargetWidths(int sourceWidth)
    {
        var targetWidths = _settings.Widths.Where(width => width < sourceWidth).ToList();
        var lastWidth = targetWidths.Count == 0 ? 0 : targetWidths[^1];
        if (sourceWidth < 2400 && (targetWidths.Count == 0 || sourceWidth > lastWidth * 1.15))
        {
            targetWidths.Add(sourceWidth);
        }

        return targetWidths.Distinct().Order().ToArray();
    }

    private async Task<string> ComputeContentHashAsync(string path, CancellationToken cancellationToken)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 65536,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        var buffer = new byte[65536];
        while (true)
        {
            var read = await stream.ReadAsync(buffer, cancellationToken);
            if (read == 0)
            {
                break;
            }

            hash.AppendData(buffer, 0, read);
        }

        hash.AppendData(Encoding.UTF8.GetBytes(_pipelineVersion));
        return Convert.ToHexString(hash.GetHashAndReset())[..32].ToLowerInvariant();
    }
}