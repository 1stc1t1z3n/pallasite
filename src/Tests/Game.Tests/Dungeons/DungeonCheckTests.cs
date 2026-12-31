using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.Game.Content;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;
using Xunit;

namespace Game.Tests;

/// <summary>The check of dungeon files: every fault with its pointer, one dungeon off at a time, enabled false, the limits and --check-dungeons</summary>
public sealed class DungeonCheckTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("dungeons").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static string Dungeon(string id = "cave", uint guard = 9000, string extra = "") => $$"""
        { "id": "{{id}}", "map": "test_map", "name": { "pt": "A Gruta", "en": "The Grotto" }, {{extra}}
          "entry": { "npc": {{guard}}, "minLevel": 5, "maxLevel": 50, "minPlayers": 1, "maxPlayers": 4, "x": 500, "y": 500 },
          "exit": { "map": "test_map", "x": 600, "y": 600 }, "timeLimitSeconds": 600 }
        """;

    private static (string, byte[]) F(string name, string json) => (name, System.Text.Encoding.UTF8.GetBytes(json));

    [Fact]
    public void AStartIsNoCheck_AndLeavesAFaultySettingsFileToTheServer()
    {
        var settings = Path.Combine(_dir, "appsettings.json");
        File.WriteAllText(settings, "{ not json");

        ContentCommands.TryRun(["--settings", settings], TextWriter.Null, TextWriter.Null).Should().BeNull();
    }

    [Fact]
    public void ADungeonWithoutAName_IsKept_WarnsAndIsReadAsItsIdMadeReadable_NeverTheRawId()
    {
        var report = new ContentReport();

        var good = DungeonCheck.Run([F("a.json", Dungeon("monkeys_easy", 9000).Replace("\"name\": { \"pt\": \"A Gruta\", \"en\": \"The Grotto\" },", ""))], new DungeonLimits(), report);

        good.Should().ContainSingle();
        report.Faults.Should().ContainSingle(f => f.Severity == ContentFault.Warning && f.Pointer == "/name");
        good[0].File.NameIn(Language.En).Should().Be("Monkeys easy").And.NotContain("_");
        good[0].File.NameIn(Language.Pt).Should().Be("Monkeys easy");
    }

    [Fact]
    public void EveryFaultOfAFile_IsReported_WithItsPointer_NotOnlyTheFirst()
    {
        var report = new ContentReport();
        var bad = Dungeon(extra: "\"deaths\": 99, \"experiencePercent\": 0, \"colour\": 1,").Replace("\"minPlayers\": 1", "\"minPlayers\": 9");
        DungeonCheck.Run([F("cave.json", bad)], new DungeonLimits(), report).Should().BeEmpty();
        report.Faults.Select(f => (f.Pointer, f.Code)).Should().Contain([("/colour", ContentCodes.UnknownField), ("/deaths", ContentCodes.BadValue), ("/experiencePercent", ContentCodes.BadValue), ("/entry", ContentCodes.BadValue)]);
        report.ExitCode.Should().Be(1);
    }

    [Fact]
    public void AFaultOfOneFile_LeavesItOut_AndTheOthersAreCheckedAll_SoTheReportHasEveryFault()
    {
        var report = new ContentReport();
        var good = DungeonCheck.Run([F("a.json", Dungeon("a", 9001)), F("b.json", "{ not json"), F("c.json", Dungeon("c", 9003))], new DungeonLimits(), report);
        good.Select(g => g.File.Id).Should().Equal("a", "c");
        report.Faults.Should().ContainSingle(f => f.File == "b.json" && f.Code == ContentCodes.InvalidJson);
    }

    [Fact]
    public void EnabledFalse_IsKept_InSilence_AndCheckedInFull()
    {
        var report = new ContentReport();
        DungeonCheck.Run([F("a.json", Dungeon(extra: "\"enabled\": false,"))], new DungeonLimits(), report).Should().ContainSingle(g => !g.File.Enabled);
        report.Faults.Should().BeEmpty();

        var broken = new ContentReport();
        DungeonCheck.Run([F("a.json", Dungeon(extra: "\"enabled\": false, \"deaths\": 99,"))], new DungeonLimits(), broken).Should().BeEmpty("a file that is off is right as well");
        broken.Faults.Should().ContainSingle(f => f.Pointer == "/deaths");
    }

    [Fact]
    public void TheSealsOfTheHorses_AreNeverGiven_WhateverTheOptionHolds()
    {
        var json = Dungeon(extra: "\"prize\": { \"perDay\": 1, \"items\": [ { \"item\": 50052 } ] }, \"phases\": [ { \"at\": { \"x\": 1, \"y\": 1 }, \"spawn\": [ { \"monster\": 42, \"x\": 1, \"y\": 1 } ], \"until\": { \"killed\": \"all\" } } ],");
        var report = new ContentReport();
        DungeonCheck.Run([F("a.json", json)], new DungeonLimits(), report);
        report.Faults.Should().Contain(f => f.Code == ContentCodes.OverLimit && f.Pointer.EndsWith("/item", StringComparison.Ordinal));
    }

    [Fact]
    public void ASecondFileWithTheIdOrTheGuardOfAnother_IsTheOneLeftOut_AndTheFaultNamesBoth()
    {
        var report = new ContentReport();
        var good = DungeonCheck.Run([F("a.json", Dungeon("cave", 9000)), F("b.json", Dungeon("cave", 9001)), F("c.json", Dungeon("other", 9000))], new DungeonLimits(), report);
        good.Select(g => g.Name).Should().Equal("a.json");
        report.Faults.Should().Contain(f => f.File == "b.json" && f.Message.Contains("a.json")).And.Contain(f => f.File == "c.json" && f.Message.Contains("a.json"));
    }

    [Fact]
    public void APrizeOverALimit_IsAnError_AndARaisedLimitLetsItThrough()
    {
        var json = Dungeon(extra: "\"prize\": { \"perDay\": 1, \"yang\": 500000, \"items\": [ { \"item\": 10, \"count\": 5 }, { \"item\": 11 } ] }, \"phases\": [ { \"at\": { \"x\": 1, \"y\": 1 }, \"spawn\": [ { \"monster\": 42, \"x\": 1, \"y\": 1 } ], \"until\": { \"killed\": \"all\" } } ],");
        var report = new ContentReport();
        DungeonCheck.Run([F("a.json", json)], new DungeonLimits { MaxItemCount = 4, ItemsNeverGiven = [11u] }, report).Should().BeEmpty();
        report.Faults.Where(f => f.Code == ContentCodes.OverLimit).Select(f => f.Pointer).Should().BeEquivalentTo("/prize/yang", "/prize/items/0/count", "/prize/items/1/item");

        var ok = new ContentReport();
        DungeonCheck.Run([F("a.json", json)], new DungeonLimits { MaxYang = 500_000 }, ok).Should().ContainSingle();
        ok.Faults.Should().BeEmpty();
    }

    [Fact]
    public void TheCheckCommand_PrintsTheFaultsAsJson_AndExitsOneOnAnError_AndZeroWhenAllIsWell()
    {
        File.WriteAllText(Path.Combine(_dir, "a.json"), Dungeon("a", 9001));
        using var all = new StringWriter();
        ContentCommands.TryRun(["--check-dungeons", _dir], all).Should().Be(0);
        all.ToString().Trim().Should().Be("[]");

        File.WriteAllText(Path.Combine(_dir, "b.json"), Dungeon("b", 9002, "\"colour\": 1,"));
        using var bad = new StringWriter();
        ContentCommands.TryRun(["--check-dungeons", Path.Combine(_dir, "b.json")], bad).Should().Be(1);
        bad.ToString().Should().Contain("\"code\": \"unknown_field\"").And.Contain("\"pointer\": \"/colour\"").And.Contain("\"severity\": \"error\"");
        ContentCommands.TryRun(["--other"]).Should().BeNull();
    }

    [Fact]
    public void TheCheckCommand_TakesTheLimitsOfTheRealmsSettings_AndSaysWhichOnesItUsed_AndExitsOneOnABadSettingsFile()
    {
        var prize = Dungeon("a", 9001, "\"prize\": { \"perDay\": 1, \"yang\": 500000 }, \"phases\": [ { \"at\": { \"x\": 1, \"y\": 1 }, \"spawn\": [ { \"monster\": 42, \"x\": 1, \"y\": 1 } ], \"until\": { \"killed\": \"all\" } } ],");
        var file = Path.Combine(_dir, "a.json");
        File.WriteAllText(file, prize);
        var settings = Path.Combine(_dir, "settings.json");

        File.WriteAllText(settings, "{ \"Game\": { \"Dungeons\": { \"Limits\": { \"MaxYang\": 100 } } } }");
        using var over = new StringWriter();
        using var overInfo = new StringWriter();
        using var quiet = new StringWriter();
        ContentCommands.TryRun(["--check-dungeons", file, "--settings", settings], over, overInfo).Should().Be(1, "500000 is over the realm's 100");
        overInfo.ToString().Should().Contain(settings).And.Contain("\"MaxYang\":100");

        File.WriteAllText(settings, "{ \"Game\": { \"Dungeons\": { \"Limits\": { \"MaxYang\": 600000 } } } }");
        using var raised = new StringWriter();
        ContentCommands.TryRun(["--check-dungeons", file, "--settings", settings], raised, quiet).Should().Be(0, "a raised limit lets the prize through");

        File.WriteAllText(settings, "{ not json");
        using var broken = new StringWriter();
        ContentCommands.TryRun(["--check-dungeons", file, "--settings", settings], broken, quiet).Should().Be(1);
        ContentCommands.TryRun(["--check-dungeons", file, "--settings", Path.Combine(_dir, "none.json")], quiet, quiet).Should().Be(1, "a settings file that is not there");
    }

    [Fact]
    public async Task TheLoader_StopsTheStart_ForABrokenFile_WithItsFault()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "dungeons")).FullName;
        await File.WriteAllTextAsync(Path.Combine(folder, "a.json"), Dungeon("a", 9001), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Path.Combine(folder, "b.json"), Dungeon("b", 9002, "\"colour\": 1,"), TestContext.Current.CancellationToken);
        using var files = new PhysicalFileProvider(_dir);
        var manager = new DungeonManager(NullLogger<DungeonManager>.Instance, files, null!, Options.Create(new GameOptions()), null!);
        var act = async () => await manager.LoadAsync(TestContext.Current.CancellationToken);
        (await act.Should().ThrowAsync<Pallasite.Game.FatalLoadException>()).Which.Message.Should().Contain("b.json /colour").And.NotContain("a.json");
    }
}
