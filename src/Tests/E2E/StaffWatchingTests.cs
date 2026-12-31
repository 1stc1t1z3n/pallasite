using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Friends;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Packets.Party;
using Pallasite.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;
using GuildMember = Pallasite.Game.Persistence.Entities.Guilds.GuildMember;

namespace E2E;

/// <summary>
/// The staff member who watches (docs/design/world/visibility.md, cases 17 to 23): A watches, B is a player near. What no client of a player receives,
/// what he cannot do and what ends it.
/// </summary>
public sealed class StaffWatchingTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;

    private async Task<(HeadlessClient Bot, PlayerEntity Player)> EnterAsync(string name, CancellationToken ct)
    {
        var (bot, _) = await server.EnterGameAsync("w" + name, name, ct);
        return (bot, (PlayerEntity)server.Player(name));
    }

    // in the database too: a warp reads the permissions again
    private async Task OperatorAsync(PlayerEntity player, CancellationToken ct)
    {
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.PermissionUsers.Add(new PermUser { GroupId = PermGroup.OperatorGroup, PlayerId = player.Player.Id });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => player.Groups.Add(PermGroup.OperatorGroup));
    }

    /// <summary>The chat line of <see cref="HeadlessClient.SyncAsync"/> is refused to who watches: a whisper to nobody is answered in its turn</summary>
    private static async Task HandledAsync(HeadlessClient bot, CancellationToken ct)
    {
        var name = "N" + Guid.NewGuid().ToString("N")[..10];
        await bot.SendAsync(new WhisperIncoming { NameTo = name, Message = "?" }, ct);
        await bot.WaitForAsync<WhisperOutcoming>(w => w.NameFrom == name, Timeout, ct);
    }

    private static async Task<int> WatchAsync(HeadlessClient a, PlayerEntity pa, HeadlessClient b, CancellationToken ct)
    {
        await a.ChatAsync("/invisible", ct);
        await b.WaitForAsync<RemoveCharacter>(r => r.Vid == pa.Vid, Timeout, ct);
        await HandledAsync(a, ct);
        await b.SyncAsync(ct);
        return b.PacketLog.Count;
    }

    private static List<object> Since(HeadlessClient bot, int mark) => bot.PacketLog.Skip(mark).Where(e => !e.Sent).Select(e => e.Packet).ToList();

    private static bool Names(object packet, uint vid) =>
        packet.GetType().GetProperties().Any(p => p.GetIndexParameters().Length == 0 && p.PropertyType == typeof(uint) &&
            (p.Name.Contains("Vid", StringComparison.Ordinal) || p.Name is "Shooter" or "Target") && (uint)p.GetValue(packet)! == vid);

    private async Task<List<string?>> LoggedAsync(uint player, int lines, CancellationToken ct)
    {
        List<GmCommandLogEntry> rows = [];
        await TestServer.WaitUntilAsync(async () =>
        {
            using var scope = server.Services.CreateScope();
            rows = await scope.ServiceProvider.GetRequiredService<GameDbContext>().GmCommandLog.AsNoTracking()
                .Where(x => x.PlayerId == player && x.Command == "invisible").OrderBy(x => x.Id).ToListAsync(ct);
            return rows.Count >= lines;
        }, "the lines in the command log", ct);
        return rows.ConvertAll(x => x.Detail);
    }

    // case 17
    [Fact]
    public async Task WhoWatches_IsGoneForThePlayerNear_AndOfflineForHisGuildAndFriends_UntilHeEndsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Vigia", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Colega", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        await a.SendAsync(new MessengerAddByName { Name = "Colega" }, ct);
        await b.WaitForAsync<ChatOutcoming>(m => m.Message == "messenger_auth Vigia", Timeout, ct);
        await b.SendAsync(new ChatIncoming { MessageType = ChatMessageType.NORMAL, Message = "/messenger_auth y Vigia" }, ct);
        await b.WaitForAsync<MessengerLogin>(m => m.Name == "Vigia", Timeout, ct);
        using (var scope = server.Services.CreateScope())
        {
            var guild = await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync("Olheiros", pa.Player.Id, ct);
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildMembers.Add(new GuildMember { GuildId = guild.Id, PlayerId = pb.Player.Id, RankPosition = 15 });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => pa.RefreshGuildAsync());
        await server.OnTheTickAsync(() => pb.RefreshGuildAsync());
        await b.SyncAsync(ct);
        var mark = b.PacketLog.Count;

        await a.ChatAsync("/invisible", ct);
        await b.WaitForAsync<MessengerLogout>(m => m.Name == "Vigia", Timeout, ct);
        await a.MoveToAsync(pa.PositionX + 200, pa.PositionY, ct);
        await HandledAsync(a, ct);
        await b.SyncAsync(ct);

        var seen = Since(b, mark);
        seen.OfType<RemoveCharacter>().Should().ContainSingle(r => r.Vid == pa.Vid);
        seen.OfType<GuildMemberOfflinePacket>().Should().Contain(p => p.PlayerId == pa.Player.Id);
        seen.Skip(seen.FindIndex(p => p is RemoveCharacter) + 1).Where(p => p is not RemoveCharacter && Names(p, pa.Vid)).Should().BeEmpty("no move, no update");

        var back = b.PacketLog.Count;
        await a.ChatAsync("/invisible", ct);
        await b.WaitForAsync<MessengerLogin>(m => m.Name == "Vigia" && b.PacketLog.Count > back, Timeout, ct);
        await b.WaitForAsync<SpawnCharacter>(s => s.Vid == pa.Vid && b.PacketLog.Count > back, Timeout, ct);
        Since(b, back).OfType<GuildMemberOnlinePacket>().Should().Contain(p => p.PlayerId == pa.Player.Id);
        (await LoggedAsync(pa.Player.Id, 2, ct)).Should().Equal("watching started", "watching ended");
    }

    [Fact]
    public async Task WhoWatches_ComingInAfterAWarpAndLeavingTheGame_IsNeverToldToHisGuildAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Sombra", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Vizinho", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        using (var scope = server.Services.CreateScope())
        {
            var guild = await scope.ServiceProvider.GetRequiredService<IGuildManager>().CreateGuildAsync("Sombras", pa.Player.Id, ct);
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            db.GuildMembers.Add(new GuildMember { GuildId = guild.Id, PlayerId = pb.Player.Id, RankPosition = 15 });
            await db.SaveChangesAsync(ct);
        }

        await server.OnTheTickAsync(() => pa.RefreshGuildAsync());
        await server.OnTheTickAsync(() => pb.RefreshGuildAsync());
        var (id, mark) = (pa.Player.Id, await WatchAsync(a, pa, b, ct));

        await server.OnTheTickAsync(() => pa.Teleport(pa.PositionX + 300, pa.PositionY));
        await server.FollowWarpAsync("Sombra", a, "Sombra", ct);
        await HandledAsync(a, ct);
        await a.DisposeAsync();
        await server.WaitForTheSessionToEndAsync("Sombra", ct);
        await b.SyncAsync(ct);

        var seen = Since(b, mark);
        seen.OfType<GuildMemberOnlinePacket>().Should().NotContain(p => p.PlayerId == id);
        seen.OfType<GuildMemberOfflinePacket>().Should().NotContain(p => p.PlayerId == id);
    }

    // case 18
    [Fact]
    public async Task AWhisperToWhoWatches_Arrives_AndTheSenderGetsTheAnswerOfAnAbsentNameAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Calado", ct);
        await using var _ = a;
        var (b, _) = await EnterAsync("Falador", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        await WatchAsync(a, pa, b, ct);

        await b.SendAsync(new WhisperIncoming { NameTo = "Calado", Message = "estas ai" }, ct);
        var answer = await b.WaitForAsync<WhisperOutcoming>(null, Timeout, ct);
        await b.SendAsync(new WhisperIncoming { NameTo = "Ninguem", Message = "estas ai" }, ct);
        var absent = await b.WaitForAsync<WhisperOutcoming>(null, Timeout, ct);

        (answer.Type, answer.NameFrom, answer.Message).Should().Be((absent.Type, "Calado", absent.Message));
        await a.WaitForAsync<WhisperOutcoming>(w => w.NameFrom == "Falador" && w.Message == "estas ai", Timeout, ct);
    }

    // case 19
    [Fact]
    public async Task WhoWatches_CannotAct_AndStaysInvisibleAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Quieto", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Vizinho", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == pa.Vid, Timeout, ct);
        await b.SendAsync(new PartyInviteAnswer { LeaderVid = pa.Vid, Accept = 1 }, ct);
        await a.WaitForAsync<PartyLink>(p => p.Pid == pb.Player.Id, Timeout, ct);
        var item = await server.GiveItemAsync(pa, TestServer.UselessItem);
        await server.OnTheTickAsync(() =>
            pa.Map!.AddGroundItem(pa.ItemManager.CreateItem(pa.ItemManager.GetItem(TestServer.UselessItem)!), pa.PositionX, pa.PositionY));
        var ground = await a.WaitForAsync<GroundItemAdd>(g => g.ItemId == TestServer.UselessItem, Timeout, ct);

        var mark = await WatchAsync(a, pa, b, ct);
        pa.Party.Should().BeNull("turning it on leaves the party");
        var health = pb.Health;
        var from = a.PacketLog.Count;

        await a.SendAsync(new Attack { Vid = pb.Vid }, ct);
        await a.SendAsync(new ItemPickup { Vid = ground.Vid }, ct);
        await a.ChatAsync("ola", ct);
        await a.SendAsync(new ItemDrop { Window = item.Window, Position = (ushort)item.Position, Count = 1 }, ct);
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await server.OnTheTickAsync(() =>
        {
            pa.CanHurt(pb).Should().BeFalse();
            pa.Trade.Should().BeNull();
            pa.WhyNot(Activity.Trade).Should().NotBeNull();
            pa.WhyNot(Activity.OpenShop).Should().NotBeNull();
        });
        await HandledAsync(a, ct);
        await b.SyncAsync(ct);

        var refusal = Texts.Gm.Watching.Format(Language.Pt);
        Since(a, from).OfType<ChatOutcoming>().Count(c => c.Message == refusal).Should().BeGreaterThanOrEqualTo(5);
        Since(b, mark).Where(p => Names(p, pa.Vid) || p is PartyInvite or ChatOutcoming { MessageType: ChatMessageType.NORMAL, Message: "Quieto: ola" } or GroundItemRemove)
            .Should().BeEmpty();
        (pb.Health, pa.Invisible).Should().Be((health, true));
    }

    // case 20
    [Fact]
    public async Task NothingHurtsWhoWatches_AndNoMonsterNoticesHimAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Intocado", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Agressor", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        var proto = server.Services.GetRequiredService<IMonsterManager>().GetMonster(TestServer.WildDog)!;
        proto.AiFlag |= EAiFlags.AGGRESSIVE;
        proto.AggressiveSight = 2000;
        var dog = server.SpawnMonster(TestServer.WildDog, pa.PositionX + 300, pa.PositionY);
        await server.WaitOnTheTickAsync(() => dog.Target is not null, "the dog takes a target", ct);
        await server.OnTheTickAsync(() => dog.Target = pa);
        var counted = ((Pallasite.Game.World.Map)pa.Map!).PlayerCount;

        await WatchAsync(a, pa, b, ct);
        await server.WaitOnTheTickAsync(() => dog.Target != pa, "the dog lets him go", ct);
        var health = pa.Health;
        await server.OnTheTickAsync(() =>
        {
            pa.Damage(dog, EDamageType.NORMAL, 50).Should().Be(-1);
            pa.Damage(pb, EDamageType.MELEE, 50).Should().Be(-1, "an area of a player");
            pa.Damage(pb, EDamageType.POISON, 50).Should().Be(-1);
            pa.Push(pa.PositionX - 100, pa.PositionY, 100).Should().BeFalse();
            ((Pallasite.Game.World.Map)pa.Map!).PlayerCount.Should().Be(counted - 1, "not counted");
        });
        pa.Health.Should().BeGreaterThanOrEqualTo(health, "nothing took life from him; what the dog bit before he watched may come back");
        await server.OnTheTickAsync(() => dog.Target = null);
        await Task.Delay(700, ct);
        dog.Target.Should().NotBe(pa);
        proto.AiFlag &= ~EAiFlags.AGGRESSIVE;
        await server.OnTheTickAsync(dog.Die); // the other tests share the world
    }

    // case 21
    [Fact]
    public async Task AWarpKeepsIt_AndNoClientOfTheNewPlaceGetsHim_AndLeavingTheGameEndsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Viajante", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Parado", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        var mark = await WatchAsync(a, pa, b, ct);
        var id = pa.Player.Id;

        await server.OnTheTickAsync(() => pa.Summon(pb.PositionX + 100, pb.PositionY));
        await server.FollowWarpAsync("wViajante", a, "Viajante", ct);
        var arrived = (PlayerEntity)server.Player("Viajante");
        await HandledAsync(a, ct);
        await Task.Delay(500, ct);
        await b.SyncAsync(ct);

        arrived.Invisible.Should().BeTrue();
        Since(b, mark).Where(p => p is SpawnCharacter or CharacterInfo || Names(p, arrived.Vid)).Should().BeEmpty("not even for one tick");

        await a.DisposeAsync();
        (await LoggedAsync(id, 2, ct)).Should().Equal("watching started", "watching ended: left the game");
    }

    // case 22
    [Theory]
    [InlineData("A", 1, false)]
    [InlineData("B", 1, true)]
    [InlineData("C", 2, true)]
    public async Task OnlyStaffOfHisRankOrAbove_SeeHimAsync(string suffix, int viewerRank, bool sees)
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Posto" + suffix, ct);
        await using var _ = a;
        var (c, pc) = await EnterAsync("Olho" + suffix, ct);
        await using var __ = c;
        // A has the rank that is above a group viewer in the first row, a group's own in the others
        await server.OnTheTickAsync(() => pa.Groups.Add(suffix == "A" ? PermGroup.OperatorGroup : Guid.NewGuid()));
        await server.OnTheTickAsync(() => pc.Groups.Add(viewerRank == 2 ? PermGroup.OperatorGroup : Guid.NewGuid()));
        await c.SyncAsync(ct);
        var mark = c.PacketLog.Count;

        await server.OnTheTickAsync(() => { pa.ToggleWatching(); });
        await c.SyncAsync(ct);

        Since(c, mark).OfType<RemoveCharacter>().Any(r => r.Vid == pa.Vid).Should().Be(!sees);
        pa.IsSeenBy(pc).Should().Be(sees);
    }

    // case 23
    [Fact]
    public async Task APlayerWithoutThePermission_IsRefusedAsForAnyCommandAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Curioso", ct);
        await using var _ = a;

        await a.ChatAsync("/invisible", ct);
        await a.SyncAsync(ct);

        pa.Invisible.Should().BeFalse();
        (await LoggedAsync(pa.Player.Id, 1, ct)).Should().Equal("permission");
    }

    // a packet that nobody had thought of: refused by the one list
    [Fact]
    public async Task AGuildSkill_IsRefusedToWhoWatchesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Feiticeiro", ct);
        await using var _ = a;
        var (b, _) = await server.EnterGameAsync("wPlateia", "Plateia", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        await WatchAsync(a, pa, b, ct);

        await a.SendAsync(new GuildUseSkill { SkillId = 152, TargetVid = pa.Vid }, ct);

        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Gm.Watching.Format(Language.Pt), Timeout, ct);
    }

    [Theory]
    [InlineData("D", true)]
    [InlineData("F", false)]
    public async Task InAFightOrADuel_ItDoesNotBeginAsync(string suffix, bool duel)
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Brigao" + suffix, ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Rival" + suffix, ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        if (duel)
        {
            await a.ChatAsync("/pvp " + pb.Name, ct);
            await b.WaitForAsync<Pvp>(p => p.Mode == 1, Timeout, ct);
            await b.ChatAsync("/pvp " + pa.Name, ct);
            await a.WaitForAsync<Pvp>(p => p.Mode == 2, Timeout, ct);
        }
        else
        {
            var logout = server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Logout;
            logout.FightSeconds = 10; // 0 in the tests, so that bots leave at once
            await server.OnTheTickAsync(pa.NoteFight); // the clock a hit given or taken starts
        }

        await a.ChatAsync("/invisible", ct);

        await a.WaitForAsync<ChatOutcoming>(m => m.Message == Texts.Gm.WatchingNotNow.Format(Language.Pt), Timeout, ct);
        pa.Invisible.Should().BeFalse();
        server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Logout.FightSeconds = 0;
    }

    [Fact]
    public async Task APermissionTakenAway_EndsItOnTheReload_SeenAndHurtAgainAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Deposto", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Curador", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        var mark = await WatchAsync(a, pa, b, ct);

        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            await db.PermissionUsers.Where(x => x.PlayerId == pa.Player.Id).ExecuteDeleteAsync(ct);
        }

        await server.OnTheTickAsync(() => pa.ReloadPermissionsAsync());

        await b.WaitForAsync<SpawnCharacter>(s => s.Vid == pa.Vid && b.PacketLog.Count > mark, Timeout, ct);
        var dog = server.SpawnMonster(TestServer.WildDog, pa.PositionX + 300, pa.PositionY);
        await server.OnTheTickAsync(() =>
        {
            pa.Invisible.Should().BeFalse();
            pa.Damage(dog, EDamageType.POISON, 1).Should().NotBe(-1);
            dog.Die(); // the other tests share the world
        });
        (await LoggedAsync(pa.Player.Id, 2, ct)).Should().Equal("watching started", "watching ended: permission lost");
    }

    [Fact]
    public async Task WhatHePutsOn_ReachesNoPlayerNearAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Vaidoso", ct);
        await using var _ = a;
        var (b, _) = await server.EnterGameAsync("wMirone", "Mirone", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        var sword = await server.GiveItemAsync(pa, TestServer.Sword);
        var costume = await server.GiveItemAsync(pa, TestServer.BodyCostume);
        var mark = await WatchAsync(a, pa, b, ct);

        await server.OnTheTickAsync(() => pa.SetPoint(EPoint.LEVEL, 100));
        foreach (var (item, slot) in new[] { (sword, EquipmentSlot.WEAPON), (costume, EquipmentSlot.COSTUME) })
        {
            await a.SendAsync(new ItemMove
            {
                FromWindow = item.Window, FromPosition = (ushort)item.Position, ToWindow = WindowType.INVENTORY,
                ToPosition = (ushort)(pa.Inventory.Size + (long)slot), Count = 1
            }, ct);
        }

        await HandledAsync(a, ct);
        await b.SyncAsync(ct);

        await server.OnTheTickAsync(() => new[] { sword.Position, costume.Position }.Should().OnlyContain(x => x >= pa.Inventory.Size, "both are worn"));
        Since(b, mark).Where(p => p is CharacterUpdate or SpawnCharacter or CharacterInfo || Names(p, pa.Vid)).Should().BeEmpty();
    }

    [Fact]
    public async Task WhenThePermissionIsLost_EachRankOfStaffEndsWithOneOfHimAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Chefe", ct);
        await using var _ = a;
        var (c, pc) = await EnterAsync("Igual", ct);
        await using var __ = c;
        var (d, pd) = await EnterAsync("Menor", ct);
        await using var ___ = d;
        await OperatorAsync(pa, ct);
        await OperatorAsync(pc, ct);
        await server.OnTheTickAsync(() => pd.Groups.Add(Guid.NewGuid()));
        var equal = await WatchAsync(a, pa, d, ct); // the lower rank loses him, the equal one keeps him
        await c.SyncAsync(ct);
        var (keeps, below) = (c.PacketLog.Count, d.PacketLog.Count);
        using (var scope = server.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
            await db.PermissionUsers.Where(x => x.PlayerId == pa.Player.Id).ExecuteDeleteAsync(ct);
        }

        await server.OnTheTickAsync(() => pa.ReloadPermissionsAsync());
        await c.SyncAsync(ct);
        await d.SyncAsync(ct);

        Since(c, keeps).Where(p => p is SpawnCharacter s && s.Vid == pa.Vid || p is RemoveCharacter r && r.Vid == pa.Vid).Should().BeEmpty("he had him");
        Since(d, below).OfType<SpawnCharacter>().Count(s => s.Vid == pa.Vid).Should().Be(1);
        Since(d, below).OfType<RemoveCharacter>().Should().NotContain(r => r.Vid == pa.Vid);
    }

    // the one question of every guild skill: who may have it, and so whether somebody is in reach of it
    [Fact]
    public async Task AGuildSkillOfAMember_DoesNotReachWhoWatchesAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Intruso", ct);
        await using var _ = a;
        await OperatorAsync(pa, ct);

        await server.OnTheTickAsync(() =>
        {
            pa.CanReceiveGuildSkill.Should().BeTrue();
            pa.ToggleWatching().Should().NotBeNull();
            pa.CanReceiveGuildSkill.Should().BeFalse();
        });
    }

    [Fact]
    public async Task AnInvitationFromBefore_AcceptedAfterHeBeganToWatch_MakesNoPartyAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Convida", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Aceita", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        var vid = pa.Vid;
        await a.SendAsync(new PartyInviteRequest { Vid = pb.Vid }, ct);
        await b.WaitForAsync<PartyInvite>(p => p.LeaderVid == vid, Timeout, ct);
        await WatchAsync(a, pa, b, ct);

        await b.SendAsync(new PartyInviteAnswer { LeaderVid = vid, Accept = 1 }, ct);
        await b.SyncAsync(ct);

        await server.OnTheTickAsync(() => (pa.Party, pb.Party).Should().Be((null, null)));
        b.PacketLog.Select(e => e.Packet).OfType<ChatOutcoming>().Should().Contain(c => c.Message == Texts.Party.InviterGone.Format(Language.Pt));
    }

    // "staff with the state on see a hidden player" (docs/design/world/visibility.md)
    [Fact]
    public async Task WhoWatches_SeesAHiddenPlayer_AndLosesHimWhenHeEndsItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (a, pa) = await EnterAsync("Fiscal", ct);
        await using var _ = a;
        var (b, pb) = await EnterAsync("Ninja", ct);
        await using var __ = b;
        await OperatorAsync(pa, ct);
        await server.OnTheTickAsync(() => pb.AddAffect((uint)ESkill.STEALTH, EApplyType.NONE, 0, (uint)EAffectFlags.EUNHYUNG, 60, 0, evenIfZero: true));
        await a.WaitForAsync<RemoveCharacter>(r => r.Vid == pb.Vid, Timeout, ct);
        var mark = a.PacketLog.Count;

        await server.OnTheTickAsync(() => { pa.ToggleWatching(); });
        await a.WaitForAsync<SpawnCharacter>(s => s.Vid == pb.Vid && a.PacketLog.Count > mark, Timeout, ct);
        await server.OnTheTickAsync(() => { pa.ToggleWatching(); });
        await a.WaitForAsync<RemoveCharacter>(r => r.Vid == pb.Vid && a.PacketLog.Count > mark, Timeout, ct);
    }
}
