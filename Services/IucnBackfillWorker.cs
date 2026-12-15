using System.Threading.Channels;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Services;

public interface IIucnBackfill
{
    bool TokenConfigured { get; }

    bool TryStart(bool force);

    Task<IucnBackfillStatus> GetStatusAsync(CancellationToken cancellationToken);
}

public sealed class IucnBackfillWorker : BackgroundService, IIucnBackfill
{
    private const int MaximumDetails = 100;
    private readonly object _gate = new();
    private readonly ILogger<IucnBackfillWorker> _logger;
    private readonly IucnSettings _settings;

    private readonly Channel<bool> _starts = Channel.CreateBounded<bool>(new BoundedChannelOptions(1)
    {
        FullMode = BoundedChannelFullMode.DropWrite,
        SingleReader = true,
        SingleWriter = false
    });

    private readonly IIucnStatusService _statusService;
    private readonly IIucnBackfillStore _store;
    private TaskCompletionSource _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IucnBackfillStatus _status = new();

    public IucnBackfillWorker(IIucnBackfillStore store, IIucnStatusService statusService,
        IOptions<IucnSettings> settings, ILogger<IucnBackfillWorker> logger)
    {
        _store = store;
        _statusService = statusService;
        _settings = settings.Value;
        _logger = logger;
    }

    public bool TokenConfigured => _settings.TokenConfigured;

    public bool TryStart(bool force)
    {
        lock (_gate)
        {
            if (!TokenConfigured || _status.Status == "running")
            {
                return false;
            }

            _status = new IucnBackfillStatus
            {
                Status = "running",
                TokenConfigured = true,
                Force = force
            };
            _completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_starts.Writer.TryWrite(true))
            {
                _status.Status = "done";
                _completion.TrySetResult();
                return false;
            }

            return true;
        }
    }

    public Task<IucnBackfillStatus> GetStatusAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(CloneStatus(_status, TokenConfigured));
        }
    }

    internal Task WaitForCompletionAsync(CancellationToken cancellationToken)
    {
        return _completion.Task.WaitAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var _ in _starts.Reader.ReadAllAsync(stoppingToken))
            {
                await ProcessAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    private async Task ProcessAsync(CancellationToken cancellationToken)
    {
        try
        {
            var snapshot = await _store.GetAnimalsForBackfillAsync(cancellationToken);
            Increment(status =>
            {
                status.Total = snapshot.Count;
                status.Remaining = snapshot.Count;
            });

            foreach (var animal in snapshot)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var force = GetForce();
                var result = await _statusService.RefreshAnimalAsync(animal.Id, force, cancellationToken);
                Increment(status => ApplyResult(status, animal, result));
                if (result.Outcome is IucnRefreshOutcome.Unauthorized or IucnRefreshOutcome.RateLimited)
                {
                    Increment(status => status.StopReason = result.Outcome == IucnRefreshOutcome.Unauthorized
                        ? "unauthorized"
                        : "rateLimited");
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            _logger.LogWarning("IUCN backfill failed ({ExceptionType})", exception.GetType().Name);
            Increment(status =>
            {
                status.Failed++;
                AddProblem(status, new IucnBackfillProblem { Reason = "The backfill could not complete" });
            });
        }
        finally
        {
            lock (_gate)
            {
                _status.Status = "done";
                _completion.TrySetResult();
            }
        }
    }

    private bool GetForce()
    {
        lock (_gate)
        {
            return _status.Force;
        }
    }

    private void Increment(Action<IucnBackfillStatus> update)
    {
        lock (_gate)
        {
            update(_status);
        }
    }

    private static void ApplyResult(IucnBackfillStatus status, IucnBackfillAnimal animal,
        IucnRefreshResult result)
    {
        status.Examined++;
        status.Remaining = Math.Max(0, status.Total - status.Examined);
        if (result.TaxonIdResolved)
        {
            status.ResolvedTaxonIds++;
        }

        switch (result.Outcome)
        {
            case IucnRefreshOutcome.StatusChanged:
                status.Updated++;
                status.StatusChanged++;
                AddChange(status, new IucnBackfillChange
                {
                    AnimalId = animal.Id,
                    ScientificName = animal.ScientificName,
                    From = result.PreviousStatus,
                    To = result.NewStatus ?? string.Empty,
                    AssessmentYear = result.AssessmentYear
                });
                break;
            case IucnRefreshOutcome.Updated:
                status.Updated++;
                break;
            case IucnRefreshOutcome.NoTaxonId:
                var unmatched = new IucnBackfillProblem
                {
                    AnimalId = animal.Id,
                    ScientificName = animal.ScientificName,
                    Reason = result.ProblemReason ?? "No matching IUCN taxon was found"
                };
                if (string.Equals(animal.IucnStatus?.Trim(), IucnStatusCatalog.NotEvaluated,
                        StringComparison.OrdinalIgnoreCase))
                {
                    status.NotEvaluatedSkipped++;
                    AddNotEvaluatedSkipped(status, unmatched);
                }
                else
                {
                    status.NoTaxonId++;
                    AddUnmatched(status, unmatched);
                }

                break;
            case IucnRefreshOutcome.NotAssessed:
                status.NotAssessed++;
                break;
            case IucnRefreshOutcome.Unmapped:
                status.Unmapped++;
                AddProblem(status, new IucnBackfillProblem
                {
                    AnimalId = animal.Id,
                    ScientificName = animal.ScientificName,
                    Reason = result.ProblemReason ?? "The IUCN category is not mapped",
                    CategoryCode = result.CategoryCode
                });
                break;
            case IucnRefreshOutcome.Failed:
            case IucnRefreshOutcome.Unauthorized:
            case IucnRefreshOutcome.RateLimited:
                status.Failed++;
                AddProblem(status, new IucnBackfillProblem
                {
                    AnimalId = animal.Id,
                    ScientificName = animal.ScientificName,
                    Reason = result.ProblemReason ?? "IUCN lookup failed"
                });
                break;
        }
    }

    private static void AddChange(IucnBackfillStatus status, IucnBackfillChange change)
    {
        if (status.Changes.Count < MaximumDetails)
        {
            status.Changes.Add(change);
        }
        else
        {
            status.ChangesTruncated = true;
        }
    }

    private static void AddProblem(IucnBackfillStatus status, IucnBackfillProblem problem)
    {
        if (status.Problems.Count < MaximumDetails)
        {
            status.Problems.Add(problem);
        }
        else
        {
            status.ProblemsTruncated = true;
        }
    }

    private static void AddUnmatched(IucnBackfillStatus status, IucnBackfillProblem problem)
    {
        if (status.Unmatched.Count < MaximumDetails)
        {
            status.Unmatched.Add(problem);
        }
        else
        {
            status.UnmatchedTruncated = true;
        }
    }

    private static void AddNotEvaluatedSkipped(IucnBackfillStatus status, IucnBackfillProblem problem)
    {
        if (status.NotEvaluatedSkippedAnimals.Count < MaximumDetails)
        {
            status.NotEvaluatedSkippedAnimals.Add(problem);
        }
        else
        {
            status.NotEvaluatedSkippedTruncated = true;
        }
    }

    private static IucnBackfillStatus CloneStatus(IucnBackfillStatus status, bool tokenConfigured)
    {
        return new IucnBackfillStatus
        {
            Status = status.Status,
            TokenConfigured = tokenConfigured,
            Force = status.Force,
            Total = status.Total,
            Examined = status.Examined,
            Remaining = status.Remaining,
            Updated = status.Updated,
            StatusChanged = status.StatusChanged,
            ResolvedTaxonIds = status.ResolvedTaxonIds,
            NoTaxonId = status.NoTaxonId,
            NotEvaluatedSkipped = status.NotEvaluatedSkipped,
            NotAssessed = status.NotAssessed,
            Unmapped = status.Unmapped,
            Failed = status.Failed,
            StopReason = status.StopReason,
            ChangesTruncated = status.ChangesTruncated,
            UnmatchedTruncated = status.UnmatchedTruncated,
            NotEvaluatedSkippedTruncated = status.NotEvaluatedSkippedTruncated,
            ProblemsTruncated = status.ProblemsTruncated,
            Changes = status.Changes.Select(change => new IucnBackfillChange
            {
                AnimalId = change.AnimalId,
                ScientificName = change.ScientificName,
                From = change.From,
                To = change.To,
                AssessmentYear = change.AssessmentYear
            }).ToList(),
            Unmatched = status.Unmatched.Select(CloneProblem).ToList(),
            NotEvaluatedSkippedAnimals = status.NotEvaluatedSkippedAnimals.Select(CloneProblem).ToList(),
            Problems = status.Problems.Select(problem => new IucnBackfillProblem
            {
                AnimalId = problem.AnimalId,
                ScientificName = problem.ScientificName,
                Reason = problem.Reason,
                CategoryCode = problem.CategoryCode
            }).ToList()
        };
    }

    private static IucnBackfillProblem CloneProblem(IucnBackfillProblem problem)
    {
        return new IucnBackfillProblem
        {
            AnimalId = problem.AnimalId,
            ScientificName = problem.ScientificName,
            Reason = problem.Reason,
            CategoryCode = problem.CategoryCode
        };
    }
}