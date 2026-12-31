using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Game.Types.Players;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.GuildWars;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>WM-7: the flag war (docs/design/guilds/guild-war-maps.md, section 8)</summary>
public sealed partial class GuildWarMapTests
{
    private const uint FlagAffect = 222;

    private PlayerEntity Who(string name) => (PlayerEntity)Server.Player(name);

    private static (int X, int Y) Middle(War war) => ((int)war.Copy!.Position.X + 12000, (int)war.Copy.Position.Y + 10000);

    private async Task<(HeadlessClient Ana, HeadlessClient Cris, War War)> FlagsUpAsync(string tag, CancellationToken ct)
    {
        var (ana, cris, war) = await FightAsync($"{tag}1", $"{tag}2", $"{tag}A", $"{tag}B", ct, type: War.FlagType);
        await Server.WaitOnTheTickAsync(() => war.Flags is [{ Npc: not null }, { Npc: not null }], "both flags stand", ct);
        return (ana, cris, war);
    }

    private Task PutAsync(string name, (int X, int Y) at) => Server.OnTheTickAsync(() => Who(name).PlaceAt(at.X, at.Y));

    private Task CarriesAsync(string name, ulong effect, CancellationToken ct) =>
        Server.WaitOnTheTickAsync(() => Who(name).CarriedFlagEffect == effect, $"{name} carries {effect:X}", ct);

    /// <summary>Nothing of a carrier is on him. On the tick</summary>
    private void CarriesNothing(string name)
    {
        var player = Who(name);
        (player.CarriesWarFlag, player.InWarFight, player.AffectSecondsLeft(FlagAffect, EApplyType.MOV_SPEED), player.MovementSpeed).Should()
            .Be((false, false, (int?)null, (byte)100));
        (player.AffectFlags & (GuildWarFlags.EffectOfA | GuildWarFlags.EffectOfB)).Should().Be(0);
    }

    [Fact]
    public async Task FlagsAreTakenDroppedBroughtHomeAndCountedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FlagsUpAsync("Flag", ct);
        await using var _ = ana;
        await using var __ = cris;
        var (a, b) = (war.Flags![0], war.Flags[1]);
        await Server.OnTheTickAsync(() =>
        {
            var corner = war.Copy!.Position;
            a.Home.Should().Be(((int)corner.X + 6800, (int)corner.Y + 6900));
            b.Home.Should().Be(((int)corner.X + 17100, (int)corner.Y + 18200));
            (a.Vnum, b.Vnum).Should().Be((20035u, 20036u));
            (a.Npc!.PositionX, a.Npc.PositionY).Should().Be(a.Home);
            war.Bases.Should().HaveCount(2).And.OnlyContain(x => x != null && x.Proto.Id == 20038);
        });

        // taken by walking there: the effect, the affect and the held speed, told to him
        var foot = 0.0;
        await Server.OnTheTickAsync(() => foot = Who("Flag1").FootSpeed);
        await PutAsync("Flag1", b.Home);
        await CarriesAsync("Flag1", GuildWarFlags.EffectOfB, ct);
        await ana.WaitForAsync<CharacterUpdate>(u => u.Affects == GuildWarFlags.EffectOfB && u.MoveSpeed == 50, Timeout, ct);
        await HearsAsync(cris, Texts.War.FlagTaken.Format(Language.Pt, "Flag1", "FlagB"), ct);
        await Server.OnTheTickAsync(() =>
        {
            var carrier = Who("Flag1");
            b.Npc.Should().BeNull();
            (carrier.InWarFight, carrier.MovementSpeed).Should().Be((true, (byte)50));
            carrier.FootSpeed.Should().BeLessThan(foot * 0.75); // the movement check reads it
            carrier.AffectsToSave().Should().NotContain(x => x.Type == FlagAffect);
            carrier.AddAffect(9999, EApplyType.MOV_SPEED, 80, 0, 60, 0); // whatever he drinks
            carrier.MovementSpeed.Should().Be(50);
            carrier.RemoveAffect(9999, EApplyType.MOV_SPEED);
        });

        // both sides carry at once; bringing the enemy's home counts though his own is away, and both flags go back
        await PutAsync("Flag2", a.Home);
        await CarriesAsync("Flag2", GuildWarFlags.EffectOfA, ct);
        await Server.OnTheTickAsync(() => Who("Flag1").CarriedFlagEffect.Should().Be(GuildWarFlags.EffectOfB));
        await PutAsync("Flag2", Middle(war));
        await PutAsync("Flag1", a.Home);
        await HearsAsync(cris, Texts.War.FlagScored.Format(Language.Pt, ["Flag1", "FlagA", 1, 0]), ct);
        await Server.OnTheTickAsync(() =>
        {
            (war.ScoreA, war.ScoreB).Should().Be((1, 0));
            CarriesNothing("Flag1");
            CarriesNothing("Flag2");
            (a.Npc, b.Npc, a.Resting, b.Resting).Should().Be((null, null, true, true));
        });
        await PutAsync("Flag1", Middle(war));
        await Task.Delay(TimeSpan.FromSeconds(5), ct);
        await Server.OnTheTickAsync(() => (a.Npc, b.Npc).Should().Be((null, null))); // not before its time
        await Server.WaitOnTheTickAsync(() => a.Npc is not null && b.Npc is not null, "both flags back after 10 s", ct);

        // a death: the flag stays where he fell, no point for the kill; his own side takes it from there and brings it back for nothing
        await PutAsync("Flag2", a.Home);
        await CarriesAsync("Flag2", GuildWarFlags.EffectOfA, ct);
        var fell = Middle(war);
        await PutAsync("Flag2", fell);
        await KillAsync(ana, "Flag1", "Flag2", ct);
        await CarriesAsync("Flag1", GuildWarFlags.EffectOfA, ct);
        await Server.OnTheTickAsync(() =>
        {
            CarriesNothing("Flag2");
            Who("Flag2").Dead.Should().BeTrue();
            Who("Flag2").CopyPlace!.Restart!.Value.HereWait.Should().Be(TimeSpan.FromSeconds(2));
            (war.ScoreA, war.ScoreB).Should().Be((1, 0));
        });
        await PutAsync("Flag1", a.Home);
        await Server.WaitOnTheTickAsync(() => !Who("Flag1").CarriesWarFlag && a.At == a.Home && a.Npc is not null, "his own is home", ct);
        await Server.OnTheTickAsync(() => war.ScoreA.Should().Be(1));
    }

    /// <summary>Everyone runs 450 units a second</summary>
    private sealed class Runs : IAnimationManager, ILoadable
    {
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;

        public Animation? GetAnimation(uint id, AnimationType type, AnimationSubType subType) =>
            type == AnimationType.ATTACK ? null : new Animation(1, 0, -450, 0);
    }

    [Fact]
    public async Task ACarrierInTheSaddleOrInAForm_GoesAtItsPaceAtFifty_AndTheCheckKnowsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = GuildWarMapServer.Make(s => s.Replace(ServiceDescriptor.Singleton<IAnimationManager>(new Runs())));
        _own = server;
        await server.InitializeAsync();
        server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Horse.ToggleSeconds = 0; // on and off at once
        var (ana, cris, war) = await FlagsUpAsync("Pace", ct);
        await using var _ = ana;
        await using var __ = cris;
        var b = war.Flags![1];

        // the same mount and form without a flag
        var (foot, saddle, form) = (0.0, 0.0, 0.0);
        await server.OnTheTickAsync(() =>
        {
            var p = Who("Pace1");
            foot = p.FootSpeed;
            p.GiveHorse(25);
            p.GetOnHorse(anywhere: true).Should().BeNull();
            saddle = p.FootSpeed;
            p.GetOffHorse();
            p.AddAffect(PlayerEntity.PolymorphAffect, EApplyType.NONE, 101, 0, 600, 0, evenIfZero: true);
            form = p.FootSpeed;
            p.RemoveAffect(PlayerEntity.PolymorphAffect, EApplyType.NONE);
        });

        await PutAsync("Pace1", b.Home);
        await CarriesAsync("Pace1", GuildWarFlags.EffectOfB, ct);
        await server.OnTheTickAsync(() =>
        {
            var p = Who("Pace1");
            void StillCarries(double without)
            {
                (p.CarriedFlagEffect, p.InWarFight, p.MovementSpeed).Should().Be((GuildWarFlags.EffectOfB, true, (byte)50));
                p.FootSpeed.Should().BeLessThan(without);
            }

            p.GetOnHorse(anywhere: true).Should().BeNull();
            p.MountVnum.Should().NotBe(0);
            StillCarries(saddle);
            p.GetOffHorse();
            StillCarries(foot);
            p.AddAffect(PlayerEntity.PolymorphAffect, EApplyType.NONE, 101, 0, 600, 0, evenIfZero: true);
            p.IsPolymorphed.Should().BeTrue();
            StillCarries(form);
            p.RemoveAffect(PlayerEntity.PolymorphAffect, EApplyType.NONE);
            StillCarries(foot);
        });

        // an honest client moves at the pace of 50 (two thirds of the pace at 100), on foot and in the saddle (2.6 times that), and is not set back
        var middle = Middle(war);
        await WalkAsync(ana, "Pace1", (middle.X, middle.Y), unitsPerSecond: 300);
        await server.OnTheTickAsync(() => Who("Pace1").GetOnHorse(anywhere: true).Should().BeNull());
        await WalkAsync(ana, "Pace1", (middle.X, middle.Y + 1000), unitsPerSecond: 780);
        server.Logs.Should().NotContain(l => l.Contains("Movement of Pace1") && l.Contains("refused"));

        // at the pace of 100 he is
        await server.OnTheTickAsync(() => Who("Pace1").GetOffHorse());
        await Task.Delay(2500, ct); // the step under way after getting off is over
        await PutAsync("Pace1", (middle.X, middle.Y + 2000));
        // what he may start with (3 s at the pace of 50, and the slack) goes at 75 units a second, the 450 he walks less the 375 he gets back: refused after about 14 s
        await ReportsAsync(ana, (middle.X, middle.Y + 2000), unitsPerSecond: 450, seconds: 21, () => server.Logs.Any(l => l.Contains("Movement of Pace1") && l.Contains("refused")));

        server.Logs.Should().Contain(l => l.Contains("Movement of Pace1") && l.Contains("refused"));

        async Task WalkAsync(HeadlessClient bot, string name, (int X, int Y) from, int unitsPerSecond)
        {
            await PutAsync(name, from);
            // 16 s: the check's burst (3 s) cannot cover a check at two thirds of what is sent
            var last = await ReportsAsync(bot, from, unitsPerSecond, seconds: 16.5, () => false);
            await server.WaitOnTheTickAsync(() => Who(name).PositionX == last, $"the server walked {name} at {unitsPerSecond}", ct);
        }

        // a report every 300 ms or a little later, each at the place the pace gives by the clock the check reads: a late timer makes a longer step, not a slower walk
        async Task<int> ReportsAsync(HeadlessClient bot, (int X, int Y) from, int unitsPerSecond, double seconds, Func<bool> done)
        {
            var clock = server.Services.GetRequiredService<ServerClock>();
            var (start, walked, x) = (clock.Elapsed, 0.0, from.X);
            for (var i = 1; walked < seconds && !done(); i++)
            {
                await Task.Delay(300, ct);
                walked = Math.Min((clock.Elapsed - start).TotalSeconds, seconds);
                x = from.X + (int)(walked * unitsPerSecond);
                await bot.SendAsync(new CharacterMove
                {
                    MovementType = i % 2 == 0 ? CharacterMovementType.MOVE : CharacterMovementType.WAIT, PositionX = x, PositionY = from.Y,
                    Time = (uint)Environment.TickCount,
                }, ct);
            }

            return x;
        }
    }

    [Fact]
    public async Task ACarrierWhoLogsOutOrIsWarped_LeavesTheFlagThere_WhichGoesHomeAfterTenSecondsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FlagsUpAsync("Away", ct);
        await using var __ = cris;
        var (a, b) = (war.Flags![0], war.Flags[1]);
        var spot = Middle(war);

        // a logout
        await PutAsync("Away1", b.Home);
        await CarriesAsync("Away1", GuildWarFlags.EffectOfB, ct);
        await PutAsync("Away1", spot);
        var id = 0u;
        await Server.OnTheTickAsync(() => id = Who("Away1").Player.Id);
        await ana.DisposeAsync();
        await Server.WaitForTheSessionToEndAsync("Away1", ct);
        await Server.OnTheTickAsync(() =>
        {
            (b.Carrier, b.At).Should().Be((null, spot));
            b.Npc.Should().NotBeNull();
        });
        using (var scope = Server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            (await db.PlayerAffects.AsNoTracking().AnyAsync(x => x.PlayerId == id && x.Type == FlagAffect, ct)).Should().BeFalse();
        }

        var (back, _) = await Server.EnterGameAsync("Away1", "Away1", ct);
        await using var ___ = back;
        await Server.OnTheTickAsync(() => CarriesNothing("Away1"));
        await Task.Delay(TimeSpan.FromSeconds(5), ct);
        await Server.WaitOnTheTickAsync(() => b.At == b.Home && b.BackAt is null && b.Npc is not null, "back at its base after 10 s", ct);

        // a warp off the map
        await PutAsync("Away2", a.Home);
        await CarriesAsync("Away2", GuildWarFlags.EffectOfA, ct);
        await PutAsync("Away2", spot);
        await Server.OnTheTickAsync(() => Who("Away2").LeaveToExit());
        await Server.FollowWarpAsync("Away2", cris, "Away2", ct);
        await Server.OnTheTickAsync(() =>
        {
            CarriesNothing("Away2");
            (a.Carrier, a.At).Should().Be((null, spot));
        });
    }

    [Fact]
    public async Task WhoWatchesTouchesNoFlag_AndTheWinTakesEveryFlagAwayAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        Options.WarFlagScore = 1;
        try
        {
            var (ana, cris, war) = await FlagsUpAsync("Win", ct);
            await using var _ = ana;
            await using var __ = cris;
            var (a, b) = (war.Flags![0], war.Flags[1]);

            // a member of a side who watches stands on the enemy's flag
            await Server.OnTheTickAsync(() => Who("Win2").LeaveToExit());
            await Server.FollowWarpAsync("Win2", cris, "Win2", ct);
            await WatchAsync(cris, "Win2", war, ct);
            await PutAsync("Win2", a.Home);
            await Task.Delay(TimeSpan.FromSeconds(1.5), ct); // the flags are looked at twice a second
            await Server.OnTheTickAsync(() =>
            {
                (a.Carrier, a.Npc != null).Should().Be((null, true));
                CarriesNothing("Win2");
            });

            await Server.OnTheTickAsync(() => war.StartsAt = DateTime.UtcNow.AddSeconds(-40)); // no war is won in its first 30 s
            await PutAsync("Win1", b.Home);
            await CarriesAsync("Win1", GuildWarFlags.EffectOfB, ct);
            await PutAsync("Win1", a.Home);
            await HearsAsync(ana, Texts.War.Won.Format(Language.Pt, ["WinB", 1, 0, 1050]), ct);
            await Server.OnTheTickAsync(() =>
            {
                war.Flags.Should().BeNull();
                CarriesNothing("Win1");
            });
        }
        finally
        {
            Options.WarFlagScore = 10;
        }
    }

    [Theory]
    [InlineData("Time", false)]
    [InlineData("Shut", true)]
    public async Task ACarrierWhenTheWarEndsOrTheCopyCloses_KeepsNothingAsync(string tag, bool copyCloses)
    {
        var ct = TestContext.Current.CancellationToken;
        var (ana, cris, war) = await FlagsUpAsync(tag, ct);
        await using var _ = ana;
        await using var __ = cris;
        var (a, b) = (war.Flags![0], war.Flags[1]);
        await PutAsync($"{tag}1", b.Home);
        await CarriesAsync($"{tag}1", GuildWarFlags.EffectOfB, ct);
        await PutAsync($"{tag}2", a.Home);
        await CarriesAsync($"{tag}2", GuildWarFlags.EffectOfA, ct);

        await Server.OnTheTickAsync(() =>
        {
            if (copyCloses) war.Copy!.Closing = true;
            else war.EndsAt = DateTime.UtcNow;
        });

        if (copyCloses)
        {
            await Server.FollowWarpAsync($"{tag}1", ana, $"{tag}1", ct, TimeSpan.FromSeconds(30));
            await Server.FollowWarpAsync($"{tag}2", cris, $"{tag}2", ct, TimeSpan.FromSeconds(30));
        }
        else
        {
            await Server.WaitOnTheTickAsync(() => !Who($"{tag}1").CarriesWarFlag && !Who($"{tag}2").CarriesWarFlag, "the flags are let go", ct);
        }

        await Server.OnTheTickAsync(() =>
        {
            CarriesNothing($"{tag}1");
            CarriesNothing($"{tag}2");
        });
    }
}
