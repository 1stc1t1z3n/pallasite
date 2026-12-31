using System.Text.Json;
using AwesomeAssertions;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

/// <summary>What ships must not turn on what is not ready: the market stays off until its guide's list is done and the owner decides</summary>
public sealed class ShippedConfigurationTests
{
    [Fact]
    public void TheMarket_IsOffByDefault_AndInEveryShippedConfiguration()
    {
        new MarketOptions().Enabled.Should().BeFalse();

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Executables"))) dir = dir.Parent;
        dir.Should().NotBeNull("the sources are above the test");
        var files = Directory.GetFiles(Path.Combine(dir!.FullName, "Executables"), "appsettings*.json", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .ToList();
        files.Should().NotBeEmpty();
        foreach (var file in files) MarketOn(JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }).RootElement)
            .Should().BeFalse($"{file} turns the market on");
    }

    private static bool MarketOn(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object) return false;
        foreach (var p in e.EnumerateObject())
        {
            if (p.NameEquals("Market") && p.Value.ValueKind == JsonValueKind.Object && p.Value.TryGetProperty("Enabled", out var on) && on.ValueKind == JsonValueKind.True) return true;
            if (MarketOn(p.Value)) return true;
        }

        return false;
    }
}
