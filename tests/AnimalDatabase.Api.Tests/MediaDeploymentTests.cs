namespace AnimalDatabase.Api.Tests;

public class MediaDeploymentTests
{
    [Fact]
    public void Compose_and_caddy_share_persistent_objects_and_reserve_the_media_path()
    {
        var root = FindRepositoryRoot();
        var compose = File.ReadAllText(Path.Combine(root, "deploy", "docker-compose.yml"));
        var caddy = File.ReadAllText(Path.Combine(root, "deploy", "Caddyfile"));
        var example = File.ReadAllText(Path.Combine(root, "deploy", ".env.example"));
        var dockerfile = File.ReadAllText(Path.Combine(root, "deploy", "Dockerfile"));

        Assert.Equal(2, CountOccurrences(compose, "${MEDIA_HOST_PATH:-media_data}"));
        Assert.Contains("media_tmp:/tmp/animaldatabase-media", compose);
        Assert.Contains("Media__WorkerEnabled: \"true\"", compose);
        Assert.Contains("MALLOC_ARENA_MAX: \"2\"", compose);
        Assert.Contains("media_data:", compose);
        Assert.Contains("handle_path /media/*", caddy);
        Assert.Contains("root * /srv/media", caddy);
        Assert.Contains("file_server", caddy);
        Assert.Contains("public, max-age=31536000, immutable", caddy);
        Assert.Contains("reverse_proxy api:8080", caddy);
        Assert.Contains("MEDIA_PROVIDER=Local", example);
        Assert.Contains("MEDIA_PUBLIC_BASE_URL=/media/", example);
        Assert.Contains("# MEDIA_HOST_PATH=", example);
        Assert.Contains("MEDIA_S3_ENDPOINT=", example);
        Assert.Contains("MEDIA_S3_BUCKET=", example);
        Assert.Contains("MEDIA_S3_ACCESS_KEY=", example);
        Assert.Contains("MEDIA_S3_SECRET_KEY=", example);
        Assert.Contains("/app/media", dockerfile);
        Assert.Contains("/tmp/animaldatabase-media", dockerfile);
    }

    [Fact]
    public void Deployment_readme_documents_manual_migration_admin_calls_and_storage_moves()
    {
        var root = FindRepositoryRoot();
        var readme = File.ReadAllText(Path.Combine(root, "deploy", "README.md"));

        Assert.Contains("Database/image_media.sql", readme);
        Assert.Contains("Leo's explicit approval", readme);
        Assert.Contains("Self-hosted photos", readme);
        Assert.Contains("/api/admin/media", readme);
        Assert.Contains("/api/admin/media/retry-failed", readme);
        Assert.Contains("Moving storage later", readme);
        Assert.Contains("MEDIA_HOST_PATH", readme);
        Assert.Contains("MEDIA_PROVIDER=S3", readme);
    }

    private static int CountOccurrences(string value, string search)
    {
        var count = 0;
        var index = 0;
        while ((index = value.IndexOf(search, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += search.Length;
        }

        return count;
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