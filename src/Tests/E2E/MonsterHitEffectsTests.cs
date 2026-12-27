using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// What the monster table gives a monster's plain hit, seen by the bot it bites: each effect on its own, and the spirit drain. Its own server: the dog's
/// data changes
/// </summary>
public sealed class MonsterHitEffectsTests(TestServer server) : IClassFixture<TestServer>
{
    // the columns of Enchantments; -1 is the spirit drain, which has a column of its own
    [Theory]
    [InlineData(1, "lento")]
    [InlineData(2, "venenoso")]
    [InlineData(3, "tonto")]
    [InlineData(4, "critico")]
    [InlineData(5, "perfurante")]
    [InlineData(-1, "ladrao")]
    public async Task ABittenBot_GetsWhatTheTableGivesAsync(int column, string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var dog = server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;
        dog.Hp = 10_000;
        Array.Clear(dog.Enchantments);
        dog.DrainSp = column < 0 ? 100u : 0;
        if (column >= 0) dog.Enchantments[column] = 100;
        var (bot, _) = await server.EnterGameAsync(name, name, ct);
        await using var _b = bot;
        var player = server.Player(name);
        var mana = player.Mana;
        var mob = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == mob.Vid, HeadlessClient.DefaultTimeout, ct);

        await server.OnTheTickAsync(() => mob.Target = player);
        switch (column)
        {
            case 1:
                await AffectAsync(EAffectFlags.SLOW);
                break;
            case 2:
                await AffectAsync(EAffectFlags.POISON);
                await DamageAsync(EDamageFlags.POISON);
                break;
            case 3:
                await AffectAsync(EAffectFlags.STUN);
                break;
            case 4:
                await DamageAsync(EDamageFlags.CRITICAL);
                break;
            case 5:
                await DamageAsync(EDamageFlags.PIERCING);
                break;
            default:
                await bot.WaitForAsync<CharacterPointChange>(p => p.Type == (byte)EPoint.SP && p.Amount < 0, HeadlessClient.DefaultTimeout, ct);
                player.Mana.Should().BeLessThan(mana);
                break;
        }

        await server.OnTheTickAsync(() => mob.Target = null);

        Task AffectAsync(EAffectFlags flag) => bot.WaitForAsync<AffectAdd>(a => a.Flag == (uint)flag, HeadlessClient.DefaultTimeout, ct);
        Task DamageAsync(EDamageFlags flag) => bot.WaitForAsync<DamageInfo>(d => d.Vid == player.Vid && (d.DamageFlags & flag) != 0, HeadlessClient.DefaultTimeout, ct);
    }

    [Fact]
    public async Task ABotThatHitsASpiritDrainer_PaysSpiritAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var dog = server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;
        dog.Hp = 10_000;
        Array.Clear(dog.Enchantments);
        dog.DrainSp = 7;
        var (bot, _) = await server.EnterGameAsync("bebedor", "bebedor", ct);
        await using var _b = bot;
        var player = server.Player("bebedor");
        var mob = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == mob.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.AttackAsync(mob.Vid, ct);

        await bot.WaitForAsync<CharacterPointChange>(p => p.Type == (byte)EPoint.SP && p.Amount == -7, HeadlessClient.DefaultTimeout, ct);
    }
}
