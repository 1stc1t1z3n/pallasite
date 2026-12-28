using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Exchange;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// Who is told of a hidden player (docs/design/visibility.md): a player who may not see him gets no packet with his place, target or name, in each way:
/// the map entry, the view update, the party, the target, the whisper and the rest. One scene: A is the one who hides, B a player near, P in A's party.
/// </summary>
public sealed class HiddenPlayerTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private sealed class Scene(HeadlessClient a, HeadlessClient b, PlayerEntity pa, PlayerEntity pb) : IAsyncDisposable
    {
        public HeadlessClient A { get; } = a;
        public HeadlessClient B { get; } = b;
        public PlayerEntity PlayerA { get; } = pa;
        public PlayerEntity PlayerB { get; } = pb;

        public async ValueTask DisposeAsync()
        {
            await A.DisposeAsync();
            await B.DisposeAsync();
        }
    }

    private async Task<Scene> SceneAsync(string name, CancellationToken ct)
    {
        var (a, _) = await server.EnterGameAsync("h" + name + "a", "H" + name + "A", ct);
        var (b, _) = await server.EnterGameAsync("h" + name + "b", "H" + name + "B", ct);
        var pa = (PlayerEntity)server.Player("H" + name + "A");
        var pb = (PlayerEntity)server.Player("H" + name + "B");
        await b.WaitForAsync<SpawnCharacter>(s => s.Vid == pa.Vid, Timeout, ct);
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == pb.Vid, Timeout, ct);
        return new Scene(a, b, pa, pb);
    }

    /// <summary>A duel between the two, so that a hit between players is allowed (a hit outside one is refused before it lands)</summary>
    private static async Task DuelAsync(Scene s, CancellationToken ct)
    {
        await s.A.ChatAsync("/pvp " + s.PlayerB.Name, ct);
        await s.B.WaitForAsync<Pvp>(p => p.Mode == 1, Timeout, ct);
        await s.B.ChatAsync("/pvp " + s.PlayerA.Name, ct);
        await s.A.WaitForAsync<Pvp>(p => p.Mode == 2, Timeout, ct);
    }

    private Task HideAsync(PlayerEntity player) => server.OnTheTickAsync(() =>
        player.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true));

    private async Task<int> HiddenFromAsync(Scene s, CancellationToken ct)
    {
        await HideAsync(s.PlayerA);
        await s.B.WaitForAsync<RemoveCharacter>(r => r.Vid == s.PlayerA.Vid, Timeout, ct);
        return s.B.PacketLog.Count;
    }

    /// <summary>What the client got from the log position on that carries the vid of the player (a field of any packet that names a character)</summary>
    private static List<object> Naming(HeadlessClient bot, int from, uint vid) =>
        bot.PacketLog.Skip(from).Where(e => !e.Sent && Names(e.Packet, vid)).Select(e => e.Packet).ToList();

    private static bool Names(object packet, uint vid) =>
        packet.GetType().GetProperties().Any(p => p.GetIndexParameters().Length == 0 && p.PropertyType == typeof(uint) &&
            (p.Name.Contains("Vid", StringComparison.Ordinal) || p.Name is "Shooter" or "Target") && (uint)p.GetValue(packet)! == vid);

    [Fact]
    public async Task WhoMayNotSeeHim_LosesHimWhenHeHides_AndGetsNothingOfHimWhileHeWalksAndSpeaksAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("walk", ct);
        var mark = await HiddenFromAsync(s, ct);

        await s.A.MoveToAsync(s.PlayerA.PositionX + 200, s.PlayerA.PositionY, ct);
        await s.A.ChatAsync("ola", ct);
        await s.A.SyncAsync(ct);
        await s.B.SyncAsync(ct);

        Naming(s.B, mark, s.PlayerA.Vid).Should().BeEmpty("nothing of him follows the removal: no move, no update, no name");
        s.B.PacketLog.Skip(mark).Select(e => e.Packet).OfType<ChatOutcoming>().Should().Contain(c => c.Message.EndsWith("ola", StringComparison.Ordinal) && c.Vid == 0,
            "the line is read, without his vid");
    }

    /// <summary>The flash of a level and the glow of a potion: his party mate gets them, a stranger beside him does not</summary>
    [Fact]
    public async Task ALevelAndAPotion_WhileHidden_AreShownOnlyToWhoMaySeeHimAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("flash", ct);
        var (mate, _) = await server.EnterGameAsync("hflashc", "HflashC", ct);
        await using var _m = mate;
        var mateVid = server.Player("HflashC").Vid;
        await s.A.WaitForAsync<SpawnCharacter>(c => c.Vid == mateVid, Timeout, ct);
        await s.A.SendAsync(new PartyInviteRequest { Vid = mateVid }, ct);
        await mate.WaitForAsync<PartyInvite>(p => p.LeaderVid == s.PlayerA.Vid, Timeout, ct);
        await mate.SendAsync(new PartyInviteAnswer { LeaderVid = s.PlayerA.Vid, Accept = 1 }, ct);
        await s.A.WaitForAsync<PartyLink>(p => p.Pid == server.Player("HflashC").Player.Id, Timeout, ct);
        await server.GiveItemAsync(s.PlayerA, TestServer.QuickPotion);
        var potion = await s.A.WaitForAsync<SetItem>(i => i.ItemId == TestServer.QuickPotion, Timeout, ct);
        var mark = await HiddenFromAsync(s, ct);

        await server.OnTheTickAsync(() =>
        {
            s.PlayerA.AddPoint(EPoint.EXPERIENCE, (int)(s.PlayerA.GetPoint(EPoint.NEEDED_EXPERIENCE) - s.PlayerA.GetPoint(EPoint.EXPERIENCE)));
            s.PlayerA.Health = 1;
        });
        await s.A.SendAsync(new ItemUse { Window = potion.Window, Position = potion.Position }, ct);

        foreach (var sees in new[] { s.A, mate })
        {
            await sees.WaitForAsync<CharacterPointChange>(p => p.Vid == s.PlayerA.Vid && p.Type == (byte)EPoint.LEVEL, Timeout, ct);
            await sees.WaitForAsync<SpecialEffect>(e => e.Vid == s.PlayerA.Vid, Timeout, ct);
        }

        s.PlayerA.Hidden.Should().BeTrue();
        await s.B.SyncAsync(ct);
        Naming(s.B, mark, s.PlayerA.Vid).Should().BeEmpty();
    }

    [Fact]
    public async Task APartyMate_KeepsHim_AndGetsHisWalkAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("party", ct);
        await s.A.SendAsync(new PartyInviteRequest { Vid = s.PlayerB.Vid }, ct);
        await s.B.WaitForAsync<PartyInvite>(p => p.LeaderVid == s.PlayerA.Vid, Timeout, ct);
        await s.B.SendAsync(new PartyInviteAnswer { LeaderVid = s.PlayerA.Vid, Accept = 1 }, ct);
        await s.A.WaitForAsync<PartyLink>(p => p.Pid == s.PlayerB.Player.Id, Timeout, ct);

        await HideAsync(s.PlayerA);
        await s.A.SyncAsync(ct);
        await s.B.SyncAsync(ct);
        var mark = s.B.PacketLog.Count;
        await s.A.MoveToAsync(s.PlayerA.PositionX + 200, s.PlayerA.PositionY, ct);

        await s.B.WaitForAsync<CharacterMoveOut>(m => m.Vid == s.PlayerA.Vid, Timeout, ct);
        s.B.PacketLog.Take(mark).Select(e => e.Packet).OfType<RemoveCharacter>().Should().NotContain(r => r.Vid == s.PlayerA.Vid, "the party sees a hidden member");
    }

    [Fact]
    public async Task APartyChange_ShowsOrTakesAwayTheHiddenMemberAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("join", ct);
        var mark = await HiddenFromAsync(s, ct);

        await s.A.SendAsync(new PartyInviteRequest { Vid = s.PlayerB.Vid }, ct);
        await s.B.WaitForAsync<PartyInvite>(p => p.LeaderVid == s.PlayerA.Vid, Timeout, ct);
        Naming(s.B, mark, s.PlayerA.Vid).OfType<SpawnCharacter>().Should().BeEmpty("the invitation shows no more of him than his name in the party");
        await s.B.SendAsync(new PartyInviteAnswer { LeaderVid = s.PlayerA.Vid, Accept = 1 }, ct);
        await s.B.WaitForAsync<SpawnCharacter>(c => c.Vid == s.PlayerA.Vid, Timeout, ct);

        await server.OnTheTickAsync(() => s.PlayerB.SetParty(null));
        await s.B.WaitForAsync<RemoveCharacter>(r => r.Vid == s.PlayerA.Vid, Timeout, ct);
    }

    [Fact]
    public async Task AHiddenPlayer_IsNotSentToWhoComesIntoViewAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("entry", ct);
        await HideAsync(s.PlayerA);
        await s.A.SyncAsync(ct);

        // a view update: B goes out of view and back
        var (x, y) = await server.ReadAsync(() => (s.PlayerB.PositionX, s.PlayerB.PositionY));
        await server.OnTheTickAsync(() => s.PlayerB.Move(x + 12_000, y));
        await s.B.WaitForAsync<RemoveCharacter>(r => r.Vid == s.PlayerA.Vid, Timeout, ct);
        var mark = s.B.PacketLog.Count;
        await server.OnTheTickAsync(() => s.PlayerB.Move(x, y));
        await s.B.SyncAsync(ct);
        Naming(s.B, mark, s.PlayerA.Vid).Should().BeEmpty("he is not sent when the view is renewed");

        // a map entry: somebody who arrives
        var (c, _) = await server.EnterGameAsync("hentryc", "HEntryC", ct);
        await using var _c = c;
        await c.SyncAsync(ct);
        c.PacketLog.Select(e => e.Packet).Where(p => Names(p, s.PlayerA.Vid)).Should().BeEmpty("a newcomer gets nothing of him");
    }

    [Fact]
    public async Task WhenHeShowsHimself_EverybodyNearGetsHimAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("out", ct);
        await HiddenFromAsync(s, ct);

        await server.OnTheTickAsync(() => s.PlayerA.RemoveGoodAffects()); // a dispel
        var seen = await s.B.WaitForAsync<SpawnCharacter>(c => c.Vid == s.PlayerA.Vid, Timeout, ct);
        seen.PositionX.Should().Be(s.PlayerA.PositionX, "at the present place");
        s.PlayerA.Hidden.Should().BeFalse();
    }

    [Fact]
    public async Task ATarget_IsClearedWhenItHides_AndHisLifeIsNotSentAfterAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("target", ct);
        await s.B.SendAsync(new TargetChange { TargetVid = s.PlayerA.Vid }, ct);
        await s.B.WaitForAsync<SetTarget>(t => t.TargetVid == s.PlayerA.Vid, Timeout, ct);

        await HideAsync(s.PlayerA);
        await s.B.WaitForAsync<SetTarget>(t => t.TargetVid == 0, Timeout, ct);
        var mark = s.B.PacketLog.Count;
        await server.OnTheTickAsync(() => s.PlayerA.Damage(s.PlayerB, EDamageType.POISON, 1));
        await s.B.SyncAsync(ct);

        s.B.PacketLog.Skip(mark).Select(e => e.Packet).OfType<SetTarget>().Should().BeEmpty("no life of him afterwards");
        s.PlayerB.Target.Should().BeNull();
    }

    [Fact]
    public async Task WhatNamesHimByAVid_IsAnsweredAsAVidThatDoesNotExistAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("refuse", ct);
        var mark = await HiddenFromAsync(s, ct);
        var health = s.PlayerA.Health;

        await s.B.SendAsync(new TargetChange { TargetVid = s.PlayerA.Vid }, ct);
        await s.B.SendAsync(new Attack { Vid = s.PlayerA.Vid, Time = 1 }, ct);
        await s.B.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = s.PlayerA.Vid }, ct);
        await s.B.SendAsync(new PartyInviteRequest { Vid = s.PlayerA.Vid }, ct);
        await s.B.SendAsync(new PartyInviteRequest { Vid = 4_000_000_000 }, ct);
        await s.B.SyncAsync(ct);

        s.PlayerA.Health.Should().Be(health);
        s.PlayerB.Target.Should().BeNull();
        s.PlayerA.Trade.Should().BeNull();
        Naming(s.B, mark, s.PlayerA.Vid).Should().BeEmpty("no target, no damage, no answer that names him");
        s.A.PacketLog.Select(e => e.Packet).OfType<PartyInvite>().Should().BeEmpty("the invitation went nowhere");
        var texts = s.B.PacketLog.Skip(mark).Select(e => e.Packet).OfType<ChatOutcoming>().Select(c => c.Message).Where(m => m == Texts.Party.NotFound.Format(Language.Pt)).ToList();
        texts.Should().HaveCount(2, "the same answer for his vid as for a vid that does not exist");
    }

    [Fact]
    public async Task HisOwnHit_ShowsHimBeforeTheDamageAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("hit", ct);
        await DuelAsync(s, ct);
        await HiddenFromAsync(s, ct);
        var mark = s.B.PacketLog.Count;

        await s.A.AttackAsync(s.PlayerB.Vid, ct);
        await s.B.WaitForAsync<DamageInfo>(d => d.Vid == s.PlayerB.Vid, Timeout, ct);

        var after = s.B.PacketLog.Skip(mark).Select(e => e.Packet).ToList();
        after.FindIndex(p => p is SpawnCharacter c && c.Vid == s.PlayerA.Vid).Should().BeGreaterThanOrEqualTo(0);
        after.FindIndex(p => p is SpawnCharacter c && c.Vid == s.PlayerA.Vid).Should().BeLessThan(after.FindIndex(p => p is DamageInfo),
            "he is shown before the damage goes out");
    }

    [Fact]
    public async Task AHitThatLandsOnHim_ShowsHim_ButPoisonDoesNotAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("area", ct);
        await DuelAsync(s, ct);
        await HiddenFromAsync(s, ct);
        var mark = s.B.PacketLog.Count;

        await server.OnTheTickAsync(() => s.PlayerA.Damage(s.PlayerB, EDamageType.POISON, 1));
        await s.A.WaitForAsync<DamageInfo>(d => d.Vid == s.PlayerA.Vid, Timeout, ct);
        await s.B.SyncAsync(ct);
        s.PlayerA.Hidden.Should().BeTrue("poison goes on without showing him");
        Naming(s.B, mark, s.PlayerA.Vid).Should().BeEmpty("whoever gave the poison gets no number while he is hidden");

        await server.OnTheTickAsync(() => s.PlayerA.Damage(s.PlayerB, EDamageType.MELEE, 1)); // an area that covers him
        var seen = await s.B.WaitForAsync<SpawnCharacter>(c => c.Vid == s.PlayerA.Vid, Timeout, ct);
        seen.Should().NotBeNull();
        s.PlayerA.Hidden.Should().BeFalse();
    }

    [Fact]
    public async Task AMonster_LetsGoOfWhoHides_AndAComeBackAggressesAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("mob", ct);
        var proto = server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;
        var sight = proto.AggressiveSight;
        proto.AiFlag |= EAiFlags.AGGRESSIVE;
        proto.AggressiveSight = 2000;
        var dog = server.SpawnMonster(TestServer.WildDog, s.PlayerA.PositionX + 300, s.PlayerA.PositionY);
        try
        {
            await TestServer.WaitUntilAsync(() => Task.FromResult(dog.Target is not null), "the dog takes a target", ct);
            await server.OnTheTickAsync(() => dog.Target = s.PlayerA);

            await HideAsync(s.PlayerA);
            await TestServer.WaitUntilAsync(() => Task.FromResult(dog.Target != s.PlayerA), "the dog lets him go", ct);
            await server.OnTheTickAsync(() => dog.Target = null);
            await Task.Delay(700, ct);
            dog.Target.Should().NotBe(s.PlayerA, "it does not notice a hidden player");

            await server.OnTheTickAsync(() => s.PlayerA.RemoveGoodAffects());
            await TestServer.WaitUntilAsync(() => Task.FromResult(dog.Target == s.PlayerA || dog.Target == s.PlayerB), "it looks again", ct);
        }
        finally
        {
            // the kind is shared by the class, and the dog was spawned aggressive and stays so: left on the map, it hits the
            // players of the next tests
            proto.AiFlag &= ~EAiFlags.AGGRESSIVE;
            proto.AggressiveSight = sight;
            await server.OnTheTickAsync(() => dog.Map!.DespawnEntity(dog));
        }
    }

    // case 7: an attack that does not get through shows him all the same
    [Fact]
    public async Task HisOwnBlockedAttack_ShowsHimAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("miss", ct);
        await DuelAsync(s, ct);
        await HiddenFromAsync(s, ct);
        await server.OnTheTickAsync(() => s.PlayerB.AddAffect(9998, EApplyType.BLOCK, 100, 0, 60, 0));

        await s.A.SendAsync(new Attack { Vid = s.PlayerB.Vid }, ct);

        await s.B.WaitForAsync<SpawnCharacter>(c => c.Vid == s.PlayerA.Vid, Timeout, ct);
        s.PlayerA.Hidden.Should().BeFalse();
    }

    // case 11
    [Fact]
    public async Task AMonsterThatIsNotAggressive_LetsGo_AndDoesNotStartAgainByItselfAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("calm", ct);
        var dog = server.SpawnMonster(TestServer.WildDog, s.PlayerA.PositionX + 300, s.PlayerA.PositionY);
        await server.OnTheTickAsync(() => dog.Target = s.PlayerA);

        await HideAsync(s.PlayerA);
        await TestServer.WaitUntilAsync(() => Task.FromResult(dog.Target != s.PlayerA), "the dog lets him go", ct);
        await server.OnTheTickAsync(() => s.PlayerA.RemoveGoodAffects()); // dispelled: the state is gone (case 15)
        await s.B.WaitForAsync<SpawnCharacter>(c => c.Vid == s.PlayerA.Vid, Timeout, ct);
        await Task.Delay(700, ct);

        dog.Target.Should().NotBe(s.PlayerA);
    }

    // case 15: the state is not kept, so where he warps to everybody gets him
    [Fact]
    public async Task AfterAWarp_EverybodyNearGetsHimAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("warp", ct);
        await HiddenFromAsync(s, ct);

        await server.OnTheTickAsync(() => s.PlayerA.Summon(s.PlayerB.PositionX + 100, s.PlayerB.PositionY));
        await server.FollowWarpAsync("hwarpa", s.A, "HwarpA", ct);

        var vid = server.Player("HwarpA").Vid;
        await s.B.WaitForAsync<SpawnCharacter>(c => c.Vid == vid, Timeout, ct);
    }

    [Fact]
    public async Task ATradeOrAShop_IsRefusedWithATextWhileHidden_AndHeStaysHiddenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("trade", ct);
        await s.A.SendAsync(new PartyInviteRequest { Vid = s.PlayerB.Vid }, ct);
        await s.B.WaitForAsync<PartyInvite>(p => p.LeaderVid == s.PlayerA.Vid, Timeout, ct);
        await s.B.SendAsync(new PartyInviteAnswer { LeaderVid = s.PlayerA.Vid, Accept = 1 }, ct); // the party sees him: the vid is known, only the state refuses
        await s.A.WaitForAsync<PartyLink>(p => p.Pid == s.PlayerB.Player.Id, Timeout, ct);
        await HideAsync(s.PlayerA);

        await s.A.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = s.PlayerB.Vid }, ct);
        await s.A.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Refusal.Hidden.Format(Language.Pt), Timeout, ct);
        s.PlayerA.Trade.Should().BeNull();
        s.PlayerA.Hidden.Should().BeTrue();

        // a party mate who asks him: the asker is told he cannot, and the hidden one reads why nothing came of it
        var seen = s.A.PacketLog.Count;
        await s.B.SendAsync(new ExchangeRequest { Action = ExchangeAction.Start, Arg1 = s.PlayerA.Vid }, ct);
        await s.B.WaitForAsync<ChatOutcoming>(c => c.Message == Texts.Trade.OtherCannotTradeNow.Format(Language.Pt, s.PlayerA.Name), Timeout, ct);
        await s.A.SyncAsync(ct);
        s.A.PacketLog.Skip(seen).Select(e => e.Packet).OfType<ChatOutcoming>().Should().Contain(c => c.Message == Texts.Refusal.Hidden.Format(Language.Pt));
        s.PlayerA.Trade.Should().BeNull();
    }

    [Fact]
    public async Task AWhisperToHim_ArrivesAnd_HisOwnWhisperStaysHiddenAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("whisper", ct);
        await HiddenFromAsync(s, ct);

        await s.B.SendAsync(new WhisperIncoming { NameTo = s.PlayerA.Name, Message = "oi" }, ct);
        await s.A.WaitForAsync<WhisperOutcoming>(w => w.Type == WhisperType.CHAT && w.Message == "oi", Timeout, ct);
        await s.A.SendAsync(new WhisperIncoming { NameTo = s.PlayerB.Name, Message = "olá" }, ct);
        await s.B.WaitForAsync<WhisperOutcoming>(w => w.Type == WhisperType.CHAT && w.Message == "olá", Timeout, ct);

        s.PlayerA.Hidden.Should().BeTrue();
    }

    [Fact]
    public async Task TheStateIsNotSaved_SoALogoutOrAWarpEndsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("save", ct);
        await HiddenFromAsync(s, ct);

        await server.OnTheTickAsync(() => s.PlayerA.AffectsToSave().Should().NotContain(a => a.Type == (uint)ESkill.STEALTH));
    }

    [Fact]
    public async Task HisCalledHorse_FollowsTheSameQuestion_WhenHeHidesComesOutAndChangesPartyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("horse", ct);
        await server.OnTheTickAsync(() =>
        {
            s.PlayerA.GiveHorse(5);
            s.PlayerA.Mana = 500;
            s.PlayerA.RollInclusive = (_, _) => 1;
            s.PlayerA.CallHorse(out _);
        });
        var horse = await s.B.WaitForAsync<SpawnCharacter>(c => c.CharacterType == Pallasite.API.Game.Types.Entities.EEntityType.HORSE, Timeout, ct);

        await HideAsync(s.PlayerA);
        await s.B.WaitForAsync<RemoveCharacter>(r => r.Vid == horse.Vid, Timeout, ct);
        var mark = s.B.PacketLog.Count;
        await s.A.MoveToAsync(s.PlayerA.PositionX + 900, s.PlayerA.PositionY, ct);
        await Task.Delay(1500, ct);
        await s.B.SyncAsync(ct);
        Naming(s.B, mark, horse.Vid).Should().BeEmpty("his horse is as hidden as he is");

        await s.A.SendAsync(new PartyInviteRequest { Vid = s.PlayerB.Vid }, ct);
        await s.B.WaitForAsync<PartyInvite>(p => p.LeaderVid == s.PlayerA.Vid, Timeout, ct);
        await s.B.SendAsync(new PartyInviteAnswer { LeaderVid = s.PlayerA.Vid, Accept = 1 }, ct);
        await s.B.WaitForAsync<SpawnCharacter>(c => c.Vid == horse.Vid, Timeout, ct);
        await server.OnTheTickAsync(() => s.PlayerB.SetParty(null));
        await s.B.WaitForAsync<RemoveCharacter>(r => r.Vid == horse.Vid, Timeout, ct);

        await server.OnTheTickAsync(() => s.PlayerA.RemoveGoodAffects());
        await s.B.WaitForAsync<SpawnCharacter>(c => c.Vid == horse.Vid, Timeout, ct);
    }

    [Fact]
    public async Task EveryAffectThatCarriesTheFlag_EndsWithHisHitAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("two", ct);
        await HiddenFromAsync(s, ct);
        await server.OnTheTickAsync(() => s.PlayerA.AddAffect(9999, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true));

        await server.OnTheTickAsync(() => s.PlayerA.EndStealth());

        s.PlayerA.Hidden.Should().BeFalse("not the stealth skill's affect alone");
    }

    [Fact]
    public async Task AHiddenPlayer_CannotDropAnItemOrYang_ButMayPickUpAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("drop", ct);
        var item = await server.GiveItemAsync(s.PlayerA, TestServer.UselessItem);
        await server.OnTheTickAsync(() => s.PlayerA.Player.Gold = 100);
        await HiddenFromAsync(s, ct);
        var refusal = Texts.Refusal.Hidden.Format(Language.Pt);

        await s.A.SendAsync(new ItemDrop { Window = item.Window, Position = (ushort)item.Position, Count = 1 }, ct);
        await s.A.WaitForAsync<ChatOutcoming>(c => c.Message == refusal, Timeout, ct);
        await s.A.SendAsync(new ItemDrop { Gold = 5 }, ct);
        await s.A.SyncAsync(ct);

        s.A.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Count(c => c.Message == refusal).Should().Be(2, "an item and yang");
        s.PlayerA.Player.Gold.Should().Be(100);

        // picking up stays allowed: what falls or disappears is sent as always, with nothing of him
        var mark = s.B.PacketLog.Count;
        await server.OnTheTickAsync(() =>
        {
            var items = s.PlayerA.ItemManager;
            s.PlayerA.Map!.AddGroundItem(items.CreateItem(items.GetItem(TestServer.UselessItem)!), s.PlayerA.PositionX, s.PlayerA.PositionY);
        });
        var ground = await s.B.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.UselessItem, Timeout, ct);
        await s.A.SendAsync(new ItemPickup { Vid = ground.Vid }, ct);
        await s.B.WaitForAsync<GroundItemRemove>(g => g.Vid == ground.Vid, Timeout, ct);
        Naming(s.B, mark, s.PlayerA.Vid).Should().BeEmpty("the item goes, nothing of him is told");
    }

    [Fact]
    public async Task ABlockedHit_DoesNotShowHim_AndDyingWhileHiddenShowsHimDeadAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("block", ct);
        await DuelAsync(s, ct);
        await HiddenFromAsync(s, ct);
        await server.OnTheTickAsync(() => s.PlayerA.AddAffect(9998, EApplyType.BLOCK, 100, 0, 60, 0));

        await server.OnTheTickAsync(() => s.PlayerA.Damage(s.PlayerB, EDamageType.NORMAL, 5));
        s.PlayerA.Hidden.Should().BeTrue("a blocked hit does not land");
        await server.OnTheTickAsync(() => s.PlayerA.RemoveAffect(9998, EApplyType.BLOCK));

        var mark = s.B.PacketLog.Count;
        await server.OnTheTickAsync(s.PlayerA.Die);
        await s.B.WaitForAsync<CharacterDead>(d => d.Vid == s.PlayerA.Vid, Timeout, ct);
        s.PlayerA.Hidden.Should().BeFalse();
        var after = s.B.PacketLog.Skip(mark).Select(e => e.Packet).ToList();
        after.FindIndex(p => p is SpawnCharacter c && c.Vid == s.PlayerA.Vid).Should().BeInRange(0, after.FindIndex(p => p is CharacterDead),
            "he is shown, then he lies");
    }

    [Fact]
    public async Task TheListsOfAGuild_KeepSayingOnlineWhileHeHidesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await SceneAsync("guild", ct);
        await server.OnTheTickAsync(() => (s.PlayerA.Player.GuildId, s.PlayerB.Player.GuildId) = (7, 7));
        var mark = await HiddenFromAsync(s, ct);
        await server.OnTheTickAsync(() => s.PlayerA.RemoveGoodAffects());
        await s.B.WaitForAsync<SpawnCharacter>(c => c.Vid == s.PlayerA.Vid, Timeout, ct);

        s.B.PacketLog.Skip(mark - 1).Select(e => e.Packet).OfType<Pallasite.API.Packets.Guild.GuildMemberOfflinePacket>().Should().BeEmpty("he is not offline: he is hidden");
    }
}
