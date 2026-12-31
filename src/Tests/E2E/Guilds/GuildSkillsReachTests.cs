using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Matches;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>CG-12: where the guild's skills do not reach (a match of the arena, which plays in a copy of a map), and the pace of the requests</summary>
public sealed class GuildSkillsReachTests
{
    private static readonly ArenaSite Site = new(TestServer.MapName, [(800, 800), (802, 800)], [(810, 800), (812, 800)]);

    [Fact]
    public async Task AMatch_EndsTheEffectAtOnce_AndNothingReachesHimThereAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (a, _) = await server.EnterGameAsync("reach1", "Reach1", ct);
        await using var _a = a;
        var (b, _) = await server.EnterGameAsync("reach2", "Reach2", ct);
        await using var _b = b;
        var service = server.Services.GetRequiredService<ArenaService>();
        var (pa, pb) = ((PlayerEntity)server.Player("Reach1"), (PlayerEntity)server.Player("Reach2"));
        var result = default(MatchStartResult);
        var (before, carries, after) = (false, false, true);
        await server.OnTheTickAsync(() =>
        {
            before = pa.CanReceiveGuildSkill;
            pa.Player.GuildId = 1; // only for the effect to be given; no row is written with it
            pa.GiveGuildSkill(0, 5, 60);
            pa.Player.GuildId = null;
            carries = pa.HasAffect(GuildSkills.FirstAffect);
            result = service.TryStart([pa.Player.Id], [pb.Player.Id], 20, Site);
            after = pa.HasAffect(GuildSkills.FirstAffect);
        });

        result.Started.Should().BeTrue($"{result.Why}");
        (before, carries, after).Should().Be((true, true, false), "the effect ends in the same step that puts him in the copy");
        pa.OutOfGuildSkills.Should().BeTrue();
        pa.CanReceiveGuildSkill.Should().BeFalse();
    }

    [Fact]
    public async Task TheRequests_GoOneSecondApart_GrantedOrNotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("reach3", "Reach3", ct);
        await using var _ = bot;

        await bot.SendAsync(new Pallasite.API.Packets.Guild.GuildUseSkill { SkillId = 152 }, ct); // no guild: refused, and it counts
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Guild.NotInGuild.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
        await bot.SendAsync(new Pallasite.API.Packets.Guild.GuildUseSkill { SkillId = 152 }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Guild.TooFast.Format(Language.Pt), HeadlessClient.DefaultTimeout, ct);
    }
}
