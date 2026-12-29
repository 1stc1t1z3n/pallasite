using AwesomeAssertions;
using Microsoft.Extensions.Options;
using Pallasite.Game;
using Pallasite.Game.Dungeons;
using Pallasite.Game.Extensions;

namespace Game.Tests;

/// <summary>P8: the time to come back of each dungeon (<c>absentSeconds</c>)</summary>
public sealed partial class DungeonPhaseTests
{
    [Theory]
    [InlineData(29, false)]
    [InlineData(30, true)]
    [InlineData(1800, true)]
    [InlineData(1801, false)]
    public void TheTimeToComeBack_IsThirtyToThirtyMinutes(int seconds, bool read)
    {
        var parse = () => DungeonFile.Parse("cave.json", File($"\"absentSeconds\": {seconds}, " + LongFight));

        if (read) parse().AbsentSeconds.Should().Be(seconds);
        else parse.Should().Throw<FatalLoadException>().WithMessage("*cave.json*absentSeconds is 30 to 1800*");
    }

    [Theory]
    [InlineData("", 180)] // the server's
    [InlineData("\"absentSeconds\": 600, ", 600)]
    [InlineData("\"absentSeconds\": 30, ", 30)]
    public void APlaceOfWhoIsAway_LastsAsLongAsItsDungeonSays(string field, int seconds)
    {
        var (_, copy) = Make(File(field + LongFight));
        var away = Player(copy);
        away.LeftTheGame = true;
        _tick.Tick(1_100); // seen to be away

        _tick.Tick((seconds - 5) * 1000);
        _tick.World.PlaceOf(away.Player.Id).Should().NotBeNull();
        _tick.Tick(7_000);
        _tick.World.PlaceOf(away.Player.Id).Should().BeNull();
    }

    [Fact]
    public void APrizeWaits_AsLongAsThePlaceOfItsDungeon()
    {
        var (manager, _, _, away) = WonWithAnAbsent("\"absentSeconds\": 600, ");

        _tick.Tick(590_000, ctx => manager.Update(ctx));
        manager.OwedCharacters.Should().Contain(away.Player.Id);
        _tick.Tick(20_000, ctx => manager.Update(ctx));
        manager.OwedCharacters.Should().NotContain(away.Player.Id);
    }

    [Fact]
    public void APrizeNeverWaitsMoreThanThirtyMinutes_WhateverTheServersTime()
    {
        _tick.Get<IOptions<GameOptions>>().Value.Dungeons.AbsentSeconds = 86_400;
        var (manager, _, _, away) = WonWithAnAbsent();

        _tick.Tick(1_790_000, ctx => manager.Update(ctx));
        manager.OwedCharacters.Should().Contain(away.Player.Id);
        _tick.Tick(20_000, ctx => manager.Update(ctx));
        manager.OwedCharacters.Should().NotContain(away.Player.Id);
    }

    [Fact]
    public void TheTimeOfNobodyActing_StandsStillWhileNobodyIsInTheCopy()
    {
        var (run, copy) = Make(File("\"absentSeconds\": 1800, " + LongFight), noAct: TimeSpan.FromSeconds(600));
        var alone = Player(copy);
        Step(run);
        Step(run, 400_000).Should().BeFalse();
        copy.DespawnEntity(alone); // lost the connection: the place holds the copy open for him
        _tick.Tick();

        Step(run, 900_000).Should().BeFalse();
        Player(copy); // in again
        Step(run, 150_000).Should().BeFalse("550 s counted");
        Step(run, 60_000).Should().BeTrue("the 400 s before he left still count");
        copy.Closing.Should().BeTrue();
    }
}
