using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Tests;

public class AnimalLegSpanMigrationTests
{
    [Fact]
    public void Migration_adds_nullable_columns_without_other_data_changes()
    {
        var root = FindRepositoryRoot();
        var migrationPath = Path.Combine(root, "Database", "animal_leg_span.sql");
        Assert.True(File.Exists(migrationPath), $"Migration file was not found at {migrationPath}.");
        var sql = File.ReadAllText(migrationPath);

        Assert.Matches(new Regex(
            @"ADD\s+COLUMN\s+IF\s+NOT\s+EXISTS\s+leg_span_mm_min\s+DECIMAL\(10,2\)\s+NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(
            @"ADD\s+COLUMN\s+IF\s+NOT\s+EXISTS\s+leg_span_mm_max\s+DECIMAL\(10,2\)\s+NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(UPDATE|DELETE|DROP|MODIFY|INSERT)\b"), sql);
        Assert.DoesNotMatch(new Regex(@"\bNOT\s+NULL\b", RegexOptions.IgnoreCase), sql);
        Assert.DoesNotMatch(new Regex(@"\bDEFAULT\b", RegexOptions.IgnoreCase), sql);
        Assert.DoesNotContain("--", sql);
        Assert.DoesNotContain("/*", sql);
    }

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
}