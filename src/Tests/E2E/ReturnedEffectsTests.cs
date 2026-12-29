using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Who comes back with a poison or a stun still has it: no bites, but the natural recovery stays stopped (docs/design/logout-wait.md)</summary>
public sealed class ReturnedEffectsTests(TestServer server) : IClassFixture<TestServer>
{
    [Theory]
    [InlineData("volvenn", "Volvenn", true)]
    [InlineData("volator", "Volator", false)]
    public async Task APoisonOrAStun_ThatCameBack_StopsTheNaturalRecovery_AndANewPoisonBitesAsync(string account, string name, bool poison)
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync(account, name, ct);
        var player = (PlayerEntity)server.Player(name);
        await using (bot)
        {
            var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 2000, player.PositionY);
            await server.OnTheTickAsync(() =>
            {
                if (poison) player.StartDamageOverTime(EDamageType.POISON, dog, 1, 20, TimeSpan.FromSeconds(3));
                else player.StartStun(TimeSpan.FromSeconds(60));
                player.Health = 100;
            });
        }

        await server.WaitForTheSessionToEndAsync(account, ct);
        var (again, _) = await server.EnterGameAsync(account, name, ct);
        await using var _again = again;
        var back = (PlayerEntity)server.Player(name);
        var life = await server.ReadAsync(() => back.Health);

        await Task.Delay(TimeSpan.FromSeconds(4), ct); // the recovery comes 3 s after the entry
        (await server.ReadAsync(() => back.Health)).Should().Be(life, "no bite, and nothing recovered");

        if (!poison) return;
        await server.GiveItemAsync(back, TestServer.AntidotePerch);
        var perch = await again.WaitForAsync<SetItem>(i => i.ItemId == TestServer.AntidotePerch, HeadlessClient.DefaultTimeout, ct);
        await again.SendAsync(new ItemUse { Window = perch.Window, Position = perch.Position }, ct);
        await server.WaitOnTheTickAsync(() => !back.FeelsPoison, "the antidote ends the poison that came back", ct);
        await server.OnTheTickAsync(() =>
        {
            var near = server.SpawnMonster(TestServer.WildDog, back.PositionX + 2000, back.PositionY);
            back.StartDamageOverTime(EDamageType.POISON, near, 5, 3, TimeSpan.FromMilliseconds(200)).Should().BeTrue();
        });
        await server.WaitOnTheTickAsync(() => back.Health < life, "the new poison bites", ct);
    }
}
