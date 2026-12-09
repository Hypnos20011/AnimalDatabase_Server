using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;

namespace AnimalDatabase.Api.Tests;

internal sealed class TestIucnBackfill(bool tokenConfigured) : IIucnBackfill
{
    public bool TokenConfigured { get; } = tokenConfigured;
    public bool Running { get; private set; }
    public int StartCalls { get; private set; }
    public bool LastForce { get; private set; }

    public bool TryStart(bool force)
    {
        StartCalls++;
        if (!TokenConfigured || Running)
        {
            return false;
        }

        Running = true;
        LastForce = force;
        return true;
    }

    public Task<IucnBackfillStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(new IucnBackfillStatus
        {
            Status = Running ? "running" : "idle",
            TokenConfigured = TokenConfigured,
            Force = LastForce
        });
    }
}