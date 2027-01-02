using AnimalDatabase.Api.Data;
using AnimalDatabase.Api.Models;

namespace AnimalDatabase.Api.Tests;

public class SearchPrivacyMigrationTests
{
    [Fact]
    public void Search_insert_persists_only_the_animal_reference()
    {
        Assert.Contains("INSERT INTO searches (animal_id)", SearchRepository.InsertSearchSql);
        Assert.Contains("@AnimalId", SearchRepository.InsertSearchSql);
        Assert.DoesNotContain("query_text", SearchRepository.InsertSearchSql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("QueryText", SearchRepository.InsertSearchSql, StringComparison.OrdinalIgnoreCase);
        Assert.NotNull(typeof(CreateSearchRequest).GetProperty(nameof(CreateSearchRequest.QueryText)));
    }

    [Fact]
    public void Fresh_schema_omits_raw_terms_and_upgrade_scrubs_before_dropping_the_column()
    {
        var root = FindRepositoryRoot();
        var installSchema = File.ReadAllText(Path.Combine(root, "deploy", "schema.sql"));
        var searchSchema = File.ReadAllText(Path.Combine(root, "Database", "searches.sql"));
        var migration = File.ReadAllText(Path.Combine(root, "Database", "remove_search_query_text.sql"));

        Assert.DoesNotContain("query_text", installSchema, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("query_text", searchSchema, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private search phrase", installSchema, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("private search phrase", searchSchema, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("UPDATE searches SET query_text = '' WHERE query_text <> ''", migration);
        Assert.Contains("ALTER TABLE searches DROP COLUMN IF EXISTS query_text", migration);
        Assert.True(migration.IndexOf("UPDATE searches", StringComparison.Ordinal) <
                    migration.IndexOf("DROP COLUMN", StringComparison.Ordinal));

        var readme = File.ReadAllText(Path.Combine(root, "deploy", "README.md"));
        Assert.Contains("only after this API is live", readme);
        Assert.Contains("The previous API still writes `searches.query_text`", readme);
        Assert.Contains("`Database/remove_search_query_text.sql` are separate final steps after the new API is healthy",
            readme);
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