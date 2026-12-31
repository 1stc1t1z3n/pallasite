using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Combat;
using Pallasite.Game.World.Entities;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game.Persistence;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The Lycan as a class (docs/guide/configuration/game.md, <c>Game:Lycan</c>): off unless the realm turns it on</summary>
public sealed class LycanTests
{
    [Fact]
    public async Task WithItOff_TheCreationIsRefused_AsAnyFailedOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        await server.CreateAccountAsync("lobo0");
        await using var bot = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "lobo0", TestServer.Password, cancellationToken: ct);
        await bot.SendAsync(new Empire { EmpireId = EEmpire.SHINSOO }, ct);

        await bot.SendAsync(new CreateCharacter { Slot = 0, Name = "Lobo0", Class = EPlayerClassGendered.LYCAN_MALE }, ct);
        (await bot.WaitForAsync<CreateCharacterFailure>(null, HeadlessClient.DefaultTimeout, ct)).Error.Should().Be(0);

        using var scope = server.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.AsNoTracking().AnyAsync(x => x.Name == "Lobo0", ct))
            .Should().BeFalse();
        server.Services.GetRequiredService<ISkillManager>().GetSkill(ESkill.SHRED).Should().BeNull("his skills are not there either");
    }

    [Fact]
    public async Task ACharacterThatExists_StillEntersWithItOffAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer();
        await server.InitializeAsync();
        await server.CreateAccountAsync("lobo1");
        uint id;
        await using (var first = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "lobo1", TestServer.Password, cancellationToken: ct))
        {
            id = (await first.CreateOrSelectCharacterAsync("Lobo1", EPlayerClassGendered.WARRIOR_MALE, ct)).Id;
        }

        await server.WaitForTheSessionToEndAsync("lobo1", ct);
        using (var scope = server.Services.CreateScope())
        {
            // as one made while the option was on
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Players.Where(x => x.Id == id)
                .ExecuteUpdateAsync(x => x.SetProperty(p => p.PlayerClass, (byte)EPlayerClassGendered.LYCAN_MALE), ct);
        }

        await using var again = await HeadlessClient.ConnectAsync(server.Auth, server.Game, "lobo1", TestServer.Password, cancellationToken: ct);
        again.Characters.CharacterList[0].Class.Should().Be(EPlayerClassGendered.LYCAN_MALE);
        await again.SendAsync(new SelectCharacter { Slot = 0 }, ct);
        await SingleSessionTests.WaitUntilCreatedAsync(server, id, ct);
    }

    /// <summary>A bot makes a Lycan, walks, has its points and growth, wears only what a Lycan may, and has one skill path</summary>
    [Fact]
    public async Task WithItOn_ABotMakesOne_WalksGrows_AndWearsOnlyWhatHeMayAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => (o.Lycan.Enabled, o.Skills.WardAndBoost.Enabled) = (true, true) };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lobo2", "Lobo2", ct, EPlayerClassGendered.LYCAN_MALE);
        await using var _b = bot;
        var player = server.Player("Lobo2");

        await server.OnTheTickAsync(() =>
        {
            (player.GetPoint(EPoint.ST), player.GetPoint(EPoint.HT), player.GetPoint(EPoint.DX), player.GetPoint(EPoint.IQ))
                .Should().Be((2u, 6u, 6u, 2u));
            (player.GetPoint(EPoint.MAX_HP), player.GetPoint(EPoint.MAX_SP)).Should().Be((600u + 40 * 6, 200u + 20 * 2));
            player.GetPoint(EPoint.ATTACK_GRADE).Should().Be(2u + 6 + 6 + 2); // twice the level, and HT, DX and IQ
        });
        (await bot.WalkAsync(cancellationToken: ct)).Should().BeTrue();

        // one level: 36 to 44 life and 18 to 22 spirit, drawn
        await server.OnTheTickAsync(() => player.AddPoint(EPoint.LEVEL, 1));
        await server.OnTheTickAsync(() =>
        {
            (player.Player.RandomHp, player.Player.RandomSp).Should().Match<(uint Hp, uint Sp)>(x => x.Hp >= 36 && x.Hp <= 44 && x.Sp >= 18 && x.Sp <= 22);
            player.SetPoint(EPoint.LEVEL, 10);
        });

        // a sword is closed to the shaman only: closed to him
        var sword = await server.GiveItemAsync(player, TestServer.Sword);
        await bot.SendAsync(new ItemUse { Window = sword.Window, Position = (ushort)sword.Position }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => player.Inventory.EquipmentWindow.Weapon.Should().BeNull());

        // one path: the second is refused, the first gives his six skills and no other class's
        await server.OnTheTickAsync(() =>
        {
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_B);
            player.Player.SkillGroup.Should().Be(default(ESkillGroup));
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Player.SkillGroup.Should().Be(ESkillGroup.BRANCH_A);
            player.Skills.CanUse(ESkill.SHRED).Should().BeTrue();
            player.Skills.CanUse(ESkill.THREE_WAY_CUT).Should().BeFalse();
            player.SetPoint(EPoint.SKILL, 1);
            player.Skills.SkillUp(ESkill.SHRED);
            player.GetPoint(EPoint.SKILL).Should().Be(0);

            // the seventh and eighth skills (their own option): a ward is anybody's and takes his points; he has no boost yet
            var theirs = (Pallasite.Game.Skills.PlayerSkills)player.Skills;
            theirs.Grant(ESkill.WARD_SWORD_SPIN);
            player.SetPoint(EPoint.SKILL, 1);
            theirs.SkillUp(ESkill.WARD_SWORD_SPIN);
            theirs.GetSkillLevel(ESkill.WARD_SWORD_SPIN).Should().Be((ESkillLevel)2);
            theirs.BoostOfPath().Should().Be(ESkill.UNKNOWN);
        });
    }

    /// <summary>Shred hurts and makes a monster bleed to death; the claw cuts its defence; on a player the bleeding never kills</summary>
    [Fact]
    public async Task HisSkills_HurtAMonster_BleedItToDeath_AndNeverBleedAPlayerToDeathAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Lycan.Enabled = true };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lobo3", "Lobo3", ct, EPlayerClassGendered.LYCAN_MALE);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Lobo3");
        await WearAsync(server, bot, player, TestServer.LycanClaw);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.SHRED, ESkillLevel.PERFECT_MASTER_P);
            player.Skills.SetLevel(ESkill.WOLF_CLAW, ESkillLevel.PERFECT_MASTER_P);
            player.NoSkillWaits = true;
        });
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        async Task UseAsync(ESkill skill)
        {
            await server.OnTheTickAsync(() => (dog.Health, player.Mana) = (1_000_000, 10_000)); // hurt, never killed by the blows
            await bot.SendAsync(new PlayerUseSkill { SkillId = (int)skill, TargetVid = (int)dog.Vid }, ct);
            await bot.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = skill }, ct);
            await bot.SyncAsync(ct);
        }

        var defence = dog.GetPoint(EPoint.DEFENCE_GRADE);
        await UseAsync(ESkill.WOLF_CLAW);
        dog.Health.Should().BeLessThan(1_000_000);
        dog.GetPoint(EPoint.DEFENCE_GRADE).Should().BeLessThan(defence);

        // 23 % a blow at the last level
        for (var i = 0; i < 100 && !dog.IsBleeding; i++) await UseAsync(ESkill.SHRED);
        dog.IsBleeding.Should().BeTrue();
        await server.OnTheTickAsync(() =>
        {
            dog.StartDamageOverTime(EDamageType.POISON, player, 1, 10, TimeSpan.FromSeconds(3)).Should().BeFalse("never both");
            dog.Health = 1;
        });
        await server.WaitOnTheTickAsync(() => dog.Dead, "the bleeding kills it", ct);

        // on a player: from a monster here, since nothing else may hurt him without a duel
        var biter = server.SpawnMonster(TestServer.WildDog, player.PositionX + 2000, player.PositionY);
        await server.OnTheTickAsync(() =>
        {
            player.Health = 10;
            player.StartBleeding(biter, 1000, 10, TimeSpan.FromSeconds(3)).Should().BeTrue();
        });
        await server.WaitOnTheTickAsync(() => player.Health == 1, "bitten down to 1", ct);
        await server.OnTheTickAsync(() => player.Dead.Should().BeFalse());
    }

    /// <summary>Wolf's Breath makes a monster faint, and the crimson soul's piercing is on his blows</summary>
    [Fact]
    public async Task HisBreathFaints_AndTheCrimsonSoulPiercesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Lycan.Enabled = true };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lobo5", "Lobo5", ct, EPlayerClassGendered.LYCAN_MALE);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Lobo5");
        await WearAsync(server, bot, player, TestServer.LycanClaw);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.WOLF_BREATH, ESkillLevel.PERFECT_MASTER_P);
            player.Skills.SetLevel(ESkill.CRIMSON_WOLF_SOUL, ESkillLevel.PERFECT_MASTER_P);
            player.NoSkillWaits = true;
        });
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        // 17 % a blow at the last level
        var fainted = false;
        for (var i = 0; i < 150 && !fainted; i++)
        {
            await server.OnTheTickAsync(() => (dog.Health, player.Mana) = (1_000_000, 10_000));
            await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.WOLF_BREATH, TargetVid = (int)dog.Vid }, ct);
            await bot.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = ESkill.WOLF_BREATH }, ct);
            await bot.SyncAsync(ct);
            await server.OnTheTickAsync(() => fainted = dog.IsStunned);
        }

        fainted.Should().BeTrue();

        // the points of piercing are what the soul gives: with INT 90 at the last level, the page's 11
        await server.OnTheTickAsync(() =>
        {
            player.AddPoint(EPoint.IQ, 88);
            player.GetPoint(EPoint.IQ).Should().Be(90u);
            player.Mana = 10_000;
        });
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.CRIMSON_WOLF_SOUL }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => player.GetPoint(EPoint.PENETRATE_PERCENTAGE).Should().Be(11u));

        // and a plain blow does pierce with them
        var pierced = false;
        for (var i = 0; i < 150 && !pierced; i++)
        {
            await server.OnTheTickAsync(() =>
            {
                dog.Health = 1_000_000;
                var before = dog.Health;
                dog.Damage(player, EDamageType.NORMAL, 100);
            });
            await bot.SyncAsync(ct);
            pierced = bot.PacketLog.Any(e => e.Packet is DamageInfo info && info.Vid == dog.Vid && info.DamageFlags.HasFlag(EDamageFlags.PIERCING));
        }

        pierced.Should().BeTrue();
    }

    /// <summary>
    /// The jump of Wolf Pounce, with nothing left of the walking budget: only a cast at a victim in reach gives it, and only towards that victim and
    /// not past it
    /// </summary>
    [Fact]
    public async Task ThePounce_JumpsOnlyToItsVictimAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Lycan.Enabled = true };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lobo6", "Lobo6", ct, EPlayerClassGendered.LYCAN_MALE);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Lobo6");
        await WearAsync(server, bot, player, TestServer.LycanClaw);
        var (x, y, drain) = (0, 0, 0);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.WOLF_POUNCE, ESkillLevel.PERFECT_MASTER_P);
            (player.Mana, player.NoSkillWaits) = (10_000, true);
            (x, y, drain) = (player.PositionX, player.PositionY, (int)(player.FootSpeed * 3000) + 200);
        });

        async Task<(int X, int Y)> MoveToAsync(int toX, int toY)
        {
            await bot.SendAsync(new CharacterMove { MovementType = CharacterMovementType.ATTACK, PositionX = toX, PositionY = toY }, ct);
            await bot.SyncAsync(ct);
            var at = (0, 0);
            await server.OnTheTickAsync(() => at = (player.PositionX, player.PositionY));
            return at;
        }

        var start = (x + drain, y);
        (await MoveToAsync(start.Item1, y)).Should().Be(start, "a standing character has three seconds saved");
        var dog = server.SpawnMonster(TestServer.WildDog, start.Item1 + 600, y);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.WOLF_POUNCE }, ct);
        (await MoveToAsync(start.Item1 + 600, y)).Should().Be(start, "no victim, no jump");

        var victim = (X: 0, Y: 0);
        await server.OnTheTickAsync(() => victim = (dog.PositionX, dog.PositionY));
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.WOLF_POUNCE, TargetVid = (int)dog.Vid }, ct);
        (await MoveToAsync(start.Item1, y + 700)).Should().Be(start, "not the way to the victim");
        (await MoveToAsync(victim.X + 180, victim.Y)).Should().Be(start, "past the victim");
        (await MoveToAsync(victim.X, victim.Y)).Should().Be(victim, "the jump itself");
    }

    /// <summary>A claw and his armour are his alone, no skill goes without a claw, and the bonuses for and against him count</summary>
    [Fact]
    public async Task HisEquipment_IsHisAlone_AndTheBonusesForAndAgainstHimCountAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Lycan.Enabled = true };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lobo7", "Lobo7", ct, EPlayerClassGendered.LYCAN_MALE);
        await using var _b = bot;
        var (other, _) = await server.EnterGameAsync("guerra7", "Guerra7", ct);
        await using var _o = other;
        var player = (PlayerEntity)server.Player("Lobo7");
        var warrior = (PlayerEntity)server.Player("Guerra7");
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.CRIMSON_WOLF_SOUL, ESkillLevel.PERFECT_MASTER_P);
            (player.NoSkillWaits, player.Mana) = (true, 10_000);
        });

        async Task<bool> SoulAsync()
        {
            await server.OnTheTickAsync(() => player.Mana = 10_000); // wearing brings it back within the maximum, less than the soul costs
            await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.CRIMSON_WOLF_SOUL }, ct);
            await bot.SyncAsync(ct);
            var on = false;
            await server.OnTheTickAsync(() => on = player.HasAffect((uint)ESkill.CRIMSON_WOLF_SOUL));
            return on;
        }

        (await SoulAsync()).Should().BeFalse("no claw");
        await WearAsync(server, bot, player, TestServer.LycanClaw);
        await WearAsync(server, bot, player, TestServer.LycanArmour);
        await WearAsync(server, other, warrior, TestServer.LycanClaw);
        await WearAsync(server, other, warrior, TestServer.LycanArmour);
        await WearAsync(server, other, warrior, TestServer.LycanBaneHelmet);
        (await SoulAsync()).Should().BeTrue();

        await server.OnTheTickAsync(() =>
        {
            player.Inventory.EquipmentWindow.Weapon!.ItemId.Should().Be(TestServer.LycanClaw);
            player.Inventory.EquipmentWindow.Body!.ItemId.Should().Be(TestServer.LycanArmour);
            warrior.Inventory.EquipmentWindow.Weapon.Should().BeNull("no other class wears a claw");
            warrior.Inventory.EquipmentWindow.Body.Should().BeNull("nor his armour");

            (warrior.GetPoint(EPoint.ATTACK_BONUS_LYCAN), warrior.GetPoint(EPoint.RESIST_CLAW), warrior.GetPoint(EPoint.RESIST_LYCAN)).Should().Be((50u, 20u, 10u));
            warrior.CalculateAttackBonus(player, 1000).Should().Be(1500); // strong against him
            player.CalculateAttackBonus(warrior, 1000).Should().Be(900); // his own blows meet the defence against Lycans
            player.WeaponResistPoint.Should().Be(EPoint.RESIST_CLAW);
        });

        // the armour's chance of bleeding, on a plain blow
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => dog.Health = 1_000_000);
        await bot.SendAsync(new Attack { Vid = dog.Vid }, ct);
        await server.WaitOnTheTickAsync(() => dog.IsBleeding, "a plain blow makes it bleed", ct);
    }

    /// <summary>The claw is asked of every hit, not only of the cast: taken off after it, the rest of the skill does not land</summary>
    [Fact]
    public async Task TheClawTakenOff_AfterTheCast_TheHitsDoNotLandAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Lycan.Enabled = true };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lobo9", "Lobo9", ct, EPlayerClassGendered.LYCAN_MALE);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Lobo9");
        await WearAsync(server, bot, player, TestServer.LycanClaw);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.SHRED, ESkillLevel.PERFECT_MASTER_P);
            (player.Mana, player.NoSkillWaits) = (10_000, true);
        });
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);
        await server.OnTheTickAsync(() => dog.Health = 1_000_000);

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.SHRED, TargetVid = (int)dog.Vid }, ct);
        await bot.SyncAsync(ct);
        var (window, position) = (default(Pallasite.API.Game.Types.Items.WindowType), (ushort)0);
        await server.OnTheTickAsync(() =>
        {
            var claw = player.Inventory.EquipmentWindow.Weapon!;
            (window, position) = (claw.Window, (ushort)claw.Position);
        });
        await bot.SendAsync(new ItemUse { Window = window, Position = position }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => player.Inventory.EquipmentWindow.Weapon.Should().BeNull());

        await bot.SendAsync(new Attack { Vid = dog.Vid, SkillMotion = ESkill.SHRED }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => dog.Health.Should().Be(1_000_000));
    }

    private static async Task WearAsync(TestServer server, HeadlessClient bot, PlayerEntity player, uint id)
    {
        var item = await server.GiveItemAsync(player, id);
        await bot.SendAsync(new ItemUse { Window = item.Window, Position = (ushort)item.Position }, TestContext.Current.CancellationToken);
        await bot.SyncAsync(TestContext.Current.CancellationToken);
    }

    /// <summary>A victim near by gives a short jump: what is left of the skill's reach cannot be spent later, not even towards it</summary>
    [Fact]
    public async Task ThePounce_AtANearVictim_GivesNoMoreThanTheWayToItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Lycan.Enabled = true };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lobo8", "Lobo8", ct, EPlayerClassGendered.LYCAN_MALE);
        await using var _b = bot;
        var player = (PlayerEntity)server.Player("Lobo8");
        await WearAsync(server, bot, player, TestServer.LycanClaw);
        var (x, y, drain) = (0, 0, 0);
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.WOLF_POUNCE, ESkillLevel.PERFECT_MASTER_P);
            (player.Mana, player.NoSkillWaits) = (10_000, true);
            (x, y, drain) = (player.PositionX, player.PositionY, (int)(player.FootSpeed * 3000) + 200);
        });
        var dog = server.SpawnMonster(TestServer.WildDog, x + 100, y);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, HeadlessClient.DefaultTimeout, ct);

        async Task<int> MoveToAsync(int to)
        {
            await bot.SendAsync(new CharacterMove { MovementType = CharacterMovementType.ATTACK, PositionX = to, PositionY = y }, ct);
            await bot.SyncAsync(ct);
            var at = 0;
            await server.OnTheTickAsync(() => at = player.PositionX);
            return at;
        }

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.WOLF_POUNCE, TargetVid = (int)dog.Vid }, ct);
        (await MoveToAsync(x - drain)).Should().Be(x - drain, "away from the victim, with the three seconds saved");
        (await MoveToAsync(x - drain + 700)).Should().Be(x - drain, "the way to it was short: no 800 left over");
    }

    /// <summary>The crimson soul ends whole when the SP runs out; the indigo one reaches the party</summary>
    [Fact]
    public async Task HisSouls_OneForHimselfOneForTheParty_Async()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer { GameSettings = o => o.Lycan.Enabled = true };
        await server.InitializeAsync();
        var (bot, _) = await server.EnterGameAsync("lobo4", "Lobo4", ct, EPlayerClassGendered.LYCAN_MALE);
        await using var _b = bot;
        var (friend, _) = await server.EnterGameAsync("amigo4", "Amigo4", ct, EPlayerClassGendered.WARRIOR_MALE);
        await using var _f = friend;
        var player = (PlayerEntity)server.Player("Lobo4");
        await WearAsync(server, bot, player, TestServer.LycanClaw);
        var warrior = (PlayerEntity)server.Player("Amigo4");

        await bot.SendAsync(new PartyInviteRequest { Vid = warrior.Vid }, ct);
        await friend.WaitForAsync<PartyInvite>(x => x.LeaderVid == player.Vid, HeadlessClient.DefaultTimeout, ct);
        await friend.SendAsync(new PartyInviteAnswer { LeaderVid = player.Vid, Accept = 1 }, ct);
        await server.WaitOnTheTickAsync(() => warrior.Party is not null && warrior.Party.Id == player.Party?.Id, "the party", ct);

        uint attack = 0, speed = 0, theirs = 0;
        await server.OnTheTickAsync(() =>
        {
            player.SetPoint(EPoint.LEVEL, 30);
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
            player.Skills.SetLevel(ESkill.CRIMSON_WOLF_SOUL, ESkillLevel.PERFECT_MASTER_P);
            player.Skills.SetLevel(ESkill.INDIGO_WOLF_SOUL, ESkillLevel.PERFECT_MASTER_P);
            (attack, speed) = (player.GetPoint(EPoint.ATTACK_GRADE), player.GetPoint(EPoint.ATTACK_SPEED));
            theirs = warrior.GetPoint(EPoint.ATTACK_SPEED);
            // the SP of a new character is under the price of the two souls at their last level
            player.Mana = 10_000;
        });

        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.INDIGO_WOLF_SOUL }, ct);
        await bot.SendAsync(new PlayerUseSkill { SkillId = (int)ESkill.CRIMSON_WOLF_SOUL }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() =>
        {
            player.GetPoint(EPoint.ATTACK_SPEED).Should().Be(speed + 25);
            warrior.GetPoint(EPoint.ATTACK_SPEED).Should().Be(theirs + 25, "he is in the party");
            warrior.HasAffect((uint)ESkill.CRIMSON_WOLF_SOUL).Should().BeFalse("that one is his own");
            player.GetPoint(EPoint.ATTACK_GRADE).Should().BeGreaterThan(attack);
            player.HasAffect((uint)ESkill.CRIMSON_WOLF_SOUL).Should().BeTrue();
            player.Mana = 0;
        });
        await server.WaitOnTheTickAsync(() => !player.HasAffect((uint)ESkill.CRIMSON_WOLF_SOUL), "no SP, no soul", ct);

        // the claw of another, or anything that cuts the defence, cuts a player's too
        await server.OnTheTickAsync(() =>
        {
            var defence = warrior.GetPoint(EPoint.DEFENCE_GRADE);
            warrior.CutDefence(1, TimeSpan.FromSeconds(10));
            warrior.GetPoint(EPoint.DEFENCE_GRADE).Should().Be(defence - 1);
        });
    }
}
