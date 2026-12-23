using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Combat;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Party;
using Pallasite.Game.Quest;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>
/// S2-99: the kill reads the members of the party from the killer's own list (no lookup, no lock). The list is renewed when the party changes
/// and when a member logs in or out; played by bots with the kill event of a quest as the witness of who is counted.
/// </summary>
public sealed class PartyMatesTests
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private const string OtherMap = "metin2_map_base";

    private sealed class Scene(TestServer server, HeadlessClient leadBot, HeadlessClient guestBot, PlayerEntity lead, PlayerEntity guest) : IAsyncDisposable
    {
        public TestServer Server { get; } = server;
        public HeadlessClient LeadBot { get; } = leadBot;
        public HeadlessClient GuestBot { get; set; } = guestBot;
        public PlayerEntity Lead { get; } = lead;
        public PlayerEntity Guest { get; set; } = guest;

        public async ValueTask DisposeAsync()
        {
            await LeadBot.DisposeAsync();
            await GuestBot.DisposeAsync();
            await Server.DisposeAsync();
        }
    }

    private static QuestEventsTests.Probe ProbeOf(PlayerEntity player) => player.GetQuestInstance<QuestEventsTests.Probe>()!;

#pragma warning disable CA2000 // the scene owns the server and disposes it
    private static async Task<Scene> PartyAsync(CancellationToken ct)
    {
        var server = new TestServer { MoreMaps = [$"{OtherMap} 0 0 4 4"] };
        await server.InitializeAsync();
        server.Services.GetRequiredService<IQuestManager>().RegisterQuest(typeof(QuestEventsTests.Probe));
        var (leadBot, _) = await server.EnterGameAsync("matelead", "MateLead", ct);
        var (guestBot, _) = await server.EnterGameAsync("mateguest", "MateGuest", ct);
        var lead = (PlayerEntity)server.Player("MateLead");
        var guest = (PlayerEntity)server.Player("MateGuest");
        var scene = new Scene(server, leadBot, guestBot, lead, guest);
        await JoinAsync(scene, ct);
        return scene;
    }

    private static async Task JoinAsync(Scene s, CancellationToken ct)
    {
        await s.LeadBot.SendAsync(new PartyInviteRequest { Vid = s.Guest.Vid }, ct);
        await s.GuestBot.WaitForAsync<PartyInvite>(p => p.LeaderVid == s.Lead.Vid, Timeout, ct);
        await s.GuestBot.SendAsync(new PartyInviteAnswer { LeaderVid = s.Lead.Vid, Accept = 1 }, ct);
        await s.LeadBot.WaitForAsync<PartyLink>(p => p.Pid == s.Guest.Player.Id, Timeout, ct);
    }

    /// <summary>The lead kills a dog next to him; returns how many kills the guest has heard once the lead has heard this one</summary>
    private static async Task<int> KillAsync(Scene s, CancellationToken ct)
    {
        var before = ProbeOf(s.Lead).Of(QuestEventKind.Kill).Length;
        var dog = s.Server.SpawnMonster(TestServer.WildDog, s.Lead.PositionX + 100, s.Lead.PositionY);
        await s.LeadBot.WaitForAsync<SpawnCharacter>(c => c.Vid == dog.Vid, Timeout, ct);
        await s.Server.OnTheTickAsync(() => dog.Damage(s.Lead, EDamageType.NORMAL, int.MaxValue)); // the lead kills it: the kill is what is tested, not the fight
        await TestServer.WaitUntilAsync(() => Task.FromResult(ProbeOf(s.Lead).Of(QuestEventKind.Kill).Length == before + 1), "the kill", ct);
        return ProbeOf(s.Guest).Of(QuestEventKind.Kill).Length;
    }

    [Fact]
    public async Task AMemberWhoJoinsAfterAKill_IsCountedFromTheNextOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await PartyAsync(ct);
        (await KillAsync(s, ct)).Should().Be(1);

        var (thirdBot, _) = await s.Server.EnterGameAsync("matethird", "MateThird", ct);
        await using var _ = thirdBot;
        var third = (PlayerEntity)s.Server.Player("MateThird");
        await s.LeadBot.SendAsync(new PartyInviteRequest { Vid = third.Vid }, ct);
        await thirdBot.WaitForAsync<PartyInvite>(p => p.LeaderVid == s.Lead.Vid, Timeout, ct);
        await thirdBot.SendAsync(new PartyInviteAnswer { LeaderVid = s.Lead.Vid, Accept = 1 }, ct);
        await s.LeadBot.WaitForAsync<PartyLink>(p => p.Pid == third.Player.Id, Timeout, ct);

        (await KillAsync(s, ct)).Should().Be(2);
        ProbeOf(third).Of(QuestEventKind.Kill).Should().HaveCount(1, "the list of the killer had the guest already and was renewed for the third");
    }

    [Fact]
    public async Task AMemberWhoLeaves_IsNotCountedAnyMoreAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await PartyAsync(ct);
        (await KillAsync(s, ct)).Should().Be(1);

        await s.GuestBot.SendAsync(new PartyLeave { Pid = 0 }, ct);
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Guest.Party is null), "the leave", ct);

        (await KillAsync(s, ct)).Should().Be(1);
    }

    [Fact]
    public async Task TheEndOfTheParty_StopsTheCountAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await PartyAsync(ct);
        (await KillAsync(s, ct)).Should().Be(1);

        await s.LeadBot.SendAsync(new PartyLeave { Pid = 0 }, ct); // two members: the party ends
        await TestServer.WaitUntilAsync(() => Task.FromResult(s.Guest.Party is null && s.Lead.Party is null), "the end", ct);

        (await KillAsync(s, ct)).Should().Be(1);
    }

    [Fact]
    public async Task ARelog_CountsTheNewEntity_NeverTheOldOneAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await PartyAsync(ct);
        (await KillAsync(s, ct)).Should().Be(1);
        var old = s.Guest;

        await s.GuestBot.DisposeAsync();
        await TestServer.WaitUntilAsync(() => Task.FromResult(old.LeftTheGame), "the logout", ct);
        (await KillAsync(s, ct)).Should().Be(1, "he is away: the entity that left gets nothing");

        var (bot, _) = await s.Server.EnterGameAsync("mateguest", "MateGuest", ct);
        s.GuestBot = bot;
        s.Guest = (PlayerEntity)s.Server.Player("MateGuest");
        s.Guest.Should().NotBeSameAs(old);
        await s.LeadBot.WaitForAsync<PartyLink>(p => p.Pid == s.Guest.Player.Id, Timeout, ct);

        (await KillAsync(s, ct)).Should().Be(1, "the new entity heard its first");
        ProbeOf(old).Of(QuestEventKind.Kill).Should().HaveCount(1);
    }

    [Fact]
    public async Task AMemberOnAnotherMap_IsNotCounted_UntilHeIsBackAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var s = await PartyAsync(ct);
        (await KillAsync(s, ct)).Should().Be(1);
        var here = s.Guest.Map;

        await s.Server.OnTheTickAsync(() => s.Guest.Teleport(50_000, 60_000));
        await s.Server.FollowWarpAsync("mateguest", s.GuestBot, "MateGuest", ct);
        s.Guest = (PlayerEntity)s.Server.Player("MateGuest");
        var away = ProbeOf(s.Guest).Of(QuestEventKind.Kill).Length;
        (await KillAsync(s, ct)).Should().Be(away, "he is on another map");

        await s.Server.OnTheTickAsync(() => s.Guest.Teleport(TestServer.StartX, TestServer.StartY));
        await s.Server.FollowWarpAsync("mateguest", s.GuestBot, "MateGuest", ct);
        s.Guest = (PlayerEntity)s.Server.Player("MateGuest");
        (await KillAsync(s, ct)).Should().Be(ProbeOf(s.Guest).Of(QuestEventKind.Kill).Length).And.BeGreaterThan(away);
    }
}
