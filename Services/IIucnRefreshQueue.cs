using System.Threading.Channels;

namespace AnimalDatabase.Api.Services;

public interface IIucnRefreshQueue
{
    void Enqueue(int animalId);
}

public sealed class IucnRefreshQueue : IIucnRefreshQueue
{
    private readonly Channel<int> _channel =
        Channel.CreateUnbounded<int>(new UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

    public void Enqueue(int animalId)
    {
        _channel.Writer.TryWrite(animalId);
    }

    public IAsyncEnumerable<int> ReadAllAsync(CancellationToken cancellationToken)
    {
        return _channel.Reader.ReadAllAsync(cancellationToken);
    }
}