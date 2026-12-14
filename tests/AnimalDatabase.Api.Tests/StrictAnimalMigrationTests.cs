using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Tests;

public class StrictAnimalMigrationTests
{
    [Fact]
    public void Animal_range_migration_creates_only_the_ordered_area_table()
    {
        var sql = ReadMigration("animal_range.sql");

        Assert.Single(Regex.Matches(sql, "CREATE TABLE IF NOT EXISTS", RegexOptions.IgnoreCase));
        Assert.Matches(new Regex(@"animal_id`\s+int\(11\)\s+NOT NULL[\s\S]*?`area`\s+varchar\(30\)\s+NOT NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(@"PRIMARY KEY\s*\(\s*`animal_id`\s*,\s*`area`\s*\)",
            RegexOptions.IgnoreCase), sql);
        Assert.Contains("idx_animal_range_areas_area", sql);
        Assert.DoesNotContain("animal_range_countries", sql);
        Assert.Single(Regex.Matches(sql, "ON DELETE CASCADE", RegexOptions.IgnoreCase));
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(DROP|UPDATE|DELETE|INSERT|ALTER)\b"), sql);
        AssertNoSqlComments(sql);
    }

    [Fact]
    public void Range_dataset_migration_only_creates_the_source_country_lookup_table()
    {
        var sql = ReadMigration("range_datasets.sql");

        Assert.Single(Regex.Matches(sql, "CREATE TABLE IF NOT EXISTS", RegexOptions.IgnoreCase));
        Assert.Contains("`dataset_key` varchar(20) NOT NULL", sql);
        Assert.Contains("`name_key` varchar(255) NOT NULL", sql);
        Assert.Contains("`country_name` varchar(100) NOT NULL", sql);
        Assert.Contains("`country_code` char(2) DEFAULT NULL", sql);
        Assert.Matches(new Regex(@"PRIMARY KEY\s*\(\s*`dataset_key`\s*,\s*`name_key`\s*,\s*`country_name`\s*\)",
            RegexOptions.IgnoreCase), sql);
        Assert.Contains("idx_range_dataset_name_key", sql);
        Assert.DoesNotContain("FOREIGN KEY", sql, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(DROP|UPDATE|DELETE|INSERT|ALTER)\b"), sql);
        AssertNoSqlComments(sql);
    }

    [Fact]
    public void Image_focus_migration_adds_nullable_unsigned_percentage_columns_idempotently()
    {
        var sql = ReadMigration("image_focus.sql");

        Assert.Matches(new Regex(@"ADD COLUMN IF NOT EXISTS focus_x TINYINT UNSIGNED DEFAULT NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.Matches(new Regex(@"ADD COLUMN IF NOT EXISTS focus_y TINYINT UNSIGNED DEFAULT NULL",
            RegexOptions.IgnoreCase), sql);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(DROP|UPDATE|DELETE|INSERT|MODIFY)\b"), sql);
        AssertNoSqlComments(sql);
    }

    [Fact]
    public void Unknown_facts_migration_adds_only_the_nullable_json_column()
    {
        var sql = ReadMigration("animal_unknown_facts.sql");

        Assert.Matches(new Regex(@"ADD COLUMN IF NOT EXISTS unknown_facts JSON DEFAULT NULL", RegexOptions.IgnoreCase),
            sql);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(DROP|UPDATE|DELETE|INSERT|MODIFY)\b"), sql);
        AssertNoSqlComments(sql);
    }

    [Fact]
    public void Drop_migration_contains_only_the_idempotent_domestication_column_drop()
    {
        var sql = Regex.Replace(ReadMigration("drop_is_domesticated.sql"), @"\s+", " ").Trim();

        Assert.Equal("ALTER TABLE animals DROP COLUMN IF EXISTS is_domesticated;", sql);
    }

    [Fact]
    public void Drop_migration_contains_only_the_idempotent_range_countries_table_drop()
    {
        var sql = Regex.Replace(ReadMigration("drop_range_countries.sql"), @"\s+", " ").Trim();

        Assert.Equal("DROP TABLE IF EXISTS animal_range_countries;", sql);
    }

    private static string ReadMigration(string fileName)
    {
        var migrationPath = Path.Combine(FindRepositoryRoot(), "Database", fileName);
        Assert.True(File.Exists(migrationPath), $"Migration file was not found at {migrationPath}.");
        return File.ReadAllText(migrationPath);
    }

    private static void AssertNoSqlComments(string sql)
    {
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