using AwesomeAssertions;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// The blessing (94), the enchanted blade (63) and the dark protection (79), cast the way the client asks with the words the table gives them, then a hit and the numbers:
/// the words are read and the bonuses they stand for work
/// </summary>
public sealed class SkillBonusWordsTests(TestServer server) : IClassFixture<TestServer>
{
    private async Task<(HeadlessClient Bot, PlayerEntity Player, MonsterEntity Dog)> ReadyAsync(string name, EPlayerClassGendered race, ESkillGroup group,
        ESkill skill, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name.ToLowerInvariant(), name, ct, race);
        var player = (PlayerEntity)server.Player(name);
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() =>
        {
            dog.Stop();
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(group);
            player.Skills.SetLevel(skill, ESkillLevel.NORMAL17);
            player.Player.MaxSp = 5000;
            player.MaxChanged();
        });
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = 0 }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => player.HasAffect((uint)skill).Should().BeTrue("the cast put the affect"));
        await server.OnTheTickAsync(() => (player.Health, player.Mana) = (500, 2000)); // after the cast paid its spirit
        return (bot, player, dog);
    }

    [Fact]
    public async Task Blessing_LessensAPlainHitByItsShareAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, dog) = await ReadyAsync("Bencao2", EPlayerClassGendered.SHAMAN_MALE, ESkillGroup.BRANCH_A, ESkill.BLESSING, ct);
        await using var _ = bot;
        var lost = 0;
        await server.OnTheTickAsync(() => lost = player.Damage(dog, EDamageType.NORMAL, 100));

        lost.Should().Be(88, "the table's 12 % off a plain hit of 100");
        player.Health.Should().Be(500 - 88);
    }

    [Fact]
    public async Task EnchantedBlade_GivesBackAShareOfWhatTheHitTookAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, dog) = await ReadyAsync("Lamina2", EPlayerClassGendered.SURA_MALE, ESkillGroup.BRANCH_A, ESkill.ENCHANTED_BLADE, ct);
        await using var _ = bot;
        long health = 0;
        await server.OnTheTickAsync(() =>
        {
            player.Random = new LowestDice(); // the skill works on 8 hits in 10: this draw is one of them
            player.Health = 500; // set, hit and read in one tick: a bite of the dog between the ticks cannot move the number
            dog.Damage(player, EDamageType.NORMAL, 100);
            health = player.Health;
        });

        health.Should().Be(500 + 20, "the table's 20 % of the 100 the dog lost comes back as life");
    }

    private sealed class LowestDice : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
        public override int Next(int maxValue) => 0;
    }

    [Fact]
    public async Task DarkProtection_MovesItsShareOfAHitToTheSpiritAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, player, dog) = await ReadyAsync("Escuro2", EPlayerClassGendered.SURA_MALE, ESkillGroup.BRANCH_B, ESkill.DARK_PROTECTION, ct);
        await using var _ = bot;
        await server.OnTheTickAsync(() => player.Damage(dog, EDamageType.NORMAL, 100));

        player.Mana.Should().Be(2000 - 40, "the table's 40 % of the hit goes to the spirit");
        player.Health.Should().Be(500 - 60, "and the life takes the rest");
    }
}
