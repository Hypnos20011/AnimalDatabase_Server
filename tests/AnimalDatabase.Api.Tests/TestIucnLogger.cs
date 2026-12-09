using Microsoft.Extensions.Logging;

namespace AnimalDatabase.Api.Tests;

internal sealed class TestIucnLogger<T> : ILogger<T>
{
    public List<string> Messages { get; } = [];
    public List<Exception?> Exceptions { get; } = [];

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        Messages.Add(formatter(state, exception));
        Exceptions.Add(exception);
    }
}