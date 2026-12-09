using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;

namespace AnimalDatabase.Api.Services.Media;

public sealed class AwsS3ObjectClient : IS3ObjectClient, IDisposable
{
    private readonly string _bucket;
    private readonly IAmazonS3 _client;

    public AwsS3ObjectClient(S3MediaSettings settings)
        : this(
            new AmazonS3Client(new BasicAWSCredentials(settings.AccessKey, settings.SecretKey), CreateConfig(settings)),
            settings.Bucket)
    {
    }

    public AwsS3ObjectClient(IAmazonS3 client, string bucket)
    {
        _bucket = bucket;
        _client = client;
    }

    public void Dispose()
    {
        _client.Dispose();
    }

    public async Task PutAsync(string key, Stream content, long contentLength,
        CancellationToken cancellationToken)
    {
        var request = new PutObjectRequest
        {
            BucketName = _bucket,
            Key = key,
            InputStream = content,
            AutoCloseStream = false,
            ContentType = "image/webp",
            Headers = { CacheControl = "public, max-age=31536000, immutable" }
        };
        await _client.PutObjectAsync(request, cancellationToken);
    }

    public async Task<bool> ExistsAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            await _client.GetObjectMetadataAsync(new GetObjectMetadataRequest
            {
                BucketName = _bucket,
                Key = key
            }, cancellationToken);
            return true;
        }
        catch (AmazonS3Exception exception) when (exception.StatusCode == HttpStatusCode.NotFound ||
                                                  exception.ErrorCode is "NoSuchKey" or "NotFound")
        {
            return false;
        }
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken)
    {
        await _client.DeleteObjectAsync(new DeleteObjectRequest
        {
            BucketName = _bucket,
            Key = key
        }, cancellationToken);
    }

    private static AmazonS3Config CreateConfig(S3MediaSettings settings)
    {
        var config = new AmazonS3Config
        {
            ServiceURL = settings.Endpoint,
            ForcePathStyle = settings.ForcePathStyle
        };
        if (!string.IsNullOrWhiteSpace(settings.Region))
        {
            config.AuthenticationRegion = settings.Region;
        }

        return config;
    }
}