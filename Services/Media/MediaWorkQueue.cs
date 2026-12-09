using System.Threading.Channels;

namespace AnimalDatabase.Api.Services.Media;

public sealed class MediaWorkQueue : IMediaQueue
{
    private readonly Channel<bool> _channel = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
        SingleWriter = false
    });

    private readonly bool _enabled;

    public MediaWorkQueue(bool enabled)
    {
        _enabled = enabled;
    }

    public void Notify()
    {
        if (_enabled)
        {
            _channel.Writer.TryWrite(true);
        }
    }

    public async Task WaitAsync(TimeSpan interval, CancellationToken cancellationToken)
    {
        using var waitCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var signal = _channel.Reader.ReadAsync(waitCancellation.Token).AsTask();
        var delay = Task.Delay(interval, cancellationToken);
        var completed = await Task.WhenAny(signal, delay);
        if (completed == signal)
        {
            await signal;
            return;
        }

        waitCancellation.Cancel();
        try
        {
            await signal;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
        }

        await delay;
    }
}