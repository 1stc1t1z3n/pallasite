using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// S2-37 in a real fight: a dog shoots at (or bites) a bot whose sword carries 100 % dodge (or block), read as the
/// cap of 50 %. Some hits are a miss (a <see cref="DamageInfo"/> of 0 with the flag) and some land. Its own server: the
/// dog's data changes.
/// </summary>
public sealed class DodgeBlockTests(TestServer server) : IClassFixture<TestServer>
{
    private MonsterData Dog => server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;

    [Theory]
    [InlineData(EBattleType.RANGE, EApplyType.DODGE, EDamageFlags.DODGE, "esquiva")]
    [InlineData(EBattleType.MELEE, EApplyType.BLOCK, EDamageFlags.BLOCKED, "bloqueia")]
    public async Task Hits_AreMissed_ByHalf_WithThePointAtHundredAsync(EBattleType battle, EApplyType point,
        EDamageFlags flag, string name)
    {
        var ct = TestContext.Current.CancellationToken;
        Dog.Hp = 10_000;
        Dog.BattleType = battle;
        var (bot, _) = await server.EnterGameAsync(name, name, ct);
        await using var _ = bot;
        var player = server.Player(name);
        await server.GiveItemAsync(player, TestServer.Sword,
            i => i.Attributes[0] = new ItemAttribute((byte)point, 100));
        var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == TestServer.Sword, HeadlessClient.DefaultTimeout,
            ct);
        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        var shown = (int)(point == EApplyType.DODGE ? EPoint.DODGE : EPoint.BLOCK);
        await bot.WaitForAsync<CharacterPoints>(p => p.Points[shown] == 50, // the point of 100 is read capped at 50 %
             HeadlessClient.DefaultTimeout, ct);
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        await server.OnTheTickAsync(() => dog.Target = player);
        bool missed = false, landed = false; // half of the hits miss: both show up within a few dozen (2^-39 otherwise)
        for (var i = 0; i < 40 && !(missed && landed); i++)
        {
            var hit = await bot.WaitForAsync<DamageInfo>(d => d.Vid == player.Vid, HeadlessClient.DefaultTimeout, ct);
            if (hit.DamageFlags == flag)
            {
                hit.Damage.Should().Be(0);
                missed = true;
            }
            else landed = true;
        }

        await server.OnTheTickAsync(() => dog.Target = null);
        (missed, landed).Should().Be((true, true));
    }
}
