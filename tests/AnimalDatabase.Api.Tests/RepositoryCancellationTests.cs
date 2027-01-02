using System.Text.RegularExpressions;

namespace AnimalDatabase.Api.Tests;

public sealed class RepositoryCancellationTests
{
    [Theory]
    [InlineData("AnimalRepository.cs")]
    [InlineData("ExtinctAnimalRepository.cs")]
    [InlineData("SearchRepository.cs")]
    [InlineData("StatsRepository.cs")]
    public void Dapper_commands_use_cancellation_aware_command_definitions(string fileName)
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), "Data", fileName));
        var dapperCalls = Regex.Matches(source,
            @"connection\.(?:Query|Execute)\w*Async(?:<[^>]+>)?\s*\(").Count;
        var directCommandCalls = Regex.Matches(source,
            @"connection\.(?:Query|Execute)\w*Async(?:<[^>]+>)?\s*\(\s*new\s+CommandDefinition\s*\(").Count;
        var helperCommandCalls = Regex.Matches(source,
            @"connection\.(?:Query|Execute)\w*Async(?:<[^>]+>)?\s*\(\s*Command\s*\(").Count;
        var commandDefinitions = Regex.Matches(source, @"new\s+CommandDefinition\s*\(").Count;
        var tokenizedCommands = Regex.Matches(source,
            @"new\s+CommandDefinition\s*\((?:(?!new\s+CommandDefinition)[\s\S])*?cancellationToken:\s*cancellationToken").Count;
        var cancellationAwareCommandHelper = Regex.IsMatch(source,
            @"private\s+static\s+CommandDefinition\s+Command\s*\(string sql,\s*CancellationToken cancellationToken,[\s\S]*?cancellationToken:\s*cancellationToken\s*\)");

        Assert.True(dapperCalls > 0);
        Assert.Equal(dapperCalls, directCommandCalls + helperCommandCalls);
        Assert.Equal(directCommandCalls, commandDefinitions);
        Assert.Equal(commandDefinitions, tokenizedCommands);
        Assert.Equal(helperCommandCalls > 0, cancellationAwareCommandHelper);
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AnimalDatabase.Api.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("Repository root not found.");
    }
}