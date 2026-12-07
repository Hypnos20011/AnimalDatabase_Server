using System.Net;
using System.Net.Sockets;

namespace AnimalDatabase.Api.Services.Media;

public sealed class MediaUrlPolicy
{
    private readonly HashSet<string> _allowedHosts;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolve;

    public MediaUrlPolicy(MediaSettings settings,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)
    {
        _allowedHosts = new HashSet<string>(settings.AllowedHosts, StringComparer.OrdinalIgnoreCase);
        _resolve = resolver ?? Dns.GetHostAddressesAsync;
    }

    public void ValidateUri(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort ||
            !string.IsNullOrEmpty(uri.UserInfo) || IPAddress.TryParse(uri.Host, out _) ||
            !_allowedHosts.Contains(uri.Host))
        {
            throw new MediaProcessingException("Host not allowed for self-hosting", false);
        }
    }

    public async Task<IPAddress[]> ResolvePublicAddressesAsync(string host, CancellationToken cancellationToken)
    {
        IPAddress[] addresses;
        try
        {
            addresses = await _resolve(host, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception) when (exception is SocketException or OperationCanceledException)
        {
            throw new MediaProcessingException("Image host could not be resolved", true,
                innerException: exception);
        }

        if (addresses.Length == 0 || addresses.Any(address => !IsPublicAddress(address)))
        {
            throw new MediaProcessingException("Image host resolved to a restricted network address", false);
        }

        return addresses;
    }

    public static bool IsPublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            return IsPublicAddress(address.MapToIPv4());
        }

        var bytes = address.GetAddressBytes();
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            return !Matches(bytes, [0, 0, 0, 0], 8) &&
                   !Matches(bytes, [10, 0, 0, 0], 8) &&
                   !Matches(bytes, [100, 64, 0, 0], 10) &&
                   !Matches(bytes, [127, 0, 0, 0], 8) &&
                   !Matches(bytes, [169, 254, 0, 0], 16) &&
                   !Matches(bytes, [172, 16, 0, 0], 12) &&
                   !Matches(bytes, [192, 0, 0, 0], 24) &&
                   !Matches(bytes, [192, 0, 2, 0], 24) &&
                   !Matches(bytes, [192, 88, 99, 0], 24) &&
                   !Matches(bytes, [192, 168, 0, 0], 16) &&
                   !Matches(bytes, [198, 18, 0, 0], 15) &&
                   !Matches(bytes, [198, 51, 100, 0], 24) &&
                   !Matches(bytes, [203, 0, 113, 0], 24) &&
                   !Matches(bytes, [224, 0, 0, 0], 4) &&
                   !Matches(bytes, [240, 0, 0, 0], 4);
        }

        if (address.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return false;
        }

        return Matches(bytes, [0x20, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 3) &&
               !Matches(bytes, new byte[16], 128) &&
               !Matches(bytes, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1], 128) &&
               !Matches(bytes, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 96) &&
               !Matches(bytes, [0, 0x64, 0xff, 0x9b, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 96) &&
               !Matches(bytes, [0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 64) &&
               !Matches(bytes, [0xfc, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 7) &&
               !Matches(bytes, [0xfe, 0x80, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 10) &&
               !Matches(bytes, [0xfe, 0xc0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 10) &&
               !Matches(bytes, [0xff, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 8) &&
               !Matches(bytes, [0x20, 0x01, 0x0d, 0xb8, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 32) &&
               !Matches(bytes, [0x20, 0x02, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 16) &&
               !Matches(bytes, [0x20, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0], 23);
    }

    private static bool Matches(byte[] address, byte[] network, int prefixLength)
    {
        var fullBytes = prefixLength / 8;
        var remainingBits = prefixLength % 8;
        for (var index = 0; index < fullBytes; index++)
        {
            if (address[index] != network[index])
            {
                return false;
            }
        }

        if (remainingBits == 0)
        {
            return true;
        }

        var mask = (byte)(0xff << (8 - remainingBits));
        return (address[fullBytes] & mask) == (network[fullBytes] & mask);
    }
}