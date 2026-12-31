using AwesomeAssertions;
using Pallasite.API;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>The books of the Leadership, the Combo, the languages and the Mining: who reads which, what a read costs and gives, and the longer attack chain</summary>
public sealed class SupportBookTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private static string Row(int id, string name, int max) =>
        $"{id}\t{name}\t0\t1\t{max}\t0\tNONE\t0\t0\t0\t0\t0\t0\t0\t\t\tNONE\t0\t0\t\t0\t0\tNORMAL\t1\t1\t0\t0";

    private static TestServer NewServer() => new() { SkillRows = [Row(121, "Leadership", 40), Row(122, "Combo", 2), Row(124, "Mining", 40)] };

    private static async Task<(HeadlessClient Bot, PlayerEntity Player)> EnterAsync(TestServer server, string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync(name, name, ct);
        var player = (PlayerEntity)server.Player(name);
        await server.OnTheTickAsync(() =>
        {
            player.Player.Level = 5; // a skill group is chosen from level 5
            player.Player.Experience = 100_000;
            player.Skills.SetSkillGroup(ESkillGroup.BRANCH_A);
        });
        return (bot, player);
    }

    /// <summary>Gives a book and uses it; the text the server answers with, and whether the book was used up</summary>
    private static async Task<bool> ReadAsync(TestServer server, HeadlessClient bot, PlayerEntity player, uint book, Text answer, CancellationToken ct,
        bool sure = true, params object[] args)
    {
        await server.OnTheTickAsync(() =>
        {
            foreach (var id in new[] { ESkill.LEADERSHIP, ESkill.COMBO, ESkill.MINING, ESkill.LANGUAGE_CHUNJO, ESkill.LANGUAGE_JINNO })
            {
                if (player.Skills[id] is Pallasite.API.Game.Skills.Skill skill) skill.NextReadTime = 0; // the wait is its own test
            }

            if (sure) player.AddAffect(PlayerSkills.BookReadBonusAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true);
        });
        var item = await server.GiveItemAsync(player, book);
        var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == book, Timeout, ct);
        var said = bot.WaitForAsync<ChatOutcoming>(m => m.Message == answer.Format(Language.Pt, args), Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        await said;
        var used = false;
        for (var i = 0; i < 50 && !used; i++)
        {
            await server.OnTheTickAsync(() => used = !player.Inventory.Items.Contains(item));
            // the line of a read goes out before the book leaves the bag (it goes with the commit): wait for that, on a failure too
            if (answer != Texts.Skills.Learned && answer != Texts.Skills.BookRead && answer != Texts.Skills.BookFailed) break;
            if (!used) await Task.Delay(100, ct);
        }

        return used;
    }

    private static int Level(PlayerEntity player, ESkill skill) => (int)(player.Skills[skill]?.Level ?? ESkillLevel.UNLEARNED);

    [Fact]
    public async Task TheComboBooks_GiveLevelOneFromLevel30_AndTwoFrom50_AndTheLongerChainHitsAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, player) = await EnterAsync(server, "Combista", ct);
        await using var _ = bot;

        await server.OnTheTickAsync(() => player.Player.Level = 29);
        (await ReadAsync(server, bot, player, TestServer.ComboBook, Texts.Skills.BookNeedsLevel, ct, args: 30)).Should().BeFalse();
        Level(player, ESkill.COMBO).Should().Be(0);

        await server.OnTheTickAsync(() => player.Player.Level = 30);
        // the chance is the book's first value: this one's is 100, the dice at their worst and no scroll
        await server.OnTheTickAsync(() => player.Random = new LowRandom());
        (await ReadAsync(server, bot, player, TestServer.ComboBook + 1, Texts.Skills.Learned, ct, sure: false)).Should().BeTrue();
        Level(player, ESkill.COMBO).Should().Be(1);
        (await ReadAsync(server, bot, player, TestServer.ComboBook, Texts.Skills.BookNeedsLevel, ct, args: 50)).Should().BeFalse();

        await server.OnTheTickAsync(() => player.Player.Level = 50);
        (await ReadAsync(server, bot, player, TestServer.ComboBook + 2, Texts.Skills.Learned, ct)).Should().BeTrue();
        Level(player, ESkill.COMBO).Should().Be(2);
        (await ReadAsync(server, bot, player, TestServer.ComboBook, Texts.Skills.CannotLearn, ct)).Should().BeFalse("two is the most");

        // no points into it, and the levels of its books cost no support points
        await server.OnTheTickAsync(() => ((PlayerSkills)player.Skills).SupportPointsLeft().Should().Be(41));

        // the chain of level 2: two blows more before the last, each announced and hit, at the honest pace
        var dog = server.SpawnMonster(TestServer.WildDog, player.PositionX + 100, player.PositionY);
        await bot.WaitForAsync<SpawnCharacter>(s => s.Vid == dog.Vid, Timeout, ct);
        for (byte blow = 0; blow < 6; blow++)
        {
            await server.OnTheTickAsync(() =>
            {
                dog.Health = 1_000_000_000;
                player.Health = player.GetPoint(EPoint.MAX_HP);
            });
            await bot.SendAsync(new CharacterMove { MovementType = CharacterMovementType.COMBO, Argument = (byte)(14 + blow), PositionX = player.PositionX, PositionY = player.PositionY }, ct);
            await bot.SendAsync(new Attack { Vid = dog.Vid }, ct);
            await Task.Delay(900, ct);
        }

        await bot.SyncAsync(ct);
        bot.PacketLog.Count(e => !e.Sent && e.Packet is DamageInfo d && d.Vid == dog.Vid).Should().Be(6);
    }

    [Fact]
    public async Task TheLeadershipBooks_GoByGrade_AndAFailedReadUsesTheBookAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, player) = await EnterAsync(server, "Lider", ct);
        await using var _ = bot;
        await server.OnTheTickAsync(() => player.Player.Level = 60);
        const uint SunZi = TestServer.LeadershipBook, WuZi = SunZi + 1, WeiLiaoZi = SunZi + 2;

        // no skill path chosen yet: refused, the book and the experience kept
        await server.OnTheTickAsync(() => player.Player.SkillGroup = ESkillGroup.UNKNOWN);
        var untouched = player.Player.Experience;
        (await ReadAsync(server, bot, player, SunZi, Texts.Skills.CannotLearn, ct)).Should().BeFalse();
        player.Player.Experience.Should().Be(untouched);
        await server.OnTheTickAsync(() => player.Player.SkillGroup = ESkillGroup.BRANCH_A);

        (await ReadAsync(server, bot, player, WuZi, Texts.Skills.WrongBookGrade, ct)).Should().BeFalse();
        (await ReadAsync(server, bot, player, SunZi, Texts.Skills.Learned, ct)).Should().BeTrue();
        Level(player, ESkill.LEADERSHIP).Should().Be(1);

        // the wait holds the next book
        var again = await server.GiveItemAsync(player, SunZi);
        var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == SunZi, Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        await bot.SyncAsync(ct);
        await server.OnTheTickAsync(() => player.Inventory.Items.Should().Contain(again, "the wait is not over"));

        await server.OnTheTickAsync(() => player.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)19));
        (await ReadAsync(server, bot, player, SunZi, Texts.Skills.Learned, ct)).Should().BeTrue();
        Level(player, ESkill.LEADERSHIP).Should().Be(20, "M1");
        (await ReadAsync(server, bot, player, SunZi, Texts.Skills.WrongBookGrade, ct)).Should().BeFalse();
        (await ReadAsync(server, bot, player, WuZi, Texts.Skills.Learned, ct)).Should().BeTrue();
        Level(player, ESkill.LEADERSHIP).Should().Be(21, "M1 takes one successful read");

        await server.OnTheTickAsync(() =>
        {
            player.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)30);
            ((Pallasite.API.Game.Skills.Skill)player.Skills[ESkill.LEADERSHIP]!).ReadsRequired = 0; // set by hand: the count of G1 starts again
        });
        (await ReadAsync(server, bot, player, WuZi, Texts.Skills.WrongBookGrade, ct)).Should().BeFalse();
        (await ReadAsync(server, bot, player, WeiLiaoZi, Texts.Skills.BookRead, ct, args: 10u)).Should().BeTrue("G1 takes eleven");
        Level(player, ESkill.LEADERSHIP).Should().Be(30);

        // at the top no book of any grade has anything left to teach: kept, and no experience taken
        await server.OnTheTickAsync(() => player.Skills.SetLevel(ESkill.LEADERSHIP, ESkillLevel.PERFECT_MASTER_P));
        foreach (var book in new[] { SunZi, WuZi, WeiLiaoZi })
        {
            var experience = player.Player.Experience;
            (await ReadAsync(server, bot, player, book, Texts.Skills.CannotLearn, ct)).Should().BeFalse();
            player.Player.Experience.Should().Be(experience);
        }

        await server.OnTheTickAsync(() => player.Skills.SetLevel(ESkill.LEADERSHIP, (ESkillLevel)30));

        // transformed: refused, the book kept
        await server.OnTheTickAsync(() => player.StaffForm(TestServer.WildDog).Should().BeNull());
        (await ReadAsync(server, bot, player, WeiLiaoZi, Texts.Polymorph.NotNow, ct)).Should().BeFalse();
        await server.OnTheTickAsync(() => player.EndForm());

        // the scroll that lifts the wait works for these books too
        await server.OnTheTickAsync(() =>
        {
            ((Pallasite.API.Game.Skills.Skill)player.Skills[ESkill.LEADERSHIP]!).NextReadTime = int.MaxValue;
            player.AddAffect(PlayerSkills.NoBookDelayAffect, EApplyType.NONE, 0, 0, 3600, 0, evenIfZero: true);
        });
        var skipped = await server.GiveItemAsync(player, WeiLiaoZi);
        var skippedSlot = await bot.WaitForAsync<SetItem>(i => i.ItemId == WeiLiaoZi, Timeout, ct);
        var lifted = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Skills.ScrollSkipsWait.Format(Language.Pt), Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = skippedSlot.Window, Position = skippedSlot.Position }, ct);
        await lifted;
        await server.WaitOnTheTickAsync(() => !player.Inventory.Items.Contains(skipped), "the book is used up", ct);

        // a read that fails: the dice are loaded, the book is gone all the same
        await server.OnTheTickAsync(() => player.Random = new LowRandom());
        (await ReadFailingAsync(server, bot, player, WeiLiaoZi, ct)).Should().BeTrue();
        Level(player, ESkill.LEADERSHIP).Should().Be(30);
    }

    [Fact]
    public async Task TheLanguageBooks_CostExperience_HaveTheirChanceAndAWaitForEachLanguageAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = new TestServer
        {
            SkillRows = [Row(126, "Shinsoo", 40), Row(127, "Chunjo", 40), Row(128, "Jinno", 40)],
        };
        await server.InitializeAsync();
        var (bot, player) = await EnterAsync(server, "Poliglota", ct);
        await using var _ = bot;
        const uint Shinsoo = TestServer.LanguageBook, Chunjo = Shinsoo + 1, Jinno = Shinsoo + 2;
        Task RollAsync(int roll) => server.OnTheTickAsync(() => player.Random = new FixedRandom(roll));
        Pallasite.API.Game.Skills.Skill Of(ESkill skill) => (Pallasite.API.Game.Skills.Skill)player.Skills[skill]!;
        await server.OnTheTickAsync(() =>
        {
            player.Empire = EEmpire.SHINSOO;
            player.Player.Level = 3; // below the test table's last level, where no experience is asked for
            player.Player.SkillGroup = ESkillGroup.UNKNOWN;
        });

        // refused and kept, with the experience: no skill school, then the own kingdom's
        (await ReadAsync(server, bot, player, Chunjo, Texts.Skills.CannotLearn, ct, sure: false)).Should().BeFalse();
        await server.OnTheTickAsync(() => player.Player.SkillGroup = ESkillGroup.BRANCH_A);
        (await ReadAsync(server, bot, player, Shinsoo, Texts.Skills.OwnLanguage, ct, sure: false)).Should().BeFalse();
        player.Player.Experience.Should().Be(100_000);

        // the book's second value: 50 in a hundred. A failed read uses the book, takes the experience and sets the wait all the same
        await RollAsync(50);
        var before = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        (await ReadAsync(server, bot, player, Chunjo, Texts.Skills.BookFailed, ct, sure: false)).Should().BeTrue();
        player.Player.Experience.Should().Be(80_000);
        ((long)Of(ESkill.LANGUAGE_CHUNJO).NextReadTime - before).Should().BeInRange(18 * 3600, 30 * 3600 + 60);
        Of(ESkill.LANGUAGE_JINNO).NextReadTime.Should().Be(0, "each language waits by itself");

        // the wait holds the next book of that language
        var held = await server.GiveItemAsync(player, Chunjo);
        var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == Chunjo, Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        await bot.SyncAsync(ct);
        (await server.ReadAsync(() => (player.Inventory.Items.Contains(held), player.Player.Experience))).Should().Be((true, 80_000u));

        await RollAsync(51);
        (await ReadAsync(server, bot, player, Chunjo, Texts.Skills.Learned, ct, sure: false)).Should().BeTrue();
        Level(player, ESkill.LANGUAGE_CHUNJO).Should().Be(1);

        // a book with no chance of its own: 35 in a hundred
        await RollAsync(65);
        (await ReadAsync(server, bot, player, Jinno, Texts.Skills.BookFailed, ct, sure: false)).Should().BeTrue();
        await RollAsync(66);
        (await ReadAsync(server, bot, player, Jinno, Texts.Skills.Learned, ct, sure: false)).Should().BeTrue();

        // the reading bonus: the worst roll succeeds
        await server.OnTheTickAsync(() => (player.Random, player.Player.Experience) = (new LowRandom(), 100_000));
        (await ReadAsync(server, bot, player, Jinno, Texts.Skills.Learned, ct)).Should().BeTrue();
        Level(player, ESkill.LANGUAGE_JINNO).Should().Be(2);

        await server.OnTheTickAsync(() => player.Player.Experience = 19_999);
        (await ReadAsync(server, bot, player, Chunjo, Texts.Skills.NotEnoughExperience, ct)).Should().BeFalse();

        await server.OnTheTickAsync(() =>
        {
            player.Player.Experience = 100_000;
            player.StaffForm(TestServer.WildDog).Should().BeNull();
        });
        (await ReadAsync(server, bot, player, Chunjo, Texts.Polymorph.NotNow, ct)).Should().BeFalse();
        await server.OnTheTickAsync(() =>
        {
            player.EndForm();
            player.Skills.SetLevel(ESkill.LANGUAGE_CHUNJO, ESkillLevel.MASTER_M1);
        });
        (await ReadAsync(server, bot, player, Chunjo, Texts.Skills.CannotLearn, ct)).Should().BeFalse("understood in full");
        player.Player.Experience.Should().Be(100_000);
    }

    [Fact]
    public async Task TheMiningGuide_GivesOneLevelASuccess_AndTakesNoExperienceAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var server = NewServer();
        await server.InitializeAsync();
        var (bot, player) = await EnterAsync(server, "Mineiro", ct);
        await using var _ = bot;
        const uint Guide = TestServer.MiningGuide;
        Task RollAsync(int roll) => server.OnTheTickAsync(() => player.Random = new FixedRandom(roll));
        await server.OnTheTickAsync(() => player.Player.Level = 3); // below the test table's last level, where no experience is asked for

        // half the time, from level 0
        await RollAsync(51);
        (await ReadAsync(server, bot, player, Guide, Texts.Skills.Learned, ct, sure: false)).Should().BeTrue();
        Level(player, ESkill.MINING).Should().Be(1);
        player.Player.Experience.Should().Be(100_000, "it is asked for, not taken");

        await RollAsync(50);
        (await ReadAsync(server, bot, player, Guide, Texts.Skills.BookFailed, ct, sure: false)).Should().BeTrue("a failed read uses the guide up too");
        Level(player, ESkill.MINING).Should().Be(1);

        // three in four with the reading scroll
        await RollAsync(26);
        (await ReadAsync(server, bot, player, Guide, Texts.Skills.Learned, ct)).Should().BeTrue();
        Level(player, ESkill.MINING).Should().Be(2);

        // past M1 still one level a success, not a count of reads
        await server.OnTheTickAsync(() => player.Skills.SetLevel(ESkill.MINING, (ESkillLevel)25));
        await RollAsync(51);
        (await ReadAsync(server, bot, player, Guide, Texts.Skills.Learned, ct, sure: false)).Should().BeTrue();
        (await ReadAsync(server, bot, player, Guide, Texts.Skills.Learned, ct, sure: false)).Should().BeTrue();
        Level(player, ESkill.MINING).Should().Be(27);

        await server.OnTheTickAsync(() => player.Player.Experience = 19_999);
        (await ReadAsync(server, bot, player, Guide, Texts.Skills.NotEnoughExperience, ct)).Should().BeFalse();

        await server.OnTheTickAsync(() =>
        {
            player.Player.Experience = 100_000;
            player.Skills.SetLevel(ESkill.MINING, ESkillLevel.PERFECT_MASTER_P);
        });
        (await ReadAsync(server, bot, player, Guide, Texts.Skills.CannotLearn, ct)).Should().BeFalse("forty is the most");
    }

    private sealed class FixedRandom(int roll) : Random
    {
        public override int Next(int minValue, int maxValue) => Math.Clamp(roll, minValue, maxValue - 1);
    }

    private sealed class LowRandom : Random
    {
        public override int Next(int minValue, int maxValue) => minValue;
    }

    private static async Task<bool> ReadFailingAsync(TestServer server, HeadlessClient bot, PlayerEntity player, uint book, CancellationToken ct)
    {
        await server.OnTheTickAsync(() => ((Pallasite.API.Game.Skills.Skill)player.Skills[ESkill.LEADERSHIP]!).NextReadTime = 0);
        var item = await server.GiveItemAsync(player, book);
        var slot = await bot.WaitForAsync<SetItem>(i => i.ItemId == book, Timeout, ct);
        var said = bot.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Skills.BookFailed.Format(Language.Pt), Timeout, ct);
        await bot.SendAsync(new ItemUse { Window = slot.Window, Position = slot.Position }, ct);
        await said;
        await server.WaitOnTheTickAsync(() => !player.Inventory.Items.Contains(item), "the book is used up", ct);
        return true;
    }
}
