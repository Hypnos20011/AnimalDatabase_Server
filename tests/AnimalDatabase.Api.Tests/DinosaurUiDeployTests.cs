namespace AnimalDatabase.Api.Tests;

public class DinosaurUiDeployTests
{
    [Fact]
    public void Image_build_and_redeploy_include_the_dinosaur_ui()
    {
        var root = FindRepositoryRoot();
        var dockerfile = File.ReadAllText(Path.Combine(root, "deploy", "Dockerfile"));
        var compose = File.ReadAllText(Path.Combine(root, "deploy", "docker-compose.yml"));
        var example = File.ReadAllText(Path.Combine(root, "deploy", ".env.example"));
        var redeploy = File.ReadAllText(Path.Combine(root, "deploy", "redeploy.ps1"));
        var caddy = File.ReadAllText(Path.Combine(root, "deploy", "Caddyfile"));

        Assert.Contains("AS dino", dockerfile);
        Assert.Contains("COPY --from=dino-src package.json package-lock.json ./", dockerfile);
        Assert.Contains("npx ng build --configuration production --base-href /dinosaurs/", dockerfile);
        Assert.Contains("dist/AnimalDatabaseDinosaur/browser ./wwwroot/dinosaurs", dockerfile);
        Assert.Contains("dist/AnimalDatabaseProject/browser ./wwwroot", dockerfile);
        Assert.Contains("dino-src: ${DINO_SOURCE:-../../AnimalDatabaseDinosaurSection}", compose);
        Assert.Contains("ui-src: ${UI_SOURCE:-../../AnimalDatabase_UI}", compose);
        Assert.Contains("DINO_SOURCE=../../AnimalDatabaseDinosaurSection", example);
        Assert.Contains("[string]$DinoRepo = 'D:\\AnimalDatabaseDinosaurSection'", redeploy);
        Assert.Contains("Dinosaur UI folder was not found: $DinoRepo", redeploy);
        Assert.Contains("dino.tar.gz", redeploy);
        Assert.Contains("AnimalDatabaseDinosaurSection", redeploy);
        Assert.Contains("check_url /dinosaurs", redeploy);
        Assert.Contains("script-src 'self'", caddy);
        Assert.Contains("connect-src 'self'", caddy);
        Assert.Contains("reverse_proxy api:8080", caddy);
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
