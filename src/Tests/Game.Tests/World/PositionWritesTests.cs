using System.Text.RegularExpressions;
using AwesomeAssertions;

namespace Game.Tests;

/// <summary>
/// The guard of PR 194: a position the server writes for a player must start the movement check again (<c>PlayerEntity.PlaceAt</c>). Writing
/// <c>PositionX/Y</c> by hand anywhere else leaves the check at the old place, and the first step the client walks is refused and put back.
/// The files that may write it: the entities themselves (their own movement, <c>PlaceAt</c>, a push) and the map that puts a monster
/// </summary>
public sealed partial class PositionWritesTests
{
    private static readonly string[] Allowed = ["Entity.cs", "MonsterEntity.cs", "PlayerEntity.cs", "Map.cs"];

    // a statement (ending in ;), not a field of an object initializer
    [GeneratedRegex(@"(?<![\w])(?:[\w.]+\.)?Position[XY]\s*=\s*[^=;{}]+;")]
    private static partial Regex Write();

    [Fact]
    public void NoFileOutsideTheEntitiesAndTheMap_WritesAPosition()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Libraries", "Game.Server"))) dir = dir.Parent;
        dir.Should().NotBeNull("the sources are found from the test folder");

        var offenders = Directory.EnumerateFiles(Path.Combine(dir!.FullName, "Libraries", "Game.Server"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !Allowed.Contains(Path.GetFileName(f)) && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => Write().IsMatch(File.ReadAllText(f)))
            .Select(Path.GetFileName)
            .ToList();

        offenders.Should().BeEmpty("a position of a player is written through PlayerEntity.PlaceAt; a monster's, in the entities and the map");
    }
}
