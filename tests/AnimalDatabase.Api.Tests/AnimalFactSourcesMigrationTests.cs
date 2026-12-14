using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Tests;

public class AnimalFactSourcesMigrationTests
{
    [Fact]
    public void Migration_creates_only_the_idempotent_source_table_in_the_deployed_schema()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(root, "Database", "animal_fact_sources.sql"));
        var schema = File.ReadAllText(Path.Combine(root, "deploy", "schema.sql"));

        Assert.Single(Regex.Matches(migration, @"CREATE\s+TABLE\s+IF\s+NOT\s+EXISTS", RegexOptions.IgnoreCase)
            .Cast<Match>());
        Assert.Contains("`animal_id` int(11) NOT NULL", migration);
        Assert.Contains("`fact` varchar(20) NOT NULL", migration);
        Assert.Contains("`source_kind` varchar(20) NOT NULL", migration);
        Assert.Contains("`dataset_key` varchar(20) DEFAULT NULL", migration);
        Assert.Contains("`label` varchar(200) DEFAULT NULL", migration);
        Assert.Contains("`source_url` varchar(500) DEFAULT NULL", migration);
        Assert.Contains("`detail` varchar(100) DEFAULT NULL", migration);
        Assert.Contains("`updated_at` timestamp NOT NULL", migration);
        Assert.Contains("PRIMARY KEY (`animal_id`, `fact`)", migration);
        Assert.Contains("FOREIGN KEY (`animal_id`) REFERENCES `animals` (`id`) ON DELETE CASCADE", migration);
        Assert.Contains("ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_uca1400_ai_ci", migration);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(ALTER|DROP|INSERT|UPDATE|DELETE)\b"), migration);
        Assert.Contains("CREATE TABLE IF NOT EXISTS `animal_fact_sources`", schema);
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