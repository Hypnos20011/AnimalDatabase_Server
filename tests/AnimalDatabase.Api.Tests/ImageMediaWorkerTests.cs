using System.Collections.Concurrent;
using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Services.Media;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NetVips;

namespace AnimalDatabase.Api.Tests;

public class ImageMediaWorkerTests
{
    [Fact]
    public async Task Processes_one_photo_at_a_time_and_retries_transient_failures()
    {
        var root = NewTempRoot();
        var sourcePath = WriteJpeg(root, 1000, 500);
        var records = new List<ImageMediaRecord>
        {
            new() { Id = 1, SourceUrl = "https://upload.wikimedia.org/ready.jpg", Status = "pending" },
            new() { Id = 2, SourceUrl = "https://upload.wikimedia.org/retry.jpg", Status = "pending" }
        };
        var store = new FakeImageMediaStore(records);
        var storage = new FakeMediaStorage();
        var downloader = new FakeDownloader(sourcePath, root, new HashSet<string>(["retry.jpg"]));
        var queue = new MediaWorkQueue(true);
        for (var index = 0; index < 50; index++)
        {
            queue.Notify();
        }

        var worker = CreateWorker(root, store, storage, downloader, queue);
        try
        {
            await worker.StartAsync(CancellationToken.None);
            await store.PassCompleted.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await worker.StopAsync(CancellationToken.None);

            Assert.Equal("ready", records[0].Status);
            Assert.Equal("pending", records[1].Status);
            Assert.Equal(1, records[1].Attempts);
            Assert.True(records[1].NextAttemptAt > DateTime.UtcNow);
            Assert.Equal(2, downloader.CallCount);
            Assert.Equal(1, downloader.MaxConcurrentCalls);
            Assert.InRange(store.SyncCalls, 1, 2);
            Assert.NotEmpty(storage.Objects);
            Assert.All(store.Failures, failure => Assert.True(failure.Transient));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            worker.Dispose();
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Retries_original_wikimedia_files_using_the_stored_thumbnail_after_a_permanent_error()
    {
        var root = NewTempRoot();
        var sourcePath = WriteJpeg(root, 800, 600);
        var source = new Uri("https://thumb.wikimedia.org/wikipedia/commons/thumb/a/ab/Example.jpg/1280px-Example.jpg");
        var record = new ImageMediaRecord { Id = 1, SourceUrl = source.AbsoluteUri, Status = "pending" };
        var store = new FakeImageMediaStore([record]);
        var downloader = new FakeDownloader(sourcePath, root, new HashSet<string>(), new HashSet<string>(["Example.jpg"]));
        var worker = CreateWorker(root, store, new FakeMediaStorage(), downloader, new MediaWorkQueue(true));
        try
        {
            await worker.StartAsync(CancellationToken.None);
            await store.PassCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await worker.StopAsync(CancellationToken.None);

            Assert.Equal("ready", record.Status);
            Assert.Equal(
                ["https://upload.wikimedia.org/wikipedia/commons/a/ab/Example.jpg", source.AbsoluteUri],
                downloader.RequestedUrls);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            worker.Dispose();
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Keeps_existing_ready_objects_and_reprocesses_a_ready_row_with_a_missing_variant()
    {
        var root = NewTempRoot();
        var sourcePath = WriteJpeg(root, 1000, 500);
        const string existingHash = "abcdef0123456789abcdef0123456789";
        const string missingHash = "0123456789abcdef0123456789abcdef";
        var records = new List<ImageMediaRecord>
        {
            new()
            {
                Id = 1, SourceUrl = "https://upload.wikimedia.org/ready.jpg", Status = "ready",
                ContentHash = existingHash, VariantWidths = "480", Width = 480, Height = 240
            },
            new()
            {
                Id = 2, SourceUrl = "https://upload.wikimedia.org/missing.jpg", Status = "ready",
                ContentHash = missingHash, VariantWidths = "480", Width = 480, Height = 240
            }
        };
        var store = new FakeImageMediaStore(records);
        var storage = new FakeMediaStorage();
        var existingKey = MediaPresentationFactory.ObjectKey(existingHash, 480);
        storage.Objects[existingKey] = [1];
        var downloader = new FakeDownloader(sourcePath, root, new HashSet<string>());
        var worker = CreateWorker(root, store, storage, downloader, new MediaWorkQueue(true));
        try
        {
            await worker.StartAsync(CancellationToken.None);
            await store.PassCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await worker.StopAsync(CancellationToken.None);

            Assert.Equal("ready", records[0].Status);
            Assert.Equal(existingHash, records[0].ContentHash);
            Assert.Equal("ready", records[1].Status);
            Assert.NotEqual(missingHash, records[1].ContentHash);
            Assert.Single(downloader.RequestedUrls);
            Assert.Contains(existingKey, storage.Objects.Keys);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            worker.Dispose();
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Marks_a_permanent_failure_immediately_and_stops_transient_retries_at_the_limit()
    {
        var root = NewTempRoot();
        var records = new List<ImageMediaRecord>
        {
            new() { Id = 1, SourceUrl = "https://upload.wikimedia.org/permanent.jpg", Status = "pending" },
            new() { Id = 2, SourceUrl = "https://upload.wikimedia.org/retry.jpg", Status = "pending", Attempts = 2 }
        };
        var store = new FakeImageMediaStore(records);
        var downloader = new FakeDownloader(string.Empty, root, new HashSet<string>(["retry.jpg"]),
            new HashSet<string>(["permanent.jpg"]));
        var worker = CreateWorker(root, store, new FakeMediaStorage(), downloader, new MediaWorkQueue(true));
        try
        {
            await worker.StartAsync(CancellationToken.None);
            await store.PassCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await worker.StopAsync(CancellationToken.None);

            Assert.Equal("failed", records[0].Status);
            Assert.Equal(1, records[0].Attempts);
            Assert.Null(records[0].NextAttemptAt);
            Assert.Equal("failed", records[1].Status);
            Assert.Equal(3, records[1].Attempts);
            Assert.Null(records[1].NextAttemptAt);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            worker.Dispose();
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Removes_unreferenced_orphan_files_but_keeps_hashes_used_by_live_photos()
    {
        var root = NewTempRoot();
        const string sharedHash = "abcdef0123456789abcdef0123456789";
        const string orphanHash = "0123456789abcdef0123456789abcdef";
        var recentHash = "fedcba9876543210fedcba9876543210";
        var orphans = new List<ImageMediaRecord>
        {
            new()
            {
                Id = 1,
                SourceUrl = "https://upload.wikimedia.org/deleted-shared.jpg",
                Status = "ready",
                ContentHash = sharedHash,
                VariantWidths = "480",
                ContentHashInUse = true
            },
            new()
            {
                Id = 2,
                SourceUrl = "https://upload.wikimedia.org/deleted.jpg",
                Status = "ready",
                ContentHash = orphanHash,
                VariantWidths = "960",
                ContentHashInUse = false
            },
            new()
            {
                Id = 3,
                SourceUrl = "https://upload.wikimedia.org/deleted-recent.jpg",
                Status = "ready",
                ContentHash = recentHash,
                VariantWidths = "1200",
                UpdatedAt = DateTime.UtcNow
            }
        };
        var store = new FakeImageMediaStore([]) { Orphans = orphans };
        var storage = new FakeMediaStorage();
        var sharedKey = MediaPresentationFactory.ObjectKey(sharedHash, 480);
        var orphanKey = MediaPresentationFactory.ObjectKey(orphanHash, 960);
        var recentKey = MediaPresentationFactory.ObjectKey(recentHash, 1200);
        storage.Objects[sharedKey] = [1];
        storage.Objects[orphanKey] = [2];
        storage.Objects[recentKey] = [3];
        var worker = CreateWorker(root, store, storage, new FakeDownloader(string.Empty, root, new HashSet<string>()),
            new MediaWorkQueue(true));
        try
        {
            await worker.StartAsync(CancellationToken.None);
            await store.PassCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await worker.StopAsync(CancellationToken.None);

            Assert.Contains(sharedKey, storage.Objects.Keys);
            Assert.DoesNotContain(orphanKey, storage.Objects.Keys);
            Assert.Contains(recentKey, storage.Objects.Keys);
            Assert.Equal(new[] { 1, 2 }, store.DeletedOrphanIds);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            worker.Dispose();
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Keeps_running_after_a_pass_level_database_failure_and_accepts_a_wakeup()
    {
        var root = NewTempRoot();
        var store = new FakeImageMediaStore([]) { FailFirstSync = true };
        var queue = new MediaWorkQueue(true);
        var worker = CreateWorker(root, store, new FakeMediaStorage(),
            new FakeDownloader(string.Empty, root, new HashSet<string>()), queue);
        try
        {
            await worker.StartAsync(CancellationToken.None);
            await store.FirstSyncFailed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            queue.Notify();
            await store.PassCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await worker.StopAsync(CancellationToken.None);

            Assert.Equal(2, store.SyncCalls);
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
            worker.Dispose();
            DeleteTempRoot(root);
        }
    }

    [Fact]
    public async Task Restart_resumes_a_photo_left_pending_after_a_pass_failure()
    {
        var root = NewTempRoot();
        var sourcePath = WriteJpeg(root, 1000, 500);
        var record = new ImageMediaRecord
        {
            Id = 1,
            SourceUrl = "https://upload.wikimedia.org/pending.jpg",
            Status = "pending"
        };
        var store = new FakeImageMediaStore([record]) { FailFirstSync = true };
        var firstWorker = CreateWorker(root, store, new FakeMediaStorage(),
            new FakeDownloader(sourcePath, root, new HashSet<string>()), new MediaWorkQueue(true));
        try
        {
            await firstWorker.StartAsync(CancellationToken.None);
            await store.FirstSyncFailed.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await firstWorker.StopAsync(CancellationToken.None);

            var resumedDownloader = new FakeDownloader(sourcePath, root, new HashSet<string>());
            var resumedWorker = CreateWorker(root, store, new FakeMediaStorage(), resumedDownloader,
                new MediaWorkQueue(true));
            try
            {
                await resumedWorker.StartAsync(CancellationToken.None);
                await store.PassCompleted.Task.WaitAsync(TimeSpan.FromSeconds(10));
                await resumedWorker.StopAsync(CancellationToken.None);

                Assert.Equal("ready", record.Status);
                Assert.Single(resumedDownloader.RequestedUrls);
                Assert.Equal(2, store.SyncCalls);
            }
            finally
            {
                await resumedWorker.StopAsync(CancellationToken.None);
                resumedWorker.Dispose();
            }
        }
        finally
        {
            await firstWorker.StopAsync(CancellationToken.None);
            firstWorker.Dispose();
            DeleteTempRoot(root);
        }
    }

    private static ImageMediaWorker CreateWorker(string root, FakeImageMediaStore store, FakeMediaStorage storage,
        FakeDownloader downloader, MediaWorkQueue queue)
    {
        var settings = new MediaSettings { TempRoot = root, DelayBetweenDownloadsSeconds = 0 };
        return new ImageMediaWorker(Options.Create(settings), store, storage, downloader,
            new ImagePipeline(settings, storage), queue, NullLogger<ImageMediaWorker>.Instance);
    }

    private static string WriteJpeg(string root, int width, int height)
    {
        using var image = Image.Black(width, height, bands: 3);
        var path = Path.Combine(root, "seed.jpg");
        File.WriteAllBytes(path, image.JpegsaveBuffer(q: 90));
        return path;
    }

    private static string NewTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "animal-worker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static void DeleteTempRoot(string root)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class FakeMediaStorage : IMediaStorage
    {
        public ConcurrentDictionary<string, byte[]> Objects { get; } = new(StringComparer.Ordinal);
        public string GetPublicUrl(string objectKey) => "/media/" + objectKey;

        public async Task WriteAsync(string objectKey, Stream content, long contentLength,
            CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            await content.CopyToAsync(buffer, cancellationToken);
            Objects[objectKey] = buffer.ToArray();
        }

        public Task<bool> ExistsAsync(string objectKey, CancellationToken cancellationToken) =>
            Task.FromResult(Objects.ContainsKey(objectKey));

        public Task DeleteAsync(string objectKey, CancellationToken cancellationToken)
        {
            Objects.TryRemove(objectKey, out _);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDownloader(string seedPath, string root, IReadOnlySet<string> transientPaths,
        IReadOnlySet<string>? permanentPaths = null) : IImageDownloader
    {
        private int _activeCalls;
        private int _callCount;
        private int _maxConcurrentCalls;

        public int CallCount => _callCount;
        public int MaxConcurrentCalls => _maxConcurrentCalls;
        public List<string> RequestedUrls { get; } = [];

        public async Task<DownloadedImage> DownloadAsync(Uri source, CancellationToken cancellationToken)
        {
            var active = Interlocked.Increment(ref _activeCalls);
            InterlockedExtensions.Max(ref _maxConcurrentCalls, active);
            var call = Interlocked.Increment(ref _callCount);
            RequestedUrls.Add(source.AbsoluteUri);
            try
            {
                await Task.Delay(20, cancellationToken);
                if (permanentPaths?.Contains(Path.GetFileName(source.AbsolutePath)) == true)
                {
                    throw new MediaProcessingException("Image host returned a permanent error", false);
                }

                if (transientPaths.Contains(Path.GetFileName(source.AbsolutePath)))
                {
                    throw new MediaProcessingException("Image host temporarily failed the request", true,
                        TimeSpan.FromSeconds(30));
                }

                var path = Path.Combine(root, "download-" + call + ".jpg");
                File.Copy(seedPath, path);
                return new DownloadedImage(path, new FileInfo(path).Length, source);
            }
            finally
            {
                Interlocked.Decrement(ref _activeCalls);
            }
        }
    }

    private sealed class FakeImageMediaStore(IReadOnlyCollection<ImageMediaRecord> records) : IImageMediaStore
    {
        private readonly List<ImageMediaRecord> _records = records.ToList();
        private int _syncCalls;

        public List<ImageMediaRecord> Orphans { get; set; } = [];
        public bool FailFirstSync { get; set; }
        public int SyncCalls => _syncCalls;
        public List<int> DeletedOrphanIds { get; } = [];
        public List<(string Error, bool Transient)> Failures { get; } = [];
        public TaskCompletionSource PassCompleted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource FirstSyncFailed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task SyncAsync(CancellationToken cancellationToken)
        {
            _syncCalls++;
            if (FailFirstSync && _syncCalls == 1)
            {
                FirstSyncFailed.TrySetResult();
                throw new InvalidOperationException("Transient database failure");
            }

            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ImageMediaRecord>> GetOrphansAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ImageMediaRecord>>(Orphans
                .Where(record => record.UpdatedAt < DateTime.UtcNow.AddMinutes(-10)).ToArray());

        public Task DeleteOrphansAsync(IReadOnlyCollection<int> ids, CancellationToken cancellationToken)
        {
            DeletedOrphanIds.AddRange(ids);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ImageMediaRecord>> GetReadyAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ImageMediaRecord>>(_records.Where(record => record.Status == "ready").ToArray());

        public Task MarkPendingAsync(int id, CancellationToken cancellationToken)
        {
            var record = _records.Single(value => value.Id == id);
            record.Status = "pending";
            record.ContentHash = null;
            record.VariantWidths = null;
            record.Width = null;
            record.Height = null;
            record.BytesTotal = null;
            record.Attempts = 0;
            record.NextAttemptAt = null;
            record.LastError = null;
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<ImageMediaRecord>> GetDueAsync(CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ImageMediaRecord>>(_records.Where(record => record.Status == "pending" &&
                (record.NextAttemptAt is null || record.NextAttemptAt <= DateTime.UtcNow)).ToArray());

        public Task MarkReadyAsync(int id, ProcessedImage processed, CancellationToken cancellationToken)
        {
            var record = _records.Single(value => value.Id == id);
            record.Status = "ready";
            record.ContentHash = processed.ContentHash;
            record.Width = processed.Width;
            record.Height = processed.Height;
            record.VariantWidths = processed.VariantWidths;
            record.BytesTotal = processed.BytesTotal;
            record.Attempts = 0;
            record.NextAttemptAt = null;
            record.LastError = null;
            return Task.CompletedTask;
        }

        public Task MarkFailureAsync(int id, string error, bool transient, int maxAttempts, TimeSpan? retryAfter,
            int attempts, CancellationToken cancellationToken)
        {
            var record = _records.Single(value => value.Id == id);
            var decision = MediaRetryPolicy.Decide(attempts, maxAttempts, transient, retryAfter, DateTime.UtcNow);
            record.Status = decision.Retry ? "pending" : "failed";
            record.Attempts = decision.Attempts;
            record.NextAttemptAt = decision.NextAttemptAt;
            record.LastError = error;
            Failures.Add((error, transient));
            return Task.CompletedTask;
        }

        public Task<ImageMediaSummary> GetSummaryAsync(CancellationToken cancellationToken)
        {
            var summary = new ImageMediaSummary
            {
                Pending = _records.Count(record => record.Status == "pending"),
                Ready = _records.Count(record => record.Status == "ready"),
                Failed = _records.Count(record => record.Status == "failed"),
                TotalBytes = _records.Where(record => record.Status == "ready").Sum(record => record.BytesTotal ?? 0)
            };
            PassCompleted.TrySetResult();
            return Task.FromResult(summary);
        }

        public Task<int> RetryFailedAsync(CancellationToken cancellationToken)
        {
            var failed = _records.Where(record => record.Status == "failed").ToArray();
            foreach (var record in failed)
            {
                record.Status = "pending";
                record.Attempts = 0;
                record.NextAttemptAt = null;
                record.LastError = null;
            }

            return Task.FromResult(failed.Length);
        }
    }

    private static class InterlockedExtensions
    {
        public static void Max(ref int location, int value)
        {
            int current;
            do
            {
                current = Volatile.Read(ref location);
                if (current >= value)
                {
                    return;
                }
            } while (Interlocked.CompareExchange(ref location, value, current) != current);
        }
    }
}