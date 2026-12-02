using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Tests;

public class AnimalHabitatTypesMigrationTests
{
    [Fact]
    public void Migration_is_idempotent_and_does_not_modify_or_drop_animals()
    {
        var root = FindRepositoryRoot();
        var migrationPath = Path.Combine(root, "Database", "animal_habitat_types.sql");
        Assert.True(File.Exists(migrationPath), $"Migration file was not found at {migrationPath}.");
        var sql = File.ReadAllText(migrationPath);

        Assert.True(sql.Contains("CREATE TABLE IF NOT EXISTS", StringComparison.OrdinalIgnoreCase));
        Assert.True(sql.Contains("INSERT IGNORE", StringComparison.OrdinalIgnoreCase));
        Assert.True(sql.Contains("ON DELETE CASCADE", StringComparison.OrdinalIgnoreCase));
        Assert.Matches(
            new Regex(@"PRIMARY KEY\s*\(\s*`animal_id`\s*,\s*`habitat_type`\s*\)", RegexOptions.IgnoreCase),
            sql);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(UPDATE|DELETE|DROP)\b"), sql);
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