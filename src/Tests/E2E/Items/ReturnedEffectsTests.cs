using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>Who comes back with a poison or a stun still has it: no bites, but the natural recovery stays stopped (docs/design/world/logout-wait.md)</summary>
public sealed class ReturnedEffectsTests(TestServer server) : IClassFixture<TestServer>
{
    [Theory]
    [InlineData("volvenn", "Volvenn", "poison")]
    [InlineData("volator", "Volator", "stun")]
    [InlineData("volsang", "Volsang", "bleeding")]
    public async Task AnEffect_ThatCameBack_StopsTheNaturalRecovery_AndANewPoisonBitesAsync(string account, string name, string effect)
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync(account, name, ct);
        var player = (PlayerEntity)server.Player(name);
        await using (bot)
        {
            var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 2000, player.PositionY);
            await server.OnTheTickAsync(() =>
            {
                if (effect == "poison") player.StartDamageOverTime(EDamageType.POISON, dog, 1, 20, TimeSpan.FromSeconds(3));
                else if (effect == "bleeding") player.StartBleeding(dog, 1, 20, TimeSpan.FromSeconds(3));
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

        if (effect != "poison") return;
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

    [Fact]
    public async Task ARowWithNoTime_IsDropped_AndOneTooLongIsCutAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("volrow", "Volrow", ct);
        var player = (PlayerEntity)server.Player("Volrow");
        await using (bot)
        {
            // saved as they are: a time of 0 would hold for good
            await server.OnTheTickAsync(() =>
            {
                player.AddAffect(209, EApplyType.NONE, 0, (uint)EAffectFlags.POISON, 0, 0, evenIfZero: true);
                player.AddAffect(216, EApplyType.NONE, 0, (uint)EAffectFlags.FIRE, -5, 0, evenIfZero: true);
                player.AddAffect(PlayerEntity.StunAffect, EApplyType.NONE, 0, (uint)EAffectFlags.STUN, 100_000, 0, evenIfZero: true);
                player.AddAffect(217, EApplyType.NONE, 0, (uint)EAffectFlags.POISON, 100_000, 0, evenIfZero: true);
                player.AddAffect(211, EApplyType.MOV_SPEED, -30, (uint)EAffectFlags.SLOW, 100_000, 0);
            });
        }

        await server.WaitForTheSessionToEndAsync("volrow", ct);
        var (again, _) = await server.EnterGameAsync("volrow", "Volrow", ct);
        await using var _again = again;
        var back = (PlayerEntity)server.Player("Volrow");
        await server.OnTheTickAsync(() =>
        {
            var left = back.AffectsToSave().ToDictionary(a => a.Type, a => a.Duration);
            left.Should().NotContainKeys(209, 216);
            left[PlayerEntity.StunAffect].Should().BeInRange(1, 30);
            left[211].Should().BeInRange(1, 60);
            left[217].Should().BeInRange(1, 30);
        });
    }
}
