using AwesomeAssertions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.Types;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Using the Combo skill switches its longer chain on and off; a map change and a new login start with it off</summary>
public sealed class ComboSwitchTests
{
    private static string[] Commands(HeadlessClient bot) =>
    [
        .. bot.PacketLog.Where(e => !e.Sent).Select(e => e.Packet).OfType<ChatOutcoming>()
            .Where(m => m.MessageType == ChatMessageType.COMMAND && m.Message.StartsWith("combo ", StringComparison.Ordinal))
            .Select(m => m.Message),
    ];

    private static async Task UseAsync(HeadlessClient bot, CancellationToken ct, bool wait = true)
    {
        if (wait) await Task.Delay(350, ct); // past the shortest gap between two switches
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.COMBO, TargetVid = 0 }, ct);
        await bot.SyncAsync(ct);
    }

    [Fact]
    public async Task TheCombo_IsSwitchedByItsUse_AndIsOffAfterAMapChangeAndARelogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { SkillRows = ["122\tCombo\t0\t1\t2\t0\tNONE\t0\t0\t0\t0\t0\t0\t0\t\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t0\t0"] };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("alterna", "Alterna", ct);
        PlayerEntity Player() => (PlayerEntity)server.Player("Alterna");

        // not learnt: the use does nothing
        await UseAsync(bot, ct);
        Commands(bot).Should().BeEmpty();

        await server.OnTheTickAsync(() =>
        {
            Player().Player.Level = 30;
            Player().Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        });
        await server.OnTheTickAsync(() => Player().Skills.SetLevel(ESkill.COMBO, ESkillLevel.UNLEARNED + 1));

        await UseAsync(bot, ct);
        await UseAsync(bot, ct);
        await UseAsync(bot, ct);
        Commands(bot).Should().Equal("combo 1", "combo 0", "combo 1");

        // a use on the heels of a switch is dropped with no word
        await UseAsync(bot, ct);
        await UseAsync(bot, ct, wait: false);
        Commands(bot).Should().Equal("combo 1", "combo 0", "combo 1", "combo 0");
        await UseAsync(bot, ct);

        // a map change: the client is told it is off, and the next use switches it on again
        var before = Player();
        await server.OnTheTickAsync(() => Player().Teleport(Player().PositionX + 500, Player().PositionY));
        await server.FollowWarpAsync("alterna", bot, "Alterna", ct);
        await bot.SyncAsync(ct);
        Commands(bot)[^1].Should().Be("combo 0");
        Player().Should().NotBeSameAs(before, "a map change makes the character anew");
        Player().ComboOn.Should().BeFalse();
        await UseAsync(bot, ct);
        Commands(bot)[^1].Should().Be("combo 1");

        // a new login
        await bot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(server.World.GetPlayer("Alterna") is null), "gone", ct);
        var (again, _) = await server.EnterGameAsync("alterna", "Alterna", ct);
        await using var _ = again;
        await again.SyncAsync(ct);
        Commands(again).Should().Equal("combo 0");
        await UseAsync(again, ct);
        Commands(again)[^1].Should().Be("combo 1");

        // the skill taken away: the client is not left thinking it is on
        await server.OnTheTickAsync(() => Player().Skills.ClearSubSkills());
        await again.SyncAsync(ct);
        Commands(again)[^1].Should().Be("combo 0");
    }
}
