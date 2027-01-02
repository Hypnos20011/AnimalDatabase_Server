using System.Diagnostics;
using System.Text;

namespace AnimalDatabase.Api.Tests;

public sealed class UnixFactAttribute : FactAttribute
{
    public UnixFactAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "These deployment script tests require a Unix environment with Bash and flock.";
        }
    }
}

public sealed class UnixTheoryAttribute : TheoryAttribute
{
    public UnixTheoryAttribute()
    {
        if (OperatingSystem.IsWindows())
        {
            Skip = "These deployment script tests require a Unix environment with Bash and flock.";
        }
    }
}

public sealed class RedeployScriptTests : IDisposable
{
    private const string MasterSha = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static readonly string[] Repositories =
    [
        "AnimalDatabase_Server",
        "AnimalDatabase_UI",
        "AnimalDatabaseDinosaurSection",
        "AnimalDatabase_Game_UI"
    ];

    private readonly string _root;
    private readonly string _bin;
    private readonly string _deployRoot;
    private readonly string _stateDir;
    private readonly string _invokedMarker;

    public RedeployScriptTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "adb-redeploy-" + Guid.NewGuid().ToString("N"));
        _bin = Path.Combine(_root, "bin");
        _deployRoot = Path.Combine(_root, "deploy-root");
        _stateDir = Path.Combine(_root, "state");
        _invokedMarker = Path.Combine(_stateDir, "redeploy-invoked");
        Directory.CreateDirectory(_bin);
        Directory.CreateDirectory(Path.Combine(_deployRoot, "AnimalDatabase_Server", "deploy"));
        Directory.CreateDirectory(_stateDir);
        WriteFakeGit(success: true);
        WriteFakeRedeploy();
    }

    public void Dispose()
    {
        Directory.Delete(_root, recursive: true);
    }

    [UnixTheory]
    [InlineData("--ref", "../evil")]
    [InlineData("--ref", "master;id")]
    [InlineData("--ref", "master/")]
    [InlineData("--server-ref", "foo//bar")]
    [InlineData("--ui-ref", "-evil")]
    public async Task Redeploy_rejects_refs_that_are_unsafe_for_archive_urls(string option, string value)
    {
        var result = await RunAsync(RedeployScript(), option, value);

        Assert.Equal(2, result.ExitCode);
        Assert.Contains("redeploy:", result.StdErr);
        Assert.DoesNotContain("Fetching ", result.StdOut);
    }

    [UnixFact]
    public async Task Redeploy_exits_75_when_no_wait_and_another_deploy_holds_the_lock()
    {
        var lockFile = Path.Combine(_stateDir, "redeploy.lock");
        using var holder = StartLockHolder(lockFile);
        try
        {
            await WaitForLockAsync(lockFile);

            var result = await RunAsync(
                RedeployScript(),
                new Dictionary<string, string?> { ["ANIMALDATABASE_AUTO_REDEPLOY_DIR"] = _stateDir },
                "--no-wait",
                "--dir",
                Path.Combine(_root, "unused-deploy"));

            Assert.Equal(75, result.ExitCode);
            Assert.Contains("another deployment holds the lock", result.StdErr);
        }
        finally
        {
            if (!holder.HasExited)
            {
                holder.Kill(entireProcessTree: true);
            }

            await holder.WaitForExitAsync();
        }
    }

    [UnixFact]
    public async Task Auto_redeploy_skips_when_master_shas_are_unchanged()
    {
        WriteShaFile("last-attempted-shas", MasterSha);

        var result = await RunAutoRedeployAsync();

        Assert.Equal(0, result.ExitCode);
        Assert.False(File.Exists(_invokedMarker));
        Assert.Contains("No master changes; no deployment needed.", await ReadLogAsync());
    }

    [UnixFact]
    public async Task Auto_redeploy_runs_redeploy_and_records_success_when_master_shas_change()
    {
        var result = await RunAutoRedeployAsync();

        Assert.Equal(0, result.ExitCode);
        Assert.Equal($"--dir {_deployRoot} --no-wait", (await File.ReadAllTextAsync(_invokedMarker)).Trim());
        Assert.Equal(ExpectedShaFile(MasterSha), await File.ReadAllTextAsync(Path.Combine(_stateDir, "last-deployed-shas")));
        Assert.Contains("AUTO-DEPLOY succeeded:", await ReadLogAsync());
    }

    [UnixFact]
    public async Task Auto_redeploy_restores_last_attempted_shas_when_redeploy_lock_is_busy()
    {
        WriteShaFile("last-attempted-shas", "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb");
        var previous = await File.ReadAllTextAsync(Path.Combine(_stateDir, "last-attempted-shas"));

        var result = await RunAutoRedeployAsync(new Dictionary<string, string?> { ["FAKE_REDEPLOY_EXIT"] = "75" });

        Assert.Equal(0, result.ExitCode);
        Assert.True(File.Exists(_invokedMarker));
        Assert.Equal(previous, await File.ReadAllTextAsync(Path.Combine(_stateDir, "last-attempted-shas")));
        Assert.False(File.Exists(Path.Combine(_stateDir, "last-deployed-shas")));
        Assert.Contains("AUTO-DEPLOY deferred:", await ReadLogAsync());
    }

    [UnixFact]
    public async Task Auto_redeploy_does_not_retry_a_failed_deploy_until_master_changes()
    {
        var failed = await RunAutoRedeployAsync(new Dictionary<string, string?> { ["FAKE_REDEPLOY_EXIT"] = "1" });

        Assert.Equal(1, failed.ExitCode);
        Assert.True(File.Exists(_invokedMarker));
        Assert.Equal(ExpectedShaFile(MasterSha), await File.ReadAllTextAsync(Path.Combine(_stateDir, "last-attempted-shas")));
        Assert.False(File.Exists(Path.Combine(_stateDir, "last-deployed-shas")));

        File.Delete(_invokedMarker);
        var retry = await RunAutoRedeployAsync();

        Assert.Equal(0, retry.ExitCode);
        Assert.False(File.Exists(_invokedMarker));
        Assert.Contains("No master changes; no deployment needed.", await ReadLogAsync());
    }

    [UnixFact]
    public async Task Auto_redeploy_does_not_deploy_when_github_sha_lookup_fails()
    {
        WriteFakeGit(success: false);

        var result = await RunAutoRedeployAsync();

        Assert.Equal(1, result.ExitCode);
        Assert.False(File.Exists(_invokedMarker));
        Assert.False(File.Exists(Path.Combine(_stateDir, "last-attempted-shas")));
        Assert.Contains("AUTO-DEPLOY CHECK FAILED:", await ReadLogAsync());
    }

    private async Task<ScriptResult> RunAutoRedeployAsync(Dictionary<string, string?>? extraEnv = null)
    {
        var environment = new Dictionary<string, string?>
        {
            ["PATH"] = _bin + Path.PathSeparator + Environment.GetEnvironmentVariable("PATH"),
            ["ANIMALDATABASE_DEPLOY_ROOT"] = _deployRoot,
            ["ANIMALDATABASE_AUTO_REDEPLOY_DIR"] = _stateDir
        };
        if (extraEnv is not null)
        {
            foreach (var pair in extraEnv)
            {
                environment[pair.Key] = pair.Value;
            }
        }

        return await RunAsync(Path.Combine(FindRepositoryRoot(), "deploy", "auto-redeploy.sh"), environment);
    }

    private Task<ScriptResult> RunAsync(string script, params string[] arguments) =>
        RunAsync(script, environment: null, arguments);

    private static Task<ScriptResult> RunAsync(
        string script,
        Dictionary<string, string?>? environment,
        params string[] arguments) =>
        RunBashAsync([script, .. arguments], environment);

    private static async Task<ScriptResult> RunBashAsync(
        IReadOnlyList<string> arguments,
        Dictionary<string, string?>? environment = null)
    {
        var start = new ProcessStartInfo
        {
            FileName = "/bin/bash",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        if (environment is not null)
        {
            foreach (var pair in environment)
            {
                start.Environment[pair.Key] = pair.Value;
            }
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start bash.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await process.WaitForExitAsync(timeout.Token);
        return new ScriptResult(process.ExitCode, await stdout, await stderr);
    }

    private Process StartLockHolder(string lockFile)
    {
        var start = new ProcessStartInfo
        {
            FileName = "/bin/bash",
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("exec 9>\"$1\"; flock 9; echo locked; sleep 20");
        start.ArgumentList.Add("lock-holder");
        start.ArgumentList.Add(lockFile);
        var process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start lock holder.");
        return process;
    }

    private static async Task WaitForLockAsync(string lockFile)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            var probe = await RunBashAsync(
                ["-c", "flock -n \"$1\" -c true", "lock-probe", lockFile]);
            if (probe.ExitCode != 0)
            {
                return;
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("Redeploy lock was not acquired.");
    }

    private void WriteFakeGit(bool success)
    {
        var script = success
            ? $"""
               #!/usr/bin/env bash
               if [[ "$1" == "ls-remote" ]]; then
                 printf '%s\trefs/heads/master\n' '{MasterSha}'
                 exit 0
               fi
               exit 1
               """
            : """
              #!/usr/bin/env bash
              echo 'network down' >&2
              exit 1
              """;
        WriteExecutable(Path.Combine(_bin, "git"), script);
    }

    private void WriteFakeRedeploy()
    {
        WriteExecutable(
            Path.Combine(_deployRoot, "AnimalDatabase_Server", "deploy", "redeploy.sh"),
            """
            #!/usr/bin/env bash
            printf '%s\n' "$*" > "$ANIMALDATABASE_AUTO_REDEPLOY_DIR/redeploy-invoked"
            exit "${FAKE_REDEPLOY_EXIT:-0}"
            """);
    }

    private void WriteShaFile(string name, string sha)
    {
        File.WriteAllText(Path.Combine(_stateDir, name), ExpectedShaFile(sha));
    }

    private static string ExpectedShaFile(string sha)
    {
        var builder = new StringBuilder();
        foreach (var repository in Repositories)
        {
            builder.Append(repository).Append(' ').Append(sha).Append('\n');
        }

        return builder.ToString();
    }

    private Task<string> ReadLogAsync() =>
        File.ReadAllTextAsync(Path.Combine(_stateDir, "auto-redeploy.log"));

    private static void WriteExecutable(string path, string contents)
    {
        File.WriteAllText(path, contents.Replace("\r\n", "\n", StringComparison.Ordinal) + "\n");
        if (!OperatingSystem.IsWindows())
        {
            File.SetUnixFileMode(
                path,
                UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
        }
    }

    private static string RedeployScript() => Path.Combine(FindRepositoryRoot(), "deploy", "redeploy.sh");

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AnimalDatabase.Api.sln")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Could not find AnimalDatabase.Api.sln above the test output directory.");
    }

    private sealed record ScriptResult(int ExitCode, string StdOut, string StdErr);
}
