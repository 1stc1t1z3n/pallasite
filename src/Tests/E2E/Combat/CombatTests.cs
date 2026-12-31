using AwesomeAssertions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

public sealed class CombatTests(TestServer server) : IClassFixture<TestServer>
{
    [Fact]
    public async Task AttackMonster_DealsDamageAndKillGivesExperienceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("cacador", "Cacador", ct);
        await using var _ = bot;
        var player = server.Player("Cacador");
        var dog = await SpawnDogNextToAsync(bot, player, ct);

        var first = await bot.AttackAsync(dog.Vid, ct);
        first.Damage.Should().BePositive();
        await bot.SyncAsync(ct);
        dog.Health.Should().Be((int)dog.Proto.Hp - first.Damage);

        await KillAsync(bot, player, dog, first.Damage, ct);

        // the kill sends the new points; 15 XP of a level 1 dog at level 1
        var experience = await TestServer.WaitForExperienceAsync(bot, HeadlessClient.DefaultTimeout, ct);
        experience.Should().Be(dog.Proto.Experience);
        player.GetPoint(EPoint.EXPERIENCE).Should().Be(experience);
    }

    /// <summary>
    /// S1-39: the client sees each job's attack grade as the original: 2 × level + (4 × ST + 2 × the job's stat) / 3,
    /// with ST for the warrior and the sura (2 × ST), DX for the ninja, IQ for the shaman
    /// </summary>
    [Theory]
    [InlineData(EPlayerClassGendered.WARRIOR_MALE, "atkguerreiro")]
    [InlineData(EPlayerClassGendered.NINJA_FEMALE, "atkninja")]
    [InlineData(EPlayerClassGendered.SURA_MALE, "atksura")]
    [InlineData(EPlayerClassGendered.SHAMAN_FEMALE, "atkxama")]
    public async Task AttackGrade_ByTheJob_InCharacterPointsAsync(EPlayerClassGendered job, string name)
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync(name, name, ct, job);
        await using var _ = bot;
        var data = server.Player(name).Player;
        var stat = job.GetClass() switch
        {
            EPlayerClass.NINJA => data.Dx, EPlayerClass.SHAMAN => data.Iq, _ => data.St,
        };
        var expected = 2u * data.Level + (4u * data.St + 2u * stat) / 3;

        await bot.WaitForAsync<CharacterPoints>(p => p.Points[(int)EPoint.ATTACK_GRADE] == expected,
            HeadlessClient.DefaultTimeout, ct);
    }

    /// <summary>
    /// A dead monster stays on the map for 5 s (MonsterEntity.Update). Hitting it then must not give the XP again
    /// (S1-44: <c>Entity.Damage</c> ignores dead entities).
    /// </summary>
    [Fact]
    public async Task AttackDeadMonster_GivesNoExperienceAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("necro", "Necro", ct);
        await using var _ = bot;
        var player = server.Player("Necro");
        var dog = await SpawnDogNextToAsync(bot, player, ct);
        await KillAsync(bot, player, dog, 0, ct);
        await TestServer.WaitForExperienceAsync(bot, HeadlessClient.DefaultTimeout, ct);
        var experience = player.GetPoint(EPoint.EXPERIENCE);

        await bot.SendAsync(new Attack { Vid = dog.Vid }, ct);
        await bot.SyncAsync(ct);

        player.GetPoint(EPoint.EXPERIENCE).Should().Be(experience);
    }

    /// <summary>The bonus of the life taken back: a bot with it hits a dog with the real attack packet and has life back from what the hit took</summary>
    [Fact]
    public async Task AHitWithStealHp_GivesBackLifeAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("sugador", "Sugador", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Sugador");
        var dog = await SpawnDogNextToAsync(bot, player, ct);
        var before = dog.Health;
        await server.OnTheTickAsync(() =>
        {
            player.AddAffect(9100, Pallasite.API.Game.Types.Items.EApplyType.STEAL_HP, 100, 0, 600, 0);
            dog.Stop(); // it does not hit back: the life is what the steal gave
            player.Health = 100;
            player.Random = new Dice(low: true); // the one hit in ten that steals
        });

        await bot.SendAsync(new Attack { Vid = dog.Vid }, ct);
        var gave = await bot.WaitForAsync<CharacterPointChange>(p => p.Type == (byte)EPoint.HP && p.Amount > 0, HeadlessClient.DefaultTimeout, ct);

        var taken = before - dog.Health;
        taken.Should().BeGreaterThan(0);
        gave.Amount.Should().Be((int)taken / 2, "all of the damage comes back as life at 100 %, and the dog loses the same on top of the damage");
    }

    /// <summary>The steal works on one hit in ten: a hit the dice do not pick gives no life back</summary>
    [Fact]
    public async Task AHitWithStealHp_OtherThanTheOneInTen_GivesNothingAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("sugador2", "Sugador2", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Sugador2");
        var dog = await SpawnDogNextToAsync(bot, player, ct);
        var before = dog.Health;
        await server.OnTheTickAsync(() =>
        {
            player.AddAffect(9101, Pallasite.API.Game.Types.Items.EApplyType.STEAL_HP, 100, 0, 600, 0);
            dog.Stop();
            player.Health = 100;
            player.Random = new Dice(low: false);
        });

        await bot.SendAsync(new Attack { Vid = dog.Vid }, ct);
        await bot.SyncAsync(ct);

        (before - dog.Health).Should().BeGreaterThan(0, "the hit landed");
        player.Health.Should().BeLessThanOrEqualTo(100, "nothing came back (the dog may have hit)");
    }

    /// <summary>A player on a map of another kingdom does 90 % of the damage: the same hit, first on his own kingdom's map, then as a stranger on it</summary>
    [Fact]
    public async Task AHitOnAForeignMap_Does90PercentAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("estranho", "Estranho", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Estranho");
        var dog = await SpawnDogNextToAsync(bot, player, ct);
        await server.OnTheTickAsync(() =>
        {
            dog.Stop();
            dog.Health = 1_000_000; // it must not die of the first hit
            player.Random = new Dice(low: true); // the same roll both times
            player.AddAffect(9201, Pallasite.API.Game.Types.Items.EApplyType.ATT_GRADE_BONUS, 500, 0, 600, 0); // a hit big enough for the cut to show
            player.Empire = player.Player.Empire = Pallasite.API.Game.Types.EEmpire.SHINSOO; // the map is a Shinsoo one
        });
        var own = (await bot.AttackAsync(dog.Vid, ct)).Damage;
        await Task.Delay(1500, ct);
        await server.OnTheTickAsync(() =>
        {
            dog.Health = 1_000_000;
            player.Empire = player.Player.Empire = Pallasite.API.Game.Types.EEmpire.JINNO;
        });

        var stranger = (await bot.AttackAsync(dog.Vid, ct)).Damage;

        own.Should().BeGreaterThan(20, "a big enough hit for the cut to show");
        stranger.Should().Be(own * 9 / 10);
    }

    /// <summary>Dice that always give the lowest value of the range, or the highest</summary>
    private sealed class Dice(bool low) : Random
    {
        public override int Next(int minValue, int maxValue) => low ? minValue : maxValue - 1;
        public override int Next(int maxValue) => Next(0, maxValue);
        public override long NextInt64(long minValue, long maxValue) => low ? minValue : maxValue - 1;
    }

    /// <summary>The bonus of the stun chance: a bot with it hits a dog with the real attack packet and the dog is stunned</summary>
    [Fact]
    public async Task AHitWithAStunChance_StunsTheDogAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("atordoa", "Atordoa", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Atordoa");
        var dog = await SpawnDogNextToAsync(bot, player, ct);
        await server.OnTheTickAsync(() => player.AddAffect(9102, Pallasite.API.Game.Types.Items.EApplyType.STUN_PCT, 100, 0, 600, 0));

        await bot.SendAsync(new Attack { Vid = dog.Vid }, ct);
        await bot.SyncAsync(ct);
        dog.IsStunned.Should().BeTrue("a chance of 100 % always fires");
    }

    /// <summary>The reflect bonus: a dog's plain hit on a bot that has it comes back on the dog</summary>
    [Fact]
    public async Task AReflectingPlayerHit_HurtsTheDogBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("espelho", "Espelho", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Espelho");
        var dog = await SpawnDogNextToAsync(bot, player, ct);
        long before = 0, after = 0;
        await server.OnTheTickAsync(() =>
        {
            dog.Stop();
            player.AddAffect(9103, Pallasite.API.Game.Types.Items.EApplyType.REFLECT_MELEE, 100, 0, 600, 0);
            player.Random = new Random(); // the chance of 100 % does not depend on the dice
            before = dog.Health;
            player.Damage(dog, Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, 30);
            after = dog.Health;
        });
        (before - after).Should().Be(30, "the whole hit comes back");
    }

    /// <summary>The dark protection: a hit on a bot that has it takes the share from the spirit, and the client is told of the spirit that went</summary>
    [Fact]
    public async Task ADarkProtectedPlayerHit_LosesSpiritAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("sombra", "Sombra", ct);
        await using var _ = bot;
        var player = (PlayerEntity)server.Player("Sombra");
        var dog = await SpawnDogNextToAsync(bot, player, ct);
        int life = 0;
        await server.OnTheTickAsync(() =>
        {
            dog.Stop();
            player.AddAffect(9101, Pallasite.API.Game.Types.Items.EApplyType.MANASHIELD, 50, 0, 600, 0);
            life = (int)player.Health;
            player.Damage(dog, Pallasite.API.Game.Types.Combat.EDamageType.NORMAL, 40);
        });

        var gone = await bot.WaitForAsync<CharacterPointChange>(p => p.Type == (byte)EPoint.SP && p.Amount < 0, HeadlessClient.DefaultTimeout, ct);
        gone.Amount.Should().Be(-20);
        (life - (int)player.Health).Should().Be(20);
    }

    /// <summary>
    /// S2-04: a hit on a dog 2000 units away (the reach is 300) does nothing, and the same bot hits a dog next to it
    /// </summary>
    [Fact]
    public async Task AttackFromAfar_NoDamageAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("longe", "Longe", ct);
        await using var _ = bot;
        var player = server.Player("Longe");
        var far = await SpawnDogNextToAsync(bot, player, ct, 2000);

        await bot.SendAsync(new Attack { Vid = far.Vid }, ct);
        await bot.SyncAsync(ct);

        far.Health.Should().Be((int)far.Proto.Hp, "out of reach");
        var near = await SpawnDogNextToAsync(bot, player, ct);
        (await bot.AttackAsync(near.Vid, ct)).Damage.Should().BePositive();
        far.Health.Should().Be((int)far.Proto.Hp);
    }

    /// <summary>
    /// The bot paces its hits from the server's reply, not from its own send: the server times a hit when the tick
    /// runs it, so a hit the tick ran late (here held 300 ms; in CI the first hit of a process, while the combat code
    /// compiles) made the next one, sent 400 ms after the first, look too fast (CI of #171 and #176)
    /// </summary>
    [Fact]
    public async Task AttackAfterAHitTheTickRanLate_LandsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("atrasado", "Atrasado", ct);
        await using var _ = bot;
        var dog = await SpawnDogNextToAsync(bot, server.Player("Atrasado"), ct);

        var holding = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var held = server.OnTheTickAsync(() =>
        {
            holding.SetResult();
            Thread.Sleep(300); // the tick runs nothing else meanwhile, the hit below included
        });
        await holding.Task;
        var first = bot.AttackAsync(dog.Vid, ct);
        await held;
        (await first).Damage.Should().BePositive();

        (await bot.AttackAsync(dog.Vid, ct)).Damage.Should().BePositive("the bot waited from the first hit's reply");
    }

    private async Task<MonsterEntity> SpawnDogNextToAsync(HeadlessClient bot, IPlayerEntity player,
        CancellationToken ct, int distance = 100)
    {
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + distance, player.PositionY);
        // it joins the map, and the attack handler can find it, on the next tick
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        return dog;
    }

    /// <summary>Hits until the damage adds up to the dog's HP, then waits for its death</summary>
    private static async Task KillAsync(HeadlessClient bot, IPlayerEntity player, MonsterEntity dog, int damageSoFar,
        CancellationToken ct)
    {
        await TestServer.KillAsync(bot, player, dog, ct, damageSoFar);
        dog.Dead.Should().BeTrue();
    }
}
