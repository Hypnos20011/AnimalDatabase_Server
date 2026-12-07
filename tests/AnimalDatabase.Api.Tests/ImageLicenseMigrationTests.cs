using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Tests;

public class ImageLicenseMigrationTests
{
    [Fact]
    public void Migration_adds_only_nullable_license_columns_idempotently()
    {
        var root = FindRepositoryRoot();
        var migrationPath = Path.Combine(root, "Database", "image_licenses.sql");
        Assert.True(File.Exists(migrationPath), $"Migration file was not found at {migrationPath}.");
        var sql = File.ReadAllText(migrationPath);

        Assert.Matches(new Regex(
            @"ADD\s+COLUMN\s+IF\s+NOT\s+EXISTS\s+license_name\s+VARCHAR\(80\)\s+DEFAULT\s+NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(
            @"ADD\s+COLUMN\s+IF\s+NOT\s+EXISTS\s+license_url\s+VARCHAR\(500\)\s+DEFAULT\s+NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(DROP|UPDATE|DELETE|INSERT|MODIFY)\b"), sql);
        Assert.DoesNotMatch(new Regex(@"\bNOT\s+NULL\b", RegexOptions.IgnoreCase), sql);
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