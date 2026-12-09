namespace AnimalDatabase.Api.Services;

public interface IIucnRefreshQueue
{
    void Enqueue(int animalId);
}

public sealed class IucnRefreshQueue : IIucnRefreshQueue
{
    private readonly System.Threading.Channels.Channel<int> _channel =
        System.Threading.Channels.Channel.CreateUnbounded<int>(new System.Threading.Channels.UnboundedChannelOptions
        {
            SingleReader = true,
            SingleWriter = false
        });

    public void Enqueue(int animalId)
    {
        _channel.Writer.TryWrite(animalId);
    }

    public IAsyncEnumerable<int> ReadAllAsync(CancellationToken cancellationToken) =>
        _channel.Reader.ReadAllAsync(cancellationToken);
}