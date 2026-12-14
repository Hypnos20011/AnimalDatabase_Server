using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Tests;

public class GameFieldsMigrationTests
{
    [Fact]
    public void Migration_adds_nullable_game_fields_and_only_initializes_range_kind()
    {
        var root = FindRepositoryRoot();
        var migrationPath = Path.Combine(root, "Database", "game_fields.sql");
        Assert.True(File.Exists(migrationPath), $"Migration file was not found at {migrationPath}.");
        var sql = File.ReadAllText(migrationPath);

        Assert.Matches(new Regex(
            @"ADD\s+COLUMN\s+IF\s+NOT\s+EXISTS\s+danger_level\s+VARCHAR\(20\)\s+NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(
            @"ADD\s+COLUMN\s+IF\s+NOT\s+EXISTS\s+activity_pattern\s+VARCHAR\(20\)\s+NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(
            @"ADD\s+COLUMN\s+IF\s+NOT\s+EXISTS\s+skittishness\s+VARCHAR\(16\)\s+NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(
            @"ADD\s+COLUMN\s+IF\s+NOT\s+EXISTS\s+handling_ok\s+TINYINT\(1\)\s+NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(
            @"ADD\s+COLUMN\s+IF\s+NOT\s+EXISTS\s+range_kind\s+VARCHAR\(16\)\s+NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(
            @"UPDATE\s+animals\s+SET\s+range_kind\s*=\s*'found_in'\s+WHERE\s+range_kind\s+IS\s+NULL\s+AND\s+range_region\s+IS\s+NOT\s+NULL\s+AND\s+TRIM\(range_region\)\s*<>\s*''\s*;",
            RegexOptions.IgnoreCase), sql);
        Assert.Single(Regex.Matches(sql, @"\bUPDATE\b", RegexOptions.IgnoreCase).Cast<Match>());
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(DELETE|DROP|MODIFY|INSERT)\b"), sql);
        Assert.DoesNotMatch(new Regex(@"\bADD\s+COLUMN\b[^;]*\bNOT\s+NULL\b", RegexOptions.IgnoreCase), sql);
        Assert.DoesNotMatch(new Regex(@"\bDEFAULT\b", RegexOptions.IgnoreCase), sql);
        Assert.DoesNotMatch(new Regex(@"\b(is_endemic|endemic_to)\b", RegexOptions.IgnoreCase), sql);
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