using AnimalDatabase.Api.Data;

namespace AnimalDatabase.Api.Tests;

public class ScientificNameUniquenessMigrationTests
{
    [Fact]
    public void Migration_preflights_normalized_duplicates_and_adds_named_unique_indexes()
    {
        var root = FindRepositoryRoot();
        var migration = File.ReadAllText(Path.Combine(root, "Database", "scientific_name_uniqueness.sql"));
        var schema = File.ReadAllText(Path.Combine(root, "deploy", "schema.sql"));
        var extinctMigration = File.ReadAllText(Path.Combine(root, "Database", "extinct_animals.sql"));

        Assert.Contains("resolve every returned group", migration);
        Assert.Contains("GROUP BY LOWER(TRIM(scientific_name)) COLLATE utf8mb4_bin", migration);
        Assert.Equal(2, Count(migration, "HAVING COUNT(*) > 1"));
        Assert.Contains("FROM animals", migration);
        Assert.Contains("FROM extinct_animals", migration);
        Assert.Contains("uq_animals_scientific_name_normalized", migration);
        Assert.Contains("uq_extinct_animals_scientific_name_normalized", migration);
        Assert.Contains("ADD COLUMN IF NOT EXISTS `scientific_name_normalized`", migration);
        Assert.Contains("ADD UNIQUE INDEX IF NOT EXISTS", migration);

        Assert.Contains("GENERATED ALWAYS AS (NULLIF(LOWER(TRIM(`scientific_name`)), '')) PERSISTENT", schema);
        Assert.Contains("UNIQUE KEY `uq_animals_scientific_name_normalized` (`scientific_name_normalized`)", schema);
        Assert.Contains("UNIQUE KEY `uq_extinct_animals_scientific_name_normalized` (`scientific_name_normalized`)",
            schema);
        Assert.Contains("UNIQUE KEY `uq_extinct_animals_scientific_name_normalized` (`scientific_name_normalized`)",
            extinctMigration);

        var readme = File.ReadAllText(Path.Combine(root, "deploy", "README.md"));
        Assert.Contains("Apply the migration after a backup and", readme);
        Assert.Contains("before deploying this API. Its index additions are repeatable", readme);
        Assert.Contains("`Database/scientific_name_uniqueness.sql`", readme);
    }

    [Fact]
    public void Duplicate_lookups_use_the_normalized_index_and_keep_the_existing_preference_order()
    {
        Assert.Contains("scientific_name_normalized = LOWER(TRIM(@ScientificName)) COLLATE utf8mb4_bin",
            AnimalRepository.FindScientificNameDuplicateSql);
        Assert.Contains("ORDER BY CASE WHEN status = 'approved' THEN 0 ELSE 1 END, id LIMIT 1",
            AnimalRepository.FindScientificNameDuplicateSql);
        Assert.DoesNotContain("scientific_name IS NOT NULL", AnimalRepository.FindScientificNameDuplicateSql);

        Assert.Contains("scientific_name_normalized = LOWER(TRIM(@ScientificName)) COLLATE utf8mb4_bin",
            ExtinctAnimalRepository.FindScientificNameDuplicateSql);
        Assert.Contains("ORDER BY CASE WHEN status = 'approved' THEN 0 ELSE 1 END, id LIMIT 1",
            ExtinctAnimalRepository.FindScientificNameDuplicateSql);
        Assert.DoesNotContain("scientific_name IS NOT NULL", ExtinctAnimalRepository.FindScientificNameDuplicateSql);
    }

    private static int Count(string text, string value)
    {
        return text.Split(value).Length - 1;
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