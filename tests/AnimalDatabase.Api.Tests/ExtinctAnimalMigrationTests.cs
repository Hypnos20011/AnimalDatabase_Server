using System.Text.RegularExpressions;
using AnimalDatabase.Api.Data;

namespace AnimalDatabase.Api.Tests;

public class ExtinctAnimalMigrationTests
{
    [Fact]
    public void Migration_creates_dinosaur_tables_without_touching_animals()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(root, "Database", "extinct_animals.sql"));
        var schema = File.ReadAllText(Path.Combine(root, "deploy", "schema.sql"));

        Assert.Equal(4, Regex.Matches(migration, @"CREATE\s+TABLE\s+IF\s+NOT\s+EXISTS", RegexOptions.IgnoreCase).Count);
        Assert.Contains("CREATE TABLE IF NOT EXISTS `extinct_animals`", migration);
        Assert.Contains("CREATE TABLE IF NOT EXISTS `extinct_animal_images`", migration);
        Assert.Contains("CREATE TABLE IF NOT EXISTS `extinct_animal_fossil_areas`", migration);
        Assert.Contains("CREATE TABLE IF NOT EXISTS `extinct_animal_fact_sources`", migration);
        Assert.Contains("`status` enum('pending','approved','rejected')", migration);
        Assert.Contains("`submitted_by` enum('tester','admin')", migration);
        Assert.Contains("`unknown_facts` json", migration);
        Assert.Contains("FOREIGN KEY (`extinct_animal_id`) REFERENCES `extinct_animals` (`id`) ON DELETE CASCADE", migration);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(ALTER|DROP|INSERT|UPDATE|DELETE)\b"), migration);
        Assert.DoesNotContain("`animals`", migration);
        Assert.DoesNotContain("`animal_images`", migration);

        foreach (var line in NonCommentLines(migration))
        {
            Assert.Contains(line, schema);
        }
    }

    [Fact]
    public void Seed_inserts_three_wikipedia_dinosaurs_and_leaves_measurements_unset()
    {
        var root = FindRepositoryRoot();
        var seed = File.ReadAllText(Path.Combine(root, "Database", "extinct_animals_seed.sql"));
        var schema = File.ReadAllText(Path.Combine(root, "deploy", "schema.sql"));
        var readme = File.ReadAllText(Path.Combine(root, "deploy", "README.md"));

        Assert.Contains("'Tyrannosaurus rex'", seed);
        Assert.Contains("'Triceratops horridus'", seed);
        Assert.Contains("'Stegosaurus stenops'", seed);
        Assert.Contains("https://en.wikipedia.org/wiki/Tyrannosaurus", seed);
        Assert.Contains("https://en.wikipedia.org/wiki/Triceratops", seed);
        Assert.Contains("https://en.wikipedia.org/wiki/Stegosaurus", seed);
        Assert.Contains("'north america'", seed);
        Assert.Contains("Fun fact:", seed);
        Assert.DoesNotContain("length_mm", seed);
        Assert.DoesNotContain("weight_grams", seed);
        Assert.DoesNotContain("lived_mya", seed);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(ALTER|DROP|UPDATE|DELETE)\b"), seed);
        Assert.DoesNotMatch(new Regex(@"\banimals\b", RegexOptions.IgnoreCase), seed);

        foreach (var line in NonCommentLines(seed))
        {
            Assert.Contains(line, schema);
        }

        Assert.Contains("Database/extinct_animals.sql", readme);
        Assert.Contains("Database/extinct_animals_seed.sql", readme);
    }

    [Fact]
    public void List_query_filters_status_period_and_diet_without_reading_animals()
    {
        Assert.Contains("d.status IN @Statuses", ExtinctAnimalRepository.ListSql);
        Assert.Contains("@Period IS NULL OR d.period = @Period", ExtinctAnimalRepository.ListSql);
        Assert.Contains("@Diet IS NULL OR d.diet = @Diet", ExtinctAnimalRepository.ListSql);
        Assert.Contains("@Group IS NULL OR d.animal_group = @Group", ExtinctAnimalRepository.ListSql);
        Assert.Contains("ORDER BY d.common_name", ExtinctAnimalRepository.ListSql);
        Assert.DoesNotContain("FROM animal_images", ExtinctAnimalRepository.ListSql);
        Assert.DoesNotContain("FROM animals", ExtinctAnimalRepository.ListSql);
    }

    [Fact]
    public void Media_sync_keeps_animal_urls_and_adds_dinosaur_urls()
    {
        Assert.Contains("FROM animal_images", ImageMediaStore.SyncSql);
        Assert.Contains("FROM extinct_animal_images", ImageMediaStore.SyncSql);
        Assert.Contains("animal_images", ImageMediaStore.OrphanSql);
        Assert.Contains("extinct_animal_images", ImageMediaStore.OrphanSql);
        Assert.Contains("NOT EXISTS (SELECT 1 FROM animal_images", ImageMediaStore.OrphanSql);
        Assert.Contains("NOT EXISTS (SELECT 1 FROM extinct_animal_images", ImageMediaStore.OrphanSql);
    }

    private static IEnumerable<string> NonCommentLines(string sql)
    {
        return sql.Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.Length > 0 && !line.StartsWith("--", StringComparison.Ordinal));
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
