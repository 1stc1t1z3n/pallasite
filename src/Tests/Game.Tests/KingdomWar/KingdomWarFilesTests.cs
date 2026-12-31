using System.Text.Json.Nodes;
using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pallasite.Game;
using Pallasite.API;
using Pallasite.Game.Extensions;
using Pallasite.Game.KingdomWar;
using Xunit;

namespace Game.Tests;

/// <summary>What <c>kingdom-war.json</c> and the settings refuse by themselves; what takes a realm is in the E2E tests. The numbers are made up</summary>
public class KingdomWarFilesTests
{
    private const string Ground = """
        { "map": "a", "entry": { "x": 1, "y": 1 }, "monsters": [ { "monster": 7, "x": 2, "y": 2, "count": 3 } ],
          "boss": { "monster": 8, "x": 3, "y": 3 }, "seal": { "npc": 9, "x": 4, "y": 4 } }
        """;

    private const string Good = $$"""
        { "npc": 5, "keyItem": 6,
          "access": { "shinsoo": {{Ground}}, "chunjo": {{Ground}}, "jinno": {{Ground}} },
          "holyLand": { "map": "b", "start": { "shinsoo": { "x": 1, "y": 1 }, "chunjo": { "x": 2, "y": 2 }, "jinno": { "x": 3, "y": 3 } },
            "monsters": [ { "monster": 7, "x": 2, "y": 2 } ], "respawnSeconds": 90, "boss": { "monster": 8, "x": 3, "y": 3 } } }
        """;

    [Fact]
    public void AWholeFile_IsRead()
    {
        KingdomWarFile.TryParse(Good, out var file, out var error).Should().BeTrue(error);
        file!.Access!.Jinno!.Monsters![0]!.Count.Should().Be(3);
        file.HolyLand!.Monsters![0]!.Count.Should().Be(1, "left out");
    }

    /// <summary>Puts <paramref name="value"/> (JSON; null takes the field out) at a path of the good file</summary>
    private static string With(string path, string? value)
    {
        var root = JsonNode.Parse(Good)!;
        ArgumentNullException.ThrowIfNull(path);
        var parts = path.Split('.');
        var at = root;
        foreach (var part in parts[..^1]) at = int.TryParse(part, out var i) ? at![i] : at![part];
        if (value is null) at!.AsObject().Remove(parts[^1]);
        else at![parts[^1]] = JsonNode.Parse(value);
        return root.ToJsonString();
    }

    [Theory]
    [InlineData("npc", null, "npc")]
    [InlineData("keyItem", null, "keyItem")]
    [InlineData("access", null, "access.shinsoo is missing")]
    [InlineData("access.shinsoo", null, "access.shinsoo is missing")]
    [InlineData("access.chunjo", null, "access.chunjo is missing")]
    [InlineData("access.jinno", null, "access.jinno is missing")]
    [InlineData("access.jinno.map", "\" \"", "access.jinno.map")]
    [InlineData("access.shinsoo.entry", null, "access.shinsoo.entry is missing")]
    [InlineData("access.shinsoo.entry.x", "-1", "access.shinsoo.entry: x and y")]
    [InlineData("access.shinsoo.entry.x", null, "access.shinsoo.entry: x and y")]
    [InlineData("access.shinsoo.entry.y", null, "access.shinsoo.entry: x and y")]
    [InlineData("access.shinsoo.monsters.0.y", null, "monsters[0]: x and y")]
    [InlineData("access.shinsoo.seal.x", null, "access.shinsoo.seal: x and y")]
    [InlineData("holyLand.boss.y", null, "holyLand.boss: x and y")]
    [InlineData("access.shinsoo.entry.y", "100001", "access.shinsoo.entry: x and y")]
    [InlineData("access.shinsoo.monsters", "[]", "access.shinsoo.monsters has no monster")]
    [InlineData("access.shinsoo.monsters", "[null]", "monsters[0].monster is missing")]
    [InlineData("access.shinsoo.monsters.0.monster", "0", "monsters[0].monster is missing")]
    [InlineData("access.shinsoo.monsters.0.count", "0", "monsters[0].count")]
    [InlineData("access.shinsoo.monsters.0.count", "1001", "monsters[0].count")]
    [InlineData("access.shinsoo.monsters", """[ { "monster": 7, "x": 1, "y": 1, "count": 600 }, { "monster": 7, "x": 1, "y": 1, "count": 401 } ]""", "more than 1000")]
    [InlineData("access.shinsoo.boss", null, "access.shinsoo.boss.monster is missing")]
    [InlineData("access.shinsoo.boss.count", "2", "access.shinsoo.boss is one monster")]
    [InlineData("access.shinsoo.boss.x", "-1", "access.shinsoo.boss: x and y")]
    [InlineData("access.shinsoo.seal", null, "access.shinsoo.seal.npc")]
    [InlineData("access.shinsoo.seal.npc", "0", "access.shinsoo.seal.npc")]
    [InlineData("access.shinsoo.seal.x", "-1", "access.shinsoo.seal: x and y")]
    [InlineData("holyLand", null, "holyLand is missing")]
    [InlineData("holyLand.map", null, "holyLand.map")]
    [InlineData("holyLand.start", null, "holyLand.start.shinsoo is missing")]
    [InlineData("holyLand.start.shinsoo", null, "holyLand.start.shinsoo is missing")]
    [InlineData("holyLand.start.chunjo", null, "holyLand.start.chunjo is missing")]
    [InlineData("holyLand.start.jinno", null, "holyLand.start.jinno is missing")]
    [InlineData("holyLand.monsters", "[]", "holyLand.monsters has no monster")]
    [InlineData("holyLand.respawnSeconds", null, "respawnSeconds")]
    [InlineData("holyLand.respawnSeconds", "3601", "respawnSeconds")]
    [InlineData("holyLand.boss", null, "holyLand.boss.monster is missing")]
    [InlineData("holyLand.boss.count", "2", "holyLand.boss is one monster")]
    [InlineData("holyLand.extra", "1", "extra")]
    public void AWrongFile_SaysWhy(string path, string? value, string why)
    {
        ArgumentNullException.ThrowIfNull(path);
        KingdomWarFile.TryParse(With(path, value), out _, out var error).Should().BeFalse();
        error.Should().Contain(why);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("null")]
    public void WhatIsNoFile_IsRefused(string text)
    {
        KingdomWarFile.TryParse(text, out _, out var error).Should().BeFalse();
        error.Should().NotBeEmpty();
    }

    [Fact]
    public void TheDefaultsHold_AndOffNothingIsAsked()
    {
        new KingdomWarOptions().Enabled.Should().BeFalse();
        new KingdomWarOptions { Enabled = true }.IsValid.Should().BeTrue();
        new KingdomWarOptions { Places = 0 }.IsValid.Should().BeTrue("it is off");
    }

    [Theory]
    [InlineData(nameof(KingdomWarOptions.MinLevel), 0)]
    [InlineData(nameof(KingdomWarOptions.MinLevel), 100)] // above MaxLevel
    [InlineData(nameof(KingdomWarOptions.MaxLevel), 256)]
    [InlineData(nameof(KingdomWarOptions.Places), 0)]
    [InlineData(nameof(KingdomWarOptions.Places), 301)]
    [InlineData(nameof(KingdomWarOptions.RoundPoints), 10_001)]
    [InlineData(nameof(KingdomWarOptions.Falls), 21)]
    [InlineData(nameof(KingdomWarOptions.ExpBonus), 201)]
    [InlineData(nameof(KingdomWarOptions.GateSeconds), -1)]
    [InlineData(nameof(KingdomWarOptions.RoundPoints), 0)]
    [InlineData(nameof(KingdomWarOptions.MonsterPoints), -1)]
    [InlineData(nameof(KingdomWarOptions.SameVictimSeconds), 0)]
    [InlineData(nameof(KingdomWarOptions.AccessMinutes), 0)]
    [InlineData(nameof(KingdomWarOptions.RoundOneMinutes), 0)]
    [InlineData(nameof(KingdomWarOptions.RoundTwoMinutes), 241)]
    [InlineData(nameof(KingdomWarOptions.BossMinutes), 0)]
    [InlineData(nameof(KingdomWarOptions.Falls), 0)]
    [InlineData(nameof(KingdomWarOptions.ProtectSeconds), 61)]
    [InlineData(nameof(KingdomWarOptions.ExpBonus), -1)]
    [InlineData(nameof(KingdomWarOptions.DropBonus), 201)]
    [InlineData(nameof(KingdomWarOptions.BonusHours), 0)]
    public void ASettingOutOfRange_IsRefused(string name, int value)
    {
        var options = new KingdomWarOptions { Enabled = true };
        typeof(KingdomWarOptions).GetProperty(name)!.SetValue(options, value);
        options.IsValid.Should().BeFalse();
    }

    [Theory]
    [InlineData(null, "there is no kingdom-war.json")]
    [InlineData("not json", "kingdom-war.json: ")]
    [InlineData("too long", "larger than")]
    public async Task OnWithNoFileOrAWrongOne_TheStartStopsAsync(string? content, string why)
    {
        var folder = Directory.CreateTempSubdirectory("kingdom-war").FullName;
        if (content == "too long") content = new string(' ', (1 << 20) + 1);
        if (content is not null) await File.WriteAllTextAsync(Path.Combine(folder, "kingdom-war.json"), content, TestContext.Current.CancellationToken);
        using var files = new PhysicalFileProvider(folder);
        var options = new GameOptions { KingdomWar = new() { Enabled = true } };

        var load = () => new KingdomWarService(NullLogger<KingdomWarService>.Instance, Options.Create(options), files, null!).LoadAsync(TestContext.Current.CancellationToken);

        (await load.Should().ThrowAsync<FatalLoadException>()).WithMessage($"*{why}*");
    }

    [Theory]
    [InlineData(-1, 2, 3)]
    [InlineData(1, 1001, 3)]
    [InlineData(1, 2, -1)]
    public void PointsOutOfRange_AreRefused(int from30, int from40, int from50) =>
        new KingdomWarOptions { Enabled = true, Points = new() { From30 = from30, From40 = from40, From50 = from50 } }.IsValid.Should().BeFalse();
}
