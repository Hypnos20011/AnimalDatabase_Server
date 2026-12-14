using AnimalDatabase.Api.Models;
using AnimalDatabase.Api.Services;
using Microsoft.Extensions.Options;

namespace AnimalDatabase.Api.Tests;

public class IucnBackfillWorkerTests
{
    [Fact]
    public async Task Backfill_snapshots_once_and_updates_only_ids_in_that_snapshot()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1);
        var service = new TestIucnStatusService
        {
            TokenConfigured = true,
            Refresh = (id, _, _) =>
            {
                if (id == 1)
                {
                    store.Animals[2] = Animal(2);
                }

                return Task.FromResult(new IucnRefreshResult(IucnRefreshOutcome.Updated));
            }
        };
        var worker = CreateWorker(store, service);
        await worker.StartAsync(CancellationToken.None);

        Assert.True(worker.TryStart(false));
        await worker.WaitForCompletionAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        var status = await worker.GetStatusAsync(CancellationToken.None);
        Assert.Equal(1, store.SnapshotCalls);
        Assert.Equal(1, status.Total);
        Assert.Equal(1, status.Examined);
        Assert.Equal(0, status.Remaining);
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Backfill_stops_after_unauthorized_and_records_a_safe_reason()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1);
        store.Animals[2] = Animal(2);
        store.Animals[3] = Animal(3);
        var refreshedIds = new List<int>();
        var service = new TestIucnStatusService
        {
            Refresh = (id, _, _) =>
            {
                refreshedIds.Add(id);
                return Task.FromResult(id == 1
                    ? new IucnRefreshResult(IucnRefreshOutcome.Unauthorized,
                        ProblemReason: "IUCN rejected the configured token")
                    : new IucnRefreshResult(IucnRefreshOutcome.Updated));
            }
        };
        var worker = CreateWorker(store, service);
        await worker.StartAsync(CancellationToken.None);

        Assert.True(worker.TryStart(false));
        await worker.WaitForCompletionAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        var status = await worker.GetStatusAsync(CancellationToken.None);
        Assert.Equal([1], refreshedIds);
        Assert.Equal("unauthorized", status.StopReason);
        Assert.Equal(1, status.Failed);
        Assert.Equal(1, status.Examined);
        Assert.Equal(2, status.Remaining);
        Assert.DoesNotContain("test-iucn-token-not-real", System.Text.Json.JsonSerializer.Serialize(status));
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Backfill_stops_after_version_endpoint_unauthorized_without_more_client_calls()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1);
        store.Animals[2] = Animal(2);
        var client = new FakeIucnRedListClient();
        client.VersionResults.Enqueue(new IucnApiResult<string>(IucnApiOutcome.Unauthorized));
        var clock = new TestIucnClock();
        var service = new IucnStatusService(store, client,
            new IucnUnauthorizedBreaker(new TestIucnLogger<IucnUnauthorizedBreaker>(), clock),
            Options.Create(new IucnSettings { ApiToken = "test-iucn-token-not-real" }),
            new TestIucnLogger<IucnStatusService>(), clock);
        var worker = CreateWorker(store, service);
        await worker.StartAsync(CancellationToken.None);

        Assert.True(worker.TryStart(false));
        await worker.WaitForCompletionAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        var status = await worker.GetStatusAsync(CancellationToken.None);
        Assert.Equal(1, client.VersionCalls);
        Assert.Empty(client.SisIds);
        Assert.Equal("unauthorized", status.StopReason);
        Assert.Equal(1, status.Examined);
        Assert.Equal(1, status.Remaining);
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Backfill_forwards_force_and_cannot_start_a_second_pass_while_running()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<IucnRefreshResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var forceValues = new List<bool>();
        var service = new TestIucnStatusService
        {
            Refresh = async (_, force, _) =>
            {
                forceValues.Add(force);
                entered.TrySetResult();
                return await release.Task;
            }
        };
        var worker = CreateWorker(store, service);
        await worker.StartAsync(CancellationToken.None);

        Assert.True(worker.TryStart(true));
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(worker.TryStart(false));
        Assert.Equal(1, store.SnapshotCalls);
        release.SetResult(new IucnRefreshResult(IucnRefreshOutcome.Unchanged));
        await worker.WaitForCompletionAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        var status = await worker.GetStatusAsync(CancellationToken.None);
        Assert.Equal([true], forceValues);
        Assert.True(status.Force);
        Assert.Equal("done", status.Status);
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Backfill_counts_resolved_taxon_ids()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1);
        var service = new TestIucnStatusService
        {
            Refresh = (_, _, _) => Task.FromResult(new IucnRefreshResult(IucnRefreshOutcome.Updated,
                TaxonIdResolved: true))
        };
        var worker = CreateWorker(store, service);
        await worker.StartAsync(CancellationToken.None);

        Assert.True(worker.TryStart(false));
        await worker.WaitForCompletionAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        var status = await worker.GetStatusAsync(CancellationToken.None);
        Assert.Equal(1, status.ResolvedTaxonIds);
        Assert.Equal(1, status.Updated);
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Backfill_separates_not_evaluated_animals_from_unmatched_animals()
    {
        var store = new FakeIucnBackfillStore();
        store.Animals[1] = Animal(1);
        store.Animals[1].IucnStatus = IucnStatusCatalog.NotEvaluated;
        store.Animals[2] = Animal(2);
        store.Animals[2].IucnStatus = IucnStatusCatalog.Endangered;
        var service = new TestIucnStatusService
        {
            Refresh = (_, _, _) => Task.FromResult(new IucnRefreshResult(IucnRefreshOutcome.NoTaxonId))
        };
        var worker = CreateWorker(store, service);
        await worker.StartAsync(CancellationToken.None);

        Assert.True(worker.TryStart(false));
        await worker.WaitForCompletionAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        var status = await worker.GetStatusAsync(CancellationToken.None);
        Assert.Equal(1, status.NoTaxonId);
        Assert.Equal(1, status.NotEvaluatedSkipped);
        Assert.Equal(2, status.Examined);
        Assert.Equal(2, status.Unmatched.Single().AnimalId);
        Assert.Equal(1, status.NotEvaluatedSkippedAnimals.Single().AnimalId);
        Assert.Empty(status.Problems);
        Assert.Equal(IucnStatusCatalog.NotEvaluated, store.Animals[1].IucnStatus);
        Assert.Equal(IucnStatusCatalog.Endangered, store.Animals[2].IucnStatus);
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Backfill_bounds_change_and_problem_details()
    {
        var store = new FakeIucnBackfillStore();
        for (var id = 1; id <= 202; id++)
        {
            store.Animals[id] = Animal(id);
        }

        var service = new TestIucnStatusService
        {
            Refresh = (id, _, _) => Task.FromResult(id <= 101
                ? new IucnRefreshResult(IucnRefreshOutcome.StatusChanged, "least concern", "endangered", 2024)
                : new IucnRefreshResult(IucnRefreshOutcome.Unmapped, CategoryCode: "LR/cd"))
        };
        var worker = CreateWorker(store, service);
        await worker.StartAsync(CancellationToken.None);

        Assert.True(worker.TryStart(false));
        await worker.WaitForCompletionAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        var status = await worker.GetStatusAsync(CancellationToken.None);
        Assert.Equal(202, status.Examined);
        Assert.Equal(101, status.StatusChanged);
        Assert.Equal(101, status.Unmapped);
        Assert.Equal(100, status.Changes.Count);
        Assert.True(status.ChangesTruncated);
        Assert.Equal(100, status.Problems.Count);
        Assert.True(status.ProblemsTruncated);
        await worker.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void Backfill_does_not_start_without_a_token()
    {
        var store = new FakeIucnBackfillStore();
        var worker = CreateWorker(store, new TestIucnStatusService(), token: " ");

        Assert.False(worker.TryStart(false));
        Assert.Equal(0, store.SnapshotCalls);
    }

    private static IucnBackfillWorker CreateWorker(FakeIucnBackfillStore store, IIucnStatusService service,
        string token = "test-iucn-token-not-real") =>
        new(store, service, Options.Create(new IucnSettings { ApiToken = token }),
            new TestIucnLogger<IucnBackfillWorker>());

    private static IucnBackfillAnimal Animal(int id) => new()
    {
        Id = id,
        ScientificName = $"Animalus species{id}"
    };
}