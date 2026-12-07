using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Tests;

public class ImageMediaMigrationTests
{
    [Fact]
    public void Migration_creates_only_the_binary_collated_image_metadata_table()
    {
        var root = FindRepositoryRoot();
        var migrationPath = Path.Combine(root, "Database", "image_media.sql");
        Assert.True(File.Exists(migrationPath), $"Migration file was not found at {migrationPath}.");
        var sql = File.ReadAllText(migrationPath);

        Assert.Matches(new Regex(@"CREATE\s+TABLE\s+IF\s+NOT\s+EXISTS\s+image_media", RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(@"source_url\s+VARCHAR\(500\)\s+CHARACTER\s+SET\s+utf8mb4\s+COLLATE\s+utf8mb4_bin\s+NOT\s+NULL", RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(@"UNIQUE\s+KEY\s+uq_image_media_source_url\s*\(source_url\)", RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(@"KEY\s+idx_image_media_status\s*\(status,\s*next_attempt_at\)", RegexOptions.IgnoreCase), sql);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(DROP|UPDATE|DELETE|INSERT|MODIFY)\b"), sql);
        Assert.DoesNotContain("--", sql);
        Assert.DoesNotContain("/*", sql);
        Assert.DoesNotContain("//", sql);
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