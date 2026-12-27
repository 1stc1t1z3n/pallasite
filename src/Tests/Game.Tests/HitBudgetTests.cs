using AwesomeAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.Game;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Skills;
using Pallasite.Game.World.Entities;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>
/// The budget of swings (<see cref="PlayerEntity.HitBudgetSize"/> swings, filled by one for each honest interval with 15 % on top): honest bots of every class
/// at the highest attack speed, on foot and in the saddle, on a line that delivers in bunches of 300 and 600 ms, are never refused by it; a client that
/// swings three times as fast, or that goes round five targets, is held to the honest rate. The motions are made up for these tests, with the times of the real ones
/// </summary>
public class HitBudgetTests(HitBudgetTests.Motions motions) : IClassFixture<HitBudgetTests.Motions>
{
    private const uint SWORD = 10, DAGGER = 1000, TWO_HANDED = 3000, BELL = 5000, FAN = 7000;

    /// <summary>A settings file from before, with the removed key, still binds: the key is ignored and the budget's keys read</summary>
    [Fact]
    public void ASettingsFileWithTheRemovedKey_StillBinds()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Game:Battle:SpeedHackLimitBonus"] = "50",
            ["Game:Battle:HitBudgetSwings"] = "7"
        }).Build();

        var options = config.GetSection("Game:Battle").Get<Pallasite.Game.Extensions.BattleOptions>();

        options.Should().NotBeNull();
        options!.HitBudgetSwings.Should().Be(7);
    }

    private sealed record Kind(string Name, EPlayerClassGendered Race, uint Weapon, int[] Foot, int[] Horse, int[] Hits);

    private static readonly Kind[] Kinds =
    [
        new("warrior sword", EPlayerClassGendered.WARRIOR_MALE, SWORD, [533, 543, 418, 1058], [777, 530, 511], [1, 1, 1, 1]),
        new("warrior two-handed", EPlayerClassGendered.WARRIOR_MALE, TWO_HANDED, [932, 846, 879, 1530], [701, 514, 534], [1, 1, 1, 1]),
        new("ninja sword", EPlayerClassGendered.NINJA_FEMALE, SWORD, [592, 509, 488, 1267], [792, 400, 499], [1, 1, 1, 1]),
        new("ninja dagger", EPlayerClassGendered.NINJA_FEMALE, DAGGER, [732, 636, 636, 667], [676, 557, 524], [1, 1, 1, 1]),
        new("sura sword", EPlayerClassGendered.SURA_MALE, SWORD, [667, 541, 479, 1267], [792, 479, 491], [1, 1, 1, 1]),
        new("shaman bell", EPlayerClassGendered.SHAMAN_FEMALE, BELL, [608, 533, 415, 1333], [730, 431, 440], [1, 1, 1, 1]),
        new("shaman fan", EPlayerClassGendered.SHAMAN_FEMALE, FAN, [749, 487, 515, 1167], [982, 679, 775], [1, 1, 1, 1]),
    ];

    public static TheoryData<string, bool, int, bool> Honest()
    {
        var data = new TheoryData<string, bool, int, bool>();
        foreach (var kind in Kinds)
        {
            foreach (var horse in new[] { false, true })
            {
                foreach (var bunch in new[] { 0, 300, 600 })
                {
                    data.Add(kind.Name, horse, bunch, false);
                    data.Add(kind.Name, horse, bunch, true); // cuts the slow fourth blow short: walks and starts the chain again
                }
            }
        }

        return data;
    }

    /// <summary>Ten minutes of game time: never one refusal by the budget</summary>
    [Theory]
    [MemberData(nameof(Honest))]
    public void AnHonestBot_IsNeverRefusedByTheBudget(string name, bool horse, int bunch, bool shortChain)
    {
        var kind = Kinds.Single(k => k.Name == name);
        using var world = World(mobs: 1);
        var player = Ready(world, kind, horse);

        var (_, dry) = Play(world, player, kind, horse, bunch, shortChain, Math.Max(1, 600_000), speedFactor: 1, targets: 1);

        dry.Should().Be(0);
        world.Connections[0].Closed.Should().BeFalse();
    }

    /// <summary>The same with a swing that hits five monsters: the budget counts swings, not victims</summary>
    [Theory]
    [InlineData("warrior sword", false, 600)]
    [InlineData("ninja dagger", true, 300)]
    [InlineData("shaman fan", false, 0)]
    public void AnHonestBot_HittingFiveMonstersAtOnce_IsNeverRefused(string name, bool horse, int bunch)
    {
        var kind = Kinds.Single(k => k.Name == name);
        using var world = World(mobs: 5);
        var player = Ready(world, kind, horse);

        var (_, dry) = Play(world, player, kind, horse, bunch, shortChain: false, 600_000, speedFactor: 1, targets: 5);

        dry.Should().Be(0);
    }

    /// <summary>A client that swings at three times the honest rate: over a minute, what lands is the honest rate with the 15 % and the budget's five</summary>
    [Theory]
    [InlineData("warrior sword")]
    [InlineData("ninja dagger")]
    [InlineData("shaman bell")]
    public void ASwingerAtThreeTimesTheRate_IsHeldToTheHonestRate(string name)
    {
        var kind = Kinds.Single(k => k.Name == name);
        using var world = World(mobs: 1);
        var player = Ready(world, kind, horse: false);
        var honestMs = player.HonestBlowMs();

        var (swings, dry) = Play(world, player, kind, horse: false, bunch: 0, shortChain: false, 60_000, speedFactor: 3, targets: 1);

        dry.Should().BePositive();
        var allowed = HitBudgetCeiling(honestMs, 60_000);
        swings.Should().BeLessThanOrEqualTo(allowed, "the budget lets through the honest rate, 15 % and its five");
        swings.Should().BeGreaterThan(allowed / 2, "and not less than that: it is the honest rate that lands");
    }

    /// <summary>A hit with no swing opened: it opens one itself and pays, so hits with no move at all are held to the same rate</summary>
    [Fact]
    public void HitsWithNoMove_AtThreeTimesTheRate_AreHeldToo()
    {
        var kind = Kinds[0];
        using var world = World(mobs: 1);
        var player = Ready(world, kind, horse: false);
        var honestMs = player.HonestBlowMs();

        var (swings, dry) = Play(world, player, kind, horse: false, bunch: 0, shortChain: false, 60_000, speedFactor: 3, targets: 1, sendMoves: false);

        dry.Should().BePositive();
        swings.Should().BeLessThanOrEqualTo(HitBudgetCeiling(honestMs, 60_000));
    }

    /// <summary>A client that goes round five monsters one hit at a time, 5 times the hits per second, with no moves: five hits are a swing, so it is held to the honest rate of a swing that hits five</summary>
    [Fact]
    public void GoingRoundFiveTargets_IsHeldToTheHonestRateOfASwingOnFive()
    {
        var kind = Kinds[0];
        using var world = World(mobs: 5);
        var player = Ready(world, kind, horse: false);
        var honestMs = player.HonestBlowMs();
        var mobs = world.Monsters;
        var hits = 0;
        var t = 0.0;
        var step = honestMs / 6; // each target is hit every 5/6 of the honest blow: fast, and over the one interval of the single check
        while (t < 60_000)
        {
            foreach (var mob in mobs)
            {
                var health = mob.Health;
                Pin(world, mobs, player);
                player.QueueForTheTick(new PlayerInbox.Item(new Attack { Vid = mob.Vid }, 0, 0));
                world.Tick(step / 5);
                t += step / 5;
                if (mob.Health < health) hits++;
            }
        }

        var ceiling = 5 * HitBudgetCeiling(honestMs, 60_000);
        hits.Should().BeLessThanOrEqualTo(ceiling, "five hits for each swing the honest rate pays");
        player.HitBudgetDryInLastMinute.Should().BePositive();
    }

    /// <summary>
    /// The chains of Combo 1 and 2 with fast blows from the fifth on: a player with the skill, five minutes with 10 % jitter, is never
    /// refused; the same pace without the skill runs dry
    /// </summary>
    [Theory]
    [InlineData(2, true, false)]
    [InlineData(1, true, false)]
    [InlineData(0, false, true)]
    [InlineData(2, false, true)] // learnt but switched off
    public async Task TheLongerChain_IsPaidAtItsOwnPace_OnlyWithTheComboAsync(int level, bool on, bool runsDry)
    {
        var kind = new Kind("ninja dagger", EPlayerClassGendered.NINJA_FEMALE, DAGGER, level == 1 ? [732, 636, 636, 300, 300] : [732, 636, 636, 300, 300, 667], [], [1, 1, 1, 1, 1, 1]);
        using var world = World(mobs: 1);
        var player = Ready(world, kind, horse: false);
        if (level > 0)
        {
            var skills = (PlayerSkills)player.Skills;
            await skills.LoadAsync(); // the entries of the passive skills
            skills.SetLevel(ESkill.COMBO, (ESkillLevel)level);
            ((int)skills.GetSkillLevel(ESkill.COMBO)).Should().Be(level);
            if (on) player.SetCombo(true);
        }

        // level 2 with daggers: ending on 8 (400) is the faster of the two
        world.Get<ComboSpeeds>().HonestStep(kind.Race, EWeaponType.DAGGER, comboLevel: 2).Should().Be(500);
        var (_, dry) = Play(world, player, kind, horse: false, bunch: 0, shortChain: false, 300_000, speedFactor: 1, targets: 1, jitter: true);

        (dry > 0).Should().Be(runsDry, $"dry {dry} times in a minute");
    }

    /// <summary>The Combo switched off just after a blow of the longer chain: the rest of that chain is not refused</summary>
    [Fact]
    public async Task TheLongerChain_SwitchedOffInTheMiddle_TheRestIsNotRefusedAsync()
    {
        int[] chain = [732, 636, 636, 300, 300, 667];
        var kind = new Kind("ninja dagger", EPlayerClassGendered.NINJA_FEMALE, DAGGER, chain, [], [1, 1, 1, 1, 1, 1]);
        using var world = World(mobs: 1);
        var player = await ReadyWithComboAsync(world, kind);

        for (var i = 0; i < 60 * chain.Length + 4; i++) Blow(i); // a minute and more of it, up to the fourth blow of a chain
        player.SetCombo(false);
        for (var i = 4; i < chain.Length; i++) Blow(i);

        player.HitBudgetDryInLastMinute.Should().Be(0);

        void Blow(int i)
        {
            player.OpenSwing();
            world.Tick(chain[i % chain.Length] * 100.0 / player.AttackSpeed);
        }
    }

    /// <summary>The time gone by before a switch is paid at the pace that was in force in it, not at the new one</summary>
    [Fact]
    public async Task ASwitch_PaysTheTimeBeforeItAtTheOldPaceAsync()
    {
        var kind = new Kind("ninja dagger", EPlayerClassGendered.NINJA_FEMALE, DAGGER, [732, 636, 636, 300, 300, 667], [], [1, 1, 1, 1, 1, 1]);
        using var world = World(mobs: 1);
        var player = await ReadyWithComboAsync(world, kind);
        var onMs = player.HonestBlowMs();
        for (var i = 0; i < PlayerEntity.HitBudgetSize; i++) player.OpenSwing(); // empty

        world.Tick(3.6 * onMs / PlayerEntity.HitBudgetMargin); // 3.6 swings at the longer chain's pace, 2.7 at the other
        player.SetCombo(false);
        (player.HonestBlowMs() > onMs).Should().BeTrue();
        for (var i = 0; i < 3; i++) player.OpenSwing();

        player.HitBudgetDryInLastMinute.Should().Be(0);
    }

    private static async Task<PlayerEntity> ReadyWithComboAsync(TickWorld world, Kind kind)
    {
        var player = Ready(world, kind, horse: false);
        var skills = (PlayerSkills)player.Skills;
        await skills.LoadAsync();
        skills.SetLevel(ESkill.COMBO, (ESkillLevel)2);
        player.SetCombo(true);
        player.FillHitBudget();
        return player;
    }

    /// <summary>The counter for the staff: it counts what ran dry in the last minute and forgets it after</summary>
    [Fact]
    public void TheDryCounter_CountsTheLastMinute()
    {
        var kind = Kinds[0];
        using var world = World(mobs: 1);
        var player = Ready(world, kind, horse: false);
        Play(world, player, kind, horse: false, bunch: 0, shortChain: false, 20_000, speedFactor: 3, targets: 1);
        player.HitBudgetDryInLastMinute.Should().BePositive();

        world.Tick(70_000);

        player.HitBudgetDryInLastMinute.Should().Be(0);
    }

    /// <summary>
    /// What a real client sent in a fight (a trial server read it from the connection, before the tick): per swing, the time of its COMBO move since the first, the
    /// move's argument, and the time since the move and the target number of each hit. Twenty swings each; 'over': the client was paced by an attack speed sum
    /// above the 170 the server counts, so its swings come faster than the budget is filled
    /// </summary>
    private static readonly (string Kind, bool Horse, int Speed, bool Over, string Data)[] Recordings =
    [
        // 1. Twenty sword swings into a group, attack speed 170
        ("warrior sword", false, 170, false, "0/14/103:0,103:1,117:2,135:3,147:4,159:5,159:6,164:7,170:8;316/15/133:4,133:8,133:7,133:5,133:6,144:3,169:2,183:1;641/16/111:1,138:2,149:3,170:4,179:5,179:6;887/17/382:2,382:4,382:5,382:6,382:3;1646/14/108:0,108:1,127:2,130:3,148:4,153:5,153:6,162:7,173:8;1956/15/133:4,133:8,133:7,134:5,134:6,156:3,173:2,227:1;2296/16/93:1,124:2,137:3,158:4,168:5,169:6;2529/17/386:2,387:4,387:5,387:6,388:3;3291/14/96:0,96:1,113:2,125:3,143:4,147:5,147:6,159:7,164:8;3595/15/130:4,131:8,131:7,133:5,133:6,150:3,173:2,185:1;3921/16/113:1,134:2,153:3,176:4,186:5,186:6;4176/17/390:2,391:4,391:5,391:6,391:3;4929/14/116:0,116:1,128:2,143:3,153:4,164:5,165:6,165:7,175:8;5240/15/128:4,128:8,128:7,137:5,138:6,143:3,165:2,179:1;5564/16/117:1,143:2,149:3,171:4,178:5,178:6;5810/17/394:2,395:4,395:5,395:6,395:3;6569/14/120:0,122:1,122:2,135:3,155:4,165:5,165:6,180:8,180:7;6882/15/133:4,133:8,133:7,133:5,133:6,151:3,170:2,184:1;7206/16/110:1,135:2,155:3,193:4,201:5,202:6;7454/17/395:2,395:4,395:5,396:6,396:3"),
        // 1. Twenty sword swings into a group, attack speed: 272
        ("warrior sword", false, 170, true, "0/14/73:0,73:1,76:2,76:3,76:4,88:5,99:6,104:7,104:8;197/15/78:7,78:8,81:6,90:5,101:3,105:2,106:4,114:0,114:1;397/16/72:0,73:1,73:4,78:2,85:3,94:5,111:6;552/17/244:5,245:3,245:6;1024/14/70:0,71:1,81:2,82:4,86:5,86:3,99:6,105:7,105:8;1220/15/85:7,85:6,85:8,93:5,104:3,112:2,112:4,115:0,116:1;1423/16/68:0,69:1,76:2,76:4,81:3,100:5,114:6;1584/17/245:5,246:3,246:6;2055/14/66:0,66:1,74:2,74:4,77:3,80:5,97:6,106:7,106:8;2246/15/84:7,84:6,84:8,93:5,101:3,108:2,109:4,117:0,117:1;2447/16/76:0,76:1,76:4,82:2,82:3,99:5,128:6;2609/17/239:5,239:3,240:6;3083/14/64:0,65:1,74:2,74:4,79:3,82:5,96:6,102:7,103:8;3277/15/83:7,83:8,87:6,96:5,100:3,106:2,106:4,116:0,116:1;3479/16/75:0,75:1,75:4,82:2,82:3,97:5,109:6;3635/17/244:5,244:3,244:6;4111/14/65:0,66:1,70:2,70:4,74:3,80:5,96:6,101:7,101:8;4300/15/82:7,82:8,96:6,97:5,102:3,110:2,111:4,120:0,120:1;4505/16/68:0,69:1,78:2,78:4,83:3,98:5,112:6;4668/17/245:5,245:3,245:6"),
        // 2. Twenty dagger blows of a ninja at one monster, attack speed 170
        ("ninja dagger", false, 170, false, "0/14/176:0;430/15/125:0;801/16/236:0;1178/17/113:0;1575/14/181:0;2008/15/132:0;2381/16/234:0;2758/17/116:0;3155/14/177:0;3587/15/136:0;3968/16/221:0;4339/17/115:0;4736/14/175:0;5163/15/139:0;5540/16/246:0;5958/17/131:0;6426/14/174:0;6837/15/134:0;7229/16/216:0;7617/17/107:0"),
        // 2. Twenty dagger blows of a ninja at one monster, attack speed: 278
        ("ninja dagger", false, 170, true, "0/14/108:0;263/15/91:0;494/16/137:0;734/17/69:0;978/14/97:0;1244/15/69:0;1464/16/138:0;1694/17/73:0;1938/14/105:0;2198/15/91:0;2432/16/137:0;2665/17/70:0;2935/14/82:0;3171/15/85:0;3399/16/156:0;3634/17/73:0;3884/14/106:0;4147/15/88:0;4376/16/141:0;4605/17/74:0"),
        // 3. Twenty sword swings from the saddle into a group, attack speed 170
        ("warrior sword", true, 170, false, "0/14/272:0,272:1,272:2,272:3,326:4,345:5;456/15/121:6,121:7,132:8,167:4;763/16/140:0,150:1,150:2,150:3,174:4,174:5;1064/14/305:0,305:1,306:2,306:3,348:4,352:5;1528/15/132:6,132:7,132:8,184:4;1832/16/114:0,114:1,114:2,114:3,180:5,183:4;2138/14/290:0,290:1,290:2,290:3,332:4,355:5;2594/15/130:6,131:7,137:8,181:4,196:5;2910/16/118:0,119:1,119:2,119:3,173:4,186:5;3217/14/284:0,284:1,284:2,284:3,342:4,349:5;3675/15/123:6,129:7,140:8,183:4;4003/16/109:0,109:1,109:2,110:3,157:4,176:5;4298/14/287:0,287:1,287:2,288:3,340:4,374:5;4755/15/126:6,127:7,141:8,186:4,193:5;5074/16/118:0,118:1,118:2,118:3,172:4,179:5;5372/14/335:0,335:1,336:2,336:3,336:4,370:5;5852/15/170:6,170:8,170:7;6194/16/99:0,99:1,99:2,99:3,169:4,169:5;6488/14/285:0,286:1,286:2,286:3,362:4,362:5;6974/15/118:6,119:7,137:8,166:4,168:5"),
        // 3. Twenty sword swings from the saddle into a group, attack speed: 272
        ("warrior sword", true, 170, true, "0/14/169:0,169:1,169:2,169:3,169:4,244:5;282/15/78:6,78:7,78:8,78:9,78:10;448/16/72:0,72:2,72:3,94:1,102:4;650/14/176:0,176:3,180:1,199:4,216:5;918/15/80:6,80:7,80:8,80:9,80:10;1198/16/67:0,69:1,69:3;1409/14/186:0,186:1,186:3,186:4,222:5;1677/15/91:6,91:7,91:8,91:9,91:10;1866/16/106:0,106:11,106:3,136:1;2048/14/178:0,178:11,178:3,193:1,210:4;2367/15/95:6,95:7,96:8,96:12,96:10,96:5;2634/16/27:0,27:11,27:3,63:1,99:4;2823/14/202:0,202:3,239:1,239:4,239:5;3108/15/76:6,76:7,76:8,76:13,76:12,76:10;3312/16/69:0,69:3,84:1,97:4,123:5;3500/14/181:0,181:3,202:1,211:4,238:5;3790/15/75:6,75:7,75:8,75:13,75:10;3987/16/74:0,75:3,86:1,97:4,121:5;4176/14/188:0,188:3,201:1,212:4,237:5;4463/15/74:6,74:7,74:8,74:10;4660/16/75:0,75:3,87:1,100:4,129:5"),
        // 4. Twenty sword swings into a group, stopped after the third for 1.6 s, attack speed 170
        ("warrior sword", false, 170, false, "0/14/100:0,100:1,100:2,100:3,126:4,126:5,149:6,157:7;314/15/127:8,127:7,128:4,128:6,136:5,173:1,176:3;629/16/104:1,104:3,151:4,152:5,167:6,208:7;886/17/377:4,378:6,378:5;2580/14/103:0,103:1,103:2,103:3,129:4,129:5,152:6,158:7;2908/15/138:8,139:7,139:6,139:4,139:5,185:1;3209/16/132:1,132:3,153:4,154:5,168:6,203:7;3456/17/391:4,391:6,391:5;4216/14/112:0,112:1,112:2,112:3,142:4,142:5,155:6,167:7;4534/15/123:6,123:8,123:7,134:4,134:5,192:1,192:3;4852/16/115:1,115:3,152:4,152:5,167:6,206:7;5105/17/381:4,382:6,382:5;5851/14/115:0,115:1,115:2,115:3,138:4,138:5,151:6,174:7;6164/15/130:8,130:7,130:6,145:4,146:5,177:1,184:3;6484/16/110:1,110:3,158:4,158:5,164:6,210:7;6732/17/394:4,395:6,395:5;7486/14/110:0,110:1,110:2,110:3,140:4,140:5,149:6,174:7;7802/15/144:8,144:7,145:6,145:4,145:5,190:1;8130/16/112:1,113:3,166:4,166:5,166:6,200:7;8371/17/388:4,388:6,388:5"),
        // 1. Twenty sword swings into a group, attack speed 100
        ("warrior sword", false, 100, false, "0/14/154:0,155:1,155:2,155:3,169:4,179:5,193:6,228:7,246:8;498/15/217:8,220:7,240:6,276:5,292:4,298:0,305:1,305:2;1048/16/181:0,182:1,182:2,182:3,191:4,223:5,258:6,299:7,322:8;1480/17/644:5,646:7,646:6;2752/14/184:0,184:1,184:2,184:3,199:4,215:5,235:6,262:7,280:8;3279/15/217:8,225:7,243:6,282:5,293:4,305:0,315:1,316:2;3830/16/180:0,180:1,180:2,180:3,192:4,220:5,255:6,294:7,323:8;4246/17/651:5,653:7,653:6;5513/14/192:0,193:1,193:2,193:3,213:4,219:5,234:6,268:7,286:8;6047/15/217:8,222:7,239:6,272:5,291:4,301:0,308:1,308:2,314:3;6594/16/185:0,186:1,186:2,186:3,188:4,222:5,257:6,302:7,323:8;7013/17/652:5,652:7,652:6;8282/14/195:0,195:1,195:2,196:3,210:4,222:5,234:6,269:7,284:8;8823/15/210:8,220:7,236:6,273:5,287:4,293:0,303:1,303:2,309:3;9361/16/189:0,189:1,189:2,189:3,196:4,224:5,262:6,305:7,321:8;9780/17/651:5,651:7,651:6;11060/14/184:0,184:1,184:2,184:3,206:4,216:5,231:6,264:7,281:8;11595/15/210:8,218:7,234:6,266:5,285:4,294:0,325:1,325:2,325:3;12146/16/198:4,198:0,198:1,198:2,198:3,222:5,246:6,285:7,362:8;12554/17/650:5,651:7,651:6"),
        // 3. Twenty sword swings from the saddle into a group, attack speed 100
        ("warrior sword", true, 100, false, "0/14/464:0,488:1,511:2,551:3,560:4;771/15/202:5,203:6,204:7,204:8,252:4,283:3;1303/16/190:0,191:1,221:2,242:3,261:4;1809/14/492:0,514:1,530:2,546:3,576:4;2590/15/199:5,199:6,199:7,208:8,250:4,289:3;3121/16/209:0,209:1,228:2,248:3,270:4;3630/14/480:0,498:1,519:2,546:3,581:4;4410/15/204:5,205:6,205:7,214:8,260:4,288:3;4960/16/189:0,190:1,221:2,242:3,269:4;5468/14/480:0,494:1,527:2,544:3,573:4;6247/15/206:5,208:6,208:7,213:8,257:4,293:3;6782/16/191:0,192:1,236:2,241:3,266:4;7293/14/490:0,502:1,522:2,570:3,571:4;8072/15/214:5,214:6,214:8,214:7,254:4,301:3;8609/16/191:0,192:1,227:2,240:3,263:4;9119/14/483:0,504:1,520:2,544:3,571:4;9906/15/193:5,193:6,193:7,197:8,243:4,274:3;10428/16/198:0,198:1,227:2,244:3,272:4;10940/14/485:0,499:1,522:2,555:3,584:4;11728/15/202:5,202:6,202:7,209:8,250:4,286:3"),
    ];

    public static TheoryData<int> RecordingNumbers()
    {
        var data = new TheoryData<int>();
        for (var i = 0; i < Recordings.Length; i++) data.Add(i);
        return data;
    }

    /// <summary>
    /// The recordings played again and again for ten minutes of game time, also on lines that bunch 300 and 600 ms: what a client paced by the speed the server
    /// counts sends is never refused by the budget; what a client paced by a higher sum sends runs it dry (the points packet sends the speed the server counts)
    /// </summary>
    [Theory]
    [MemberData(nameof(RecordingNumbers))]
    public void WhatTheRealClientSent_IsNeverRefused_WhenItIsPacedByTheServersSpeed(int number)
    {
        var (name, horse, speed, over, data) = Recordings[number];
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var bunch in new[] { 0, 300, 600 })
        {
            var kind = Kinds.Single(k => k.Name == name);
            using var world = World(mobs: 14);
            var player = Ready(world, kind, horse);
            player.AttackSpeed = (byte)speed;
            var swings = data.Split(';').Select(s => s.Split('/')).Select(p => (At: double.Parse(p[0], culture), Arg: byte.Parse(p[1], culture),
                Hits: p[2].Length == 0 ? [] : p[2].Split(',').Select(h => h.Split(':')).Select(h => (Delay: double.Parse(h[0], culture), Target: int.Parse(h[1], culture))).ToArray())).ToList();
            var cycle = swings[^1].At + swings[^1].At / (swings.Count - 1);
            var events = new List<(double At, int Order, object Packet)>();
            for (var offset = 0.0; offset < 600_000; offset += cycle)
            {
                foreach (var swing in swings)
                {
                    events.Add((offset + swing.At, 0, new CharacterMove { MovementType = CharacterMovementType.COMBO, Argument = swing.Arg, PositionX = player.PositionX, PositionY = player.PositionY }));
                    foreach (var hit in swing.Hits) events.Add((offset + swing.At + hit.Delay, 1, new Attack { Vid = world.Monsters[hit.Target].Vid }));
                }
            }

            var (_, dry) = Deliver(world, player, events, bunch, targets: 14);

            if (over) dry.Should().BePositive($"bunch {bunch}: paced by a sum above what the server counts");
            else dry.Should().Be(0, $"bunch {bunch}");
        }
    }

    private static int HitBudgetCeiling(double honestMs, double durationMs) =>
        (int)(PlayerEntity.HitBudgetSize + durationMs * PlayerEntity.HitBudgetMargin / honestMs) + 2;

    private static void Pin(TickWorld world, IReadOnlyList<MonsterEntity> mobs, PlayerEntity player)
    {
        foreach (var mob in mobs)
        {
            mob.Health = 1_000_000_000;
            mob.Stop();
            CombatTickTests.NextTo(mob, player);
        }
    }

    /// <summary>
    /// The bot plays <paramref name="durationMs"/> of game time: at the start of each blow (the chain of four, or of three when it cuts the slow fourth short) a COMBO move,
    /// then the blow's hits on each of <paramref name="targets"/>; everything it sends arrives in bunches of <paramref name="bunch"/> ms. Returns the swings that
    /// landed a hit and how often the budget ran dry
    /// </summary>
    private static (int Swings, int Dry) Play(TickWorld world, PlayerEntity player, Kind kind, bool horse, int bunch, bool shortChain, double durationMs,
        double speedFactor, int targets, bool sendMoves = true, bool jitter = false)
    {
        var chain = horse ? kind.Horse : kind.Foot;
        var blows = shortChain || horse ? Math.Min(3, chain.Length) : chain.Length;
        var mobs = world.Monsters;
        var events = new List<(double At, int Order, object Packet)>();
        var swings = 0;
        var t = 0.0;
        for (var i = 0; t < durationMs; i++)
        {
            var blow = i % blows;
            var ms = chain[blow] * 100.0 / player.AttackSpeed / speedFactor * (jitter ? 0.9 + i * 37 % 101 / 500.0 : 1); // a fixed spread of 90 to 110 %
            var hits = horse ? 1 : kind.Hits[blow];
            if (sendMoves) events.Add((t, 0, new CharacterMove { MovementType = CharacterMovementType.COMBO, Argument = (byte)(14 + blow), PositionX = player.PositionX, PositionY = player.PositionY }));
            for (var h = 0; h < hits; h++)
            {
                foreach (var mob in mobs.Take(targets)) events.Add((t + ms * (h == 0 ? 0.35 : 0.9) * (hits == 1 ? 1 : 0.6), 1, new Attack { Vid = mob.Vid }));
            }

            t += ms;
            swings++;
        }

        var (landed, dry) = Deliver(world, player, events, bunch, targets);
        return (swings == 0 ? 0 : landed, dry);
    }

    /// <summary>The packets arrive at their times (in bunches of <paramref name="bunch"/> ms); returns the ticks that landed a hit and how often the budget ran dry</summary>
    private static (int Landed, int Dry) Deliver(TickWorld world, PlayerEntity player, List<(double At, int Order, object Packet)> events, int bunch, int targets)
    {
        var mobs = world.Monsters;
        var arrivals = events.OrderBy(e => e.At).ThenBy(e => e.Order)
            .Select(e => (At: bunch == 0 ? e.At : Math.Ceiling(e.At / bunch) * bunch, e.Packet)).ToList();
        var now = 0.0;
        var landed = 0;
        var dry = 0;
        foreach (var group in arrivals.GroupBy(a => a.At))
        {
            Pin(world, mobs, player);
            player.Health = int.MaxValue;
            var before = mobs.Take(targets).Sum(m => 1_000_000_000L - m.Health);
            foreach (var (_, packet) in group) player.QueueForTheTick(new PlayerInbox.Item((Pallasite.Networking.IPacketSerializable)packet, 0, 0));
            world.Tick(group.Key - now);
            now = group.Key;
            if (mobs.Take(targets).Sum(m => 1_000_000_000L - m.Health) > before) landed++;
            dry = Math.Max(dry, player.HitBudgetDryInLastMinute);
        }

        return (landed, dry);
    }

    private TickWorld World(int mobs)
    {
        var world = new TickWorld(mobs: mobs, players: 1, data: motions.Files, items: Items(), firstPlayerId: 1000);
        world.GiveRows(); // the kick is on (Game:Battle:FastAttacksToKick, 50): an honest player is never closed
#pragma warning disable VSTHRD002 // a test's setup, before any tick
        world.Get<ComboSpeeds>().LoadAsync(TestContext.Current.CancellationToken).GetAwaiter().GetResult();
#pragma warning restore VSTHRD002
        return world;
    }

    private static PlayerEntity Ready(TickWorld world, Kind kind, bool horse)
    {
        var player = world.Players[0];
        player.Player.PlayerClass = kind.Race;
        var bag = (Inventory)player.Inventory;
        var position = (ushort)(bag.Size + (long)EquipmentSlot.WEAPON);
        var item = new ItemInstance { Id = Guid.NewGuid(), PlayerId = player.Player.Id, ItemId = kind.Weapon, Count = 1, Window = WindowType.INVENTORY, Position = position };
        bag.SetEquipment(item, position);
        player.Health = int.MaxValue;
        player.AttackSpeed = 170;
        if (horse)
        {
            player.GiveHorse(15);
            player.GetOnHorse(anywhere: true).Should().BeNull();
        }

        Pin(world, world.Monsters, player);
        world.Tick(1000);
        return player;
    }

    private static TickAllocationTests.Protos Items() => new(
        Weapon(SWORD, EWeaponType.SWORD), Weapon(DAGGER, EWeaponType.DAGGER), Weapon(TWO_HANDED, EWeaponType.TWO_HANDED),
        Weapon(BELL, EWeaponType.BELL), Weapon(FAN, EWeaponType.FAN));

    private static ItemData Weapon(uint vnum, EWeaponType type) => new()
    {
        Id = vnum, Size = 1, Type = (byte)EItemType.WEAPON, Subtype = (byte)type,
        WearFlags = (uint)EWearFlags.WEAPON, Values = [0, 0, 0, 10, 20, 0],
    };

    /// <summary>Motions made up for these tests, with the DirectInputTime of each blow as the real ones</summary>
    public sealed class Motions : IDisposable
    {
        private readonly string _root = Directory.CreateTempSubdirectory("qc-budget-").FullName;

        public Motions()
        {
            Write("warrior", "onehand_sword", [533, 543, 418, 1058], [777, 530, 511]);
            Write("warrior", "twohand_sword", [932, 846, 879, 1530], [701, 514, 534]);
            Write("assassin", "onehand_sword", [592, 509, 488, 1267], [792, 400, 499]);
            Write("assassin", "dualhand_sword", [732, 636, 636, 667, 300, 300, 300, 400], [676, 557, 524]); // 5 to 8: faster than any of the first three
            Write("sura", "onehand_sword", [667, 541, 479, 1267], [792, 479, 491]);
            Write("shaman", "bell", [608, 533, 415, 1333], [730, 431, 440]);
            Write("shaman", "fan", [749, 487, 515, 1167], [982, 679, 775]);
            Files = new PhysicalFileProvider(_root);
        }

        public PhysicalFileProvider Files { get; }

        private void Write(string race, string mode, int[] foot, int[] horse)
        {
            Folder($"pc/{race}/{mode}", foot);
            Folder($"pc/{race}/horse_{mode}", horse);
        }

        private void Folder(string folder, int[] times)
        {
            Directory.CreateDirectory(Path.Combine(_root, folder));
            for (var i = 0; i < times.Length; i++)
            {
                File.WriteAllText(Path.Combine(_root, folder, $"combo_{i + 1:00}.msa"),
                    $"ScriptType MotionData\nMotionDuration 1.0\nGroup ComboInputData\n{{\n    PreInputTime 0.1\n    DirectInputTime {times[i] / 1000.0:0.000}\n}}\n");
            }
        }

        public void Dispose()
        {
            Files.Dispose();
            Directory.Delete(_root, recursive: true);
        }
    }
}
