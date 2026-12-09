using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

internal sealed class TestIucnClock : TimeProvider
{
    private DateTimeOffset _now = new(2026, 12, 9, 0, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan amount) => _now += amount;
}

internal sealed class TestIucnDelay(TestIucnClock? clock = null) : IIucnDelay
{
    public List<TimeSpan> Delays { get; } = [];

    public Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Delays.Add(delay);
        clock?.Advance(delay);
        return Task.CompletedTask;
    }
}