using System.Net;
using System.Net.Sockets;

namespace AnimalDatabase.Api.Services.Media;

public sealed class MediaSocketConnector
{
    private readonly HashSet<string> _allowedHosts;
    private readonly Func<IPAddress, int, CancellationToken, ValueTask<Stream>> _connect;
    private readonly MediaUrlPolicy _policy;

    public MediaSocketConnector(MediaSettings settings, MediaUrlPolicy policy,
        Func<IPAddress, int, CancellationToken, ValueTask<Stream>>? connect = null)
    {
        _allowedHosts = new HashSet<string>(settings.AllowedHosts, StringComparer.OrdinalIgnoreCase);
        _policy = policy;
        _connect = connect ?? ConnectSocketAsync;
    }

    public async ValueTask<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        if (!_allowedHosts.Contains(host))
        {
            throw new MediaProcessingException("Host not allowed for self-hosting", false);
        }

        var addresses = await _policy.ResolvePublicAddressesAsync(host, cancellationToken);
        Exception? lastError = null;
        foreach (var address in addresses)
        {
            try
            {
                return await _connect(address, port, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception) when (exception is SocketException or OperationCanceledException)
            {
                lastError = exception;
            }
        }

        throw new MediaProcessingException("Image host could not be reached", true, innerException: lastError);
    }

    private static async ValueTask<Stream> ConnectSocketAsync(IPAddress address, int port,
        CancellationToken cancellationToken)
    {
        var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), cancellationToken);
            return new NetworkStream(socket, true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }
}