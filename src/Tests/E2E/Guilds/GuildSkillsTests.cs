using AwesomeAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.EntityFrameworkCore;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Types.Guild;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World.Entities;
using Pallasite.HeadlessClient;
using Xunit;

namespace E2E;

/// <summary>When armed, the next spend of the guild's spirit finds the spirit gone, as if a cast on another process took it first</summary>
public sealed class SpiritTrap
{
    public bool Armed { get; set; }

    /// <summary>Runs once, right after the next spend of the spirit succeeded (a rank that changes while the database is asked)</summary>
    public Func<Task>? AfterSpend { get; set; }
}

internal sealed class TrapGuilds(GameDbContext db, IGuildExperienceManager table, TimeProvider time, IOptions<GameOptions> options, SpiritTrap trap)
    : GuildManager(db, table, time, options)
{
    public override Task<bool> SpendSpiritAsync(uint guildId, int cost, CancellationToken token = default)
    {
        if (!trap.Armed) return SpendAsync(guildId, cost, token);
        trap.Armed = false;
        return Task.FromResult(false);
    }

    private async Task<bool> SpendAsync(uint guildId, int cost, CancellationToken token)
    {
        var spent = await base.SpendSpiritAsync(guildId, cost, token);
        if (spent && trap.AfterSpend is { } after)
        {
            trap.AfterSpend = null;
            await after();
        }

        return spent;
    }
}

public sealed class GuildSkillsServer : IAsyncLifetime
{
    public TestServer Server { get; private set; } = null!;
    public SpiritTrap Trap { get; } = new();

    public async ValueTask InitializeAsync()
    {
        Server = new TestServer
        {
            GameSettings = o =>
            {
                o.Guild.WarMinMembers = 1;
                o.Guild.WarStartSeconds = 1;
                o.Guild.WarSeconds = 40; // the whole scenario fits in one war
                o.Guild.SkillCommandSeconds = 0; // the pace has its own test
            },
            ReplaceServices = services =>
            {
                services.RemoveAll<IGuildManager>();
                services.AddScoped<IGuildManager>(sp => ActivatorUtilities.CreateInstance<TrapGuilds>(sp, Trap));
            }
        };
        await Server.InitializeAsync();
    }

    public async ValueTask DisposeAsync() => await Server.DisposeAsync();
}

/// <summary>
/// CG-12: the leader raises the skills with points the guild levels gave, a rank with the right casts one during a war, every member gets the effect, the
/// guild has one wait and one spirit, any member refills the spirit with his own yang, and the effects end with the war
/// </summary>
public sealed class GuildSkillsTests(GuildSkillsServer fixture) : IClassFixture<GuildSkillsServer>
{
    private static readonly TimeSpan Timeout = HeadlessClient.DefaultTimeout;
    private TestServer Server => fixture.Server;

    private static string Pt(Text text, params object[] args) => args.Length switch
    {
        0 => text.Format(Language.Pt),
        1 => text.Format(Language.Pt, args[0]),
        _ => text.Format(Language.Pt, args[0], args[1]),
    };

    private async Task<uint> FoundAsync(string leader, string name, params (string Member, byte Rank)[] members)
    {
        uint id;
        using (var scope = Server.Services.CreateScope())
        {
            var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
            id = (await guilds.CreateGuildAsync(name, Server.Player(leader).Player.Id)).Id;
            await guilds.ChangePermissionAsync(id, 2, GuildRankPermissions.USE_SKILL);
            foreach (var (member, rank) in members) await guilds.AddMemberAsync(id, Server.Player(member).Player.Id, rank);
        }

        foreach (var who in members.Select(m => m.Member).Prepend(leader))
        {
            var player = Server.Player(who);
            await Server.OnTheTickAsync(async () => await player.RefreshGuildAsync());
        }

        return id;
    }

    private async Task<int?> SpiritAsync(uint guild)
    {
        using var scope = Server.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == guild).Select(x => x.Spirit).SingleAsync();
    }

    private async Task SetSpiritAsync(uint guild, int? spirit)
    {
        using var scope = Server.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(g => g.Id == guild)
            .ExecuteUpdateAsync(g => g.SetProperty(y => y.Spirit, spirit));
    }

    /// <summary>
    /// S2-115: this server is the process where the members are, <c>other</c> is the guild sync of a second one on the same cache and database (its own
    /// id, no world): what it announces is what a cast made there sends
    /// </summary>
    [Fact]
    public async Task ACastOnAnotherProcess_ReachesTheMembersHere_Once_AndOnlyThoseWhoMayHaveItAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var eva = (await Server.EnterGameAsync("habil5", "Habil5", ct)).Item1; // leader of V, the caster
        await using var fil = (await Server.EnterGameAsync("habil6", "Habil6", ct)).Item1; // rank 3: may not cast
        await using var gil = (await Server.EnterGameAsync("habil7", "Habil7", ct)).Item1; // on his way into a copy: out of the rules
        await using var hugo = (await Server.EnterGameAsync("habil8", "Habil8", ct)).Item1; // leader of W
        var v = await FoundAsync("Habil5", "HabilV", ("Habil6", 3), ("Habil7", 3));
        await FoundAsync("Habil8", "HabilW");
        var (filPlayer, gilPlayer) = ((PlayerEntity)Server.Player("Habil6"), (PlayerEntity)Server.Player("Habil7"));
        var (evaId, filId) = (Server.Player("Habil5").Player.Id, filPlayer.Player.Id);
        GuildData row;
        using (var scope = Server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(g => g.Id == v)
                .ExecuteUpdateAsync(g => g.SetProperty(y => y.Level, (byte)6), ct);
            var guilds = (GuildManager)scope.ServiceProvider.GetRequiredService<IGuildManager>();
            foreach (var skill in new[] { 0, 1, 4, 4 }) (await guilds.RaiseSkillAsync(v, skill, ct)).Should().BeTrue();
            row = (await guilds.GetGuildByIdAsync(v, ct))!;
        }

        var cache = Server.Services.GetRequiredService<ICacheManager>();
        IGuildSync other = new GuildSync(cache, Server.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<GuildSync>.Instance);
        var options = Server.Services.GetRequiredService<IOptions<GameOptions>>().Value.Guild;
        static GuildSkillCast Cast(int index, uint caster, int secondsAgo = 0) =>
            new() { Index = index, CasterId = caster, MoreSeconds = 1_000_000, At = DateTimeOffset.UtcNow.AddSeconds(-secondsAgo) };
        async Task<bool> GivenAsync(GuildSkillCast cast, int age = 0)
        {
            var given = false;
            await Server.OnTheTickAsync(() => given = GuildSkillActions.Receive(Server.World, row, cast, options, TimeSpan.FromSeconds(age)));
            return given;
        }

        (await GivenAsync(Cast(0, evaId))).Should().BeFalse("no war, nobody gets it");

        await eva.ChatAsync("/war HabilW 0", ct);
        await hugo.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        await hugo.ChatAsync("/war HabilV", ct);
        await eva.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);
        await Server.OnTheTickAsync(() => gilPlayer.CopyPlace = new Pallasite.Game.World.Place(gilPlayer.Player.Id,
            (Pallasite.Game.World.Map)gilPlayer.Map!, (gilPlayer.PositionX, gilPlayer.PositionY), (0, 0)));

        // the row says who may cast and what the guild knows
        (await GivenAsync(Cast(0, filId))).Should().BeFalse("his rank may not cast");
        (await GivenAsync(Cast(0, 999_999))).Should().BeFalse("nobody of the guild");
        (await GivenAsync(Cast(2, evaId))).Should().BeFalse("a skill the guild did not learn");
        (await GivenAsync(Cast(0, evaId), age: 300 + 51)).Should().BeFalse("its time is over, with the most a role can add");

        // the cast arrives: the effect and its text, the numbers from the row, the length from the settings and never more than a role can add
        var first = Cast(0, evaId, secondsAgo: 100);
        await other.AnnounceCastAsync(v, first);
        var effect = await fil.WaitForAsync<AffectAdd>(a => a.Type == GuildSkills.FirstAffect, Timeout, ct);
        effect.ApplyValue.Should().Be(2, "level 1");
        effect.Duration.Should().BeInRange(300 + 51 - 100 - 15, 300 + 51 - 100, "it was cast 100 s ago");
        await fil.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.Cast, "Habil5", Texts.GuildSkill.Name(0).Format(Language.Pt)), Timeout, ct);

        // the same message again, and an older one: nothing more. Each is awaited to its end, so it was looked at
        await Server.OnTheTickAsync(() => filPlayer.RemoveAffects(GuildSkills.FirstAffect));
        var here = (GuildSync)Server.Services.GetRequiredService<IGuildSync>();
        await Server.OnTheTickAsync(() => here.ReceiveCastAsync(v, first));
        await Server.OnTheTickAsync(() => here.ReceiveCastAsync(v, Cast(0, evaId, secondsAgo: 200)));
        await Server.OnTheTickAsync(() => here.ReceiveCastAsync(v, Cast(0, evaId))); // before the guild's wait allows another
        await other.AnnounceCastAsync(v, Cast(1, evaId));
        await fil.WaitForAsync<AffectAdd>(a => a.Type == GuildSkills.FirstAffect + 1, Timeout, ct);
        await Server.OnTheTickAsync(() =>
        {
            filPlayer.HasAffect(GuildSkills.FirstAffect).Should().BeFalse("a cast is given once");
            gilPlayer.HasAffect(GuildSkills.FirstAffect).Should().BeFalse("he is on his way into a copy");
            gilPlayer.HasAffect(GuildSkills.FirstAffect + 1).Should().BeFalse();
        });

        // half the wait (600 s) is counted here, from when the last one came: the clock of the process that cast does not count for it
        var clock = new Clock();
        var scopes = new CountedScopes(Server.Services.GetRequiredService<IServiceScopeFactory>());
        var timed = new GuildSync(cache, scopes, NullLogger<GuildSync>.Instance, Server.Services.GetRequiredService<SimulationThread>(), Server.World,
            Options.Create(new GameOptions()), clock);
        async Task<(bool Given, int Reads)> ReceivedAsync(DateTimeOffset at)
        {
            var (given, before) = (false, scopes.Made);
            await Server.OnTheTickAsync(async () =>
            {
                filPlayer.RemoveAffects(GuildSkills.FirstAffect);
                await timed.ReceiveCastAsync(v, new GuildSkillCast { Index = 0, CasterId = evaId, MoreSeconds = 51, At = at });
                given = filPlayer.HasAffect(GuildSkills.FirstAffect);
            });
            return (given, scopes.Made - before);
        }

        var start = clock.Now;
        (await ReceivedAsync(start)).Should().Be((true, 1));
        clock.Now = start.AddSeconds(299);
        (await ReceivedAsync(clock.Now)).Should().Be((false, 0), "within half the wait, and the guild is not read for it");
        clock.Now = start.AddSeconds(301);
        (await ReceivedAsync(start)).Should().Be((false, 0), "the same message, however late");
        (await ReceivedAsync(clock.Now.AddSeconds(-330))).Should().Be((true, 1), "a cast of a process whose clock is 330 s behind");
        clock.Now = clock.Now.AddSeconds(301);
        (await ReceivedAsync(clock.Now.AddSeconds(330))).Should().Be((true, 1), "a cast of a process whose clock is 330 s ahead");
        clock.Now = clock.Now.AddSeconds(301);
        (await ReceivedAsync(clock.Now)).Should().Be((true, 1), "the one after it");

        // a cast made here: told to the others once, with what it was, and a refused one is not told
        var told = new System.Collections.Concurrent.ConcurrentQueue<GuildChangedMessage>();
        var subscriber = cache.Shared.Subscribe();
        subscriber.Register<GuildChangedMessage>(GuildChangedMessage.Channel, m => { if (m.GuildId == v) told.Enqueue(m); });
        subscriber.Listen();
        await fil.SendAsync(new GuildUseSkill { SkillId = 156 }, ct);
        await fil.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NotAllowed), Timeout, ct);
        await eva.SendAsync(new GuildUseSkill { SkillId = 156 }, ct);
        (await fil.WaitForAsync<AffectAdd>(a => a.Type == GuildSkills.FirstAffect + 4, Timeout, ct)).ApplyValue.Should().Be(14);
        await fil.WaitForAsync<GuildSkillList>(l => l.Spirit < l.SpiritMax, Timeout, ct);
        // the cast is handled to its end, so what it tells was told before the marker
        await eva.SyncAsync(ct);
        await other.AnnounceChangedAsync(v, uint.MaxValue);
        await TestServer.WaitUntilAsync(() => Task.FromResult(told.Any(m => m.PlayerId == uint.MaxValue)), "the marker", ct);
        var message = told.Where(m => m.PlayerId != uint.MaxValue).Should().ContainSingle().Subject;
        (message.PlayerId, message.Cast!.Index, message.Cast.CasterId, message.Cast.MoreSeconds).Should().Be((0u, 4, evaId, 0));

        // the war ends: what came from the other process goes too
        await fil.WaitForAsync<AffectRemove>(a => a.Type == GuildSkills.FirstAffect + 1, TimeSpan.FromSeconds(60), ct);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
        public override long GetTimestamp() => Now.UtcTicks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    /// <summary>One scope is one read of the guild</summary>
    private sealed class CountedScopes(IServiceScopeFactory scopes) : IServiceScopeFactory
    {
        public int Made { get; private set; }

        public IServiceScope CreateScope()
        {
            Made++;
            return scopes.CreateScope();
        }
    }

    [Fact]
    public async Task Raise_Cast_Refill_AndTheEffectsEnd_WithTheWarAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var ana = (await Server.EnterGameAsync("habil1", "Habil1", ct)).Item1; // leader of X
        await using var ben = (await Server.EnterGameAsync("habil2", "Habil2", ct)).Item1; // rank 2: may cast
        await using var cris = (await Server.EnterGameAsync("habil3", "Habil3", ct)).Item1; // rank 3: may not
        await using var dan = (await Server.EnterGameAsync("habil4", "Habil4", ct)).Item1; // leader of Y
        var x = await FoundAsync("Habil1", "HabilX", ("Habil2", 2), ("Habil3", 3));
        await FoundAsync("Habil4", "HabilY");
        using (var scope = Server.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(g => g.Id == x)
                .ExecuteUpdateAsync(g => g.SetProperty(y => y.Level, (byte)6), ct); // 5 points, spirit 900
        }

        // raising: only the leader, only the six ids, only with a free point
        await cris.ChatAsync("/gskillup 152", ct);
        await cris.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NotLeader), Timeout, ct);
        await ana.ChatAsync("/gskillup 151", ct); // the passive one: nothing
        await ana.ChatAsync("/gskillup 152", ct);
        var list = await cris.WaitForAsync<GuildSkillList>(l => l.Levels[1] == 1, Timeout, ct);
        (list.Points, list.Spirit, list.SpiritMax).Should().Be(((byte)4, (ushort)900, (ushort)900));
        list.Levels.Should().Equal(0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        foreach (var id in new[] { 152, 153, 156, 157 }) await ana.ChatAsync($"/gskillup {id}", ct);
        list = await ana.WaitForAsync<GuildSkillList>(l => l.Points == 0 && l.Levels.Sum(b => b) == 5, Timeout, ct);
        list.Levels.Should().Equal(0, 2, 1, 0, 0, 1, 1, 0, 0, 0, 0, 0);
        await ana.ChatAsync("/gskillup 154", ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NoPoint), Timeout, ct);

        // outside a war nothing is cast
        await ana.SendAsync(new GuildUseSkill { SkillId = 152 }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NotAtWar), Timeout, ct);
        (await SpiritAsync(x)).Should().BeNull("a refusal costs nothing");

        // the war
        await ana.ChatAsync("/war HabilY 0", ct);
        await dan.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.ReceiveDeclare, Timeout, ct);
        await dan.ChatAsync("/war HabilX", ct);
        await ana.WaitForAsync<GuildWarState>(s => s.Phase == GuildWarPhase.OnWar, Timeout, ct);

        // a rank without the right, a skill the guild does not know, a stunned caster
        await cris.SendAsync(new GuildUseSkill { SkillId = 152 }, ct);
        await cris.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NotAllowed), Timeout, ct);
        await ana.SendAsync(new GuildUseSkill { SkillId = 154 }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NotLearned), Timeout, ct);
        var anaPlayer = (PlayerEntity)Server.Player("Habil1");
        await Server.OnTheTickAsync(() => anaPlayer.AddAffect(PlayerEntity.StunAffect, Pallasite.API.Game.Types.Items.EApplyType.NONE, 0, 0, 3, 0, evenIfZero: true));
        await ana.SendAsync(new GuildUseSkill { SkillId = 157 }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NotNow), Timeout, ct);
        (await SpiritAsync(x)).Should().BeNull("a refused cast takes neither spirit nor wait");
        await Server.OnTheTickAsync(() => anaPlayer.RemoveAffects(PlayerEntity.StunAffect));

        // the spirit is gone when the spend comes (a cast on another process took it): nothing is given, and the wait is given back, so the
        // same cast works at once when the spirit is there
        fixture.Trap.Armed = true;
        await ana.SendAsync(new GuildUseSkill { SkillId = 152 }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NoSpirit, 192), Timeout, ct);
        (await SpiritAsync(x)).Should().BeNull("nothing was spent");
        await ana.SendAsync(new GuildUseSkill { SkillId = 152 }, ct);
        (await cris.WaitForAsync<AffectAdd>(a => a.Type == GuildSkills.FirstAffect, Timeout, ct)).ApplyValue.Should().Be(5);
        const int cost = 192;
        (await SpiritAsync(x)).Should().Be(900 - cost, "it was not blocked by the wait of the cast that did not happen");

        // two members cast the same skill at once: one casts, the other waits (Benediction level 1: 2 %, 171)
        await Task.WhenAll(ana.SendAsync(new GuildUseSkill { SkillId = 153 }, ct), ben.SendAsync(new GuildUseSkill { SkillId = 153 }, ct));
        (await cris.WaitForAsync<AffectAdd>(a => a.Type == GuildSkills.FirstAffect + 1, Timeout, ct)).ApplyValue.Should().Be(2);
        await Task.WhenAny(
            ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NotReady), Timeout, ct),
            ben.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NotReady), Timeout, ct));
        var left = 900 - cost - 171;
        (await SpiritAsync(x)).Should().Be(left, "the spirit was spent once");
        await cris.WaitForAsync<GuildSkillList>(l => l.Spirit == left, Timeout, ct);

        // his rank changes while the spirit is being taken: the right is read again, the cast is refused, the spirit and the wait go back
        fixture.Trap.AfterSpend = async () =>
        {
            using var scope = Server.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().SetMemberRankAsync(x, Server.Player("Habil2").Player.Id, 3);
        };
        await ben.SendAsync(new GuildUseSkill { SkillId = 157 }, ct);
        await ben.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NotAllowed), Timeout, ct);
        // the refund is written after the text is said, off the tick
        await TestServer.WaitUntilAsync(async () => await SpiritAsync(x) == left, "the spirit of the refused cast went back", ct);
        await ben.SyncAsync(ct); // and the wait, on the tick after that
        await ana.SendAsync(new GuildUseSkill { SkillId = 157 }, ct); // the wait went back too: the leader casts it at once
        await cris.WaitForAsync<AffectAdd>(a => a.Type == GuildSkills.FirstAffect + 5, Timeout, ct);
        left -= 171;
        (await SpiritAsync(x)).Should().Be(left);
        await cris.WaitForAsync<GuildSkillList>(l => l.Spirit == left, Timeout, ct);

        // any member refills with his own yang: only what is missing, 100 a point
        var crisPlayer = Server.Player("Habil3");
        var missing = 900 - left;
        await Server.OnTheTickAsync(() => crisPlayer.Player.Gold = 100_000);
        await cris.SendAsync(new GuildChargeGsp { Points = 900 }, ct);
        await cris.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.Filled, (uint)missing * 100, missing), Timeout, ct);
        (await SpiritAsync(x)).Should().Be(900);
        crisPlayer.Player.Gold.Should().Be(100_000u - (uint)missing * 100);
        await cris.SendAsync(new GuildChargeGsp { Points = 1 }, ct);
        await cris.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.SpiritFull), Timeout, ct);
        crisPlayer.Player.Gold.Should().Be(100_000u - (uint)missing * 100);

        // his place in a copy is given and he has not arrived yet: the given place counts, nothing reaches him there
        await Server.OnTheTickAsync(() => ((PlayerEntity)crisPlayer).CopyPlace = new Pallasite.Game.World.Place(crisPlayer.Player.Id,
            (Pallasite.Game.World.Map)crisPlayer.Map!, (crisPlayer.PositionX, crisPlayer.PositionY), (0, 0)));
        await ana.SendAsync(new GuildUseSkill { SkillId = 156 }, ct); // Wrath, level 1
        await ben.WaitForAsync<AffectAdd>(a => a.Type == GuildSkills.FirstAffect + 4, Timeout, ct);
        await Server.OnTheTickAsync(() => ((PlayerEntity)crisPlayer).HasAffect(GuildSkills.FirstAffect + 4).Should().BeFalse("he is in the gap before the copy"));
        await Server.OnTheTickAsync(() => ((PlayerEntity)crisPlayer).CopyPlace = null);

        // a duel: the effect he carries ends at the very start of it, and nothing reaches him while it lasts, the war goes on
        await cris.ChatAsync("/pvp Habil4", ct);
        await dan.WaitForAsync<Pvp>(p => p.Mode == 1, Timeout, ct);
        await dan.ChatAsync("/pvp Habil3", ct);
        await cris.WaitForAsync<Pvp>(p => p.Mode == 2, Timeout, ct);
        await Server.OnTheTickAsync(() => ((PlayerEntity)crisPlayer).HasAffect(GuildSkills.FirstAffect).Should().BeFalse("not at the next look a second later"));
        await cris.WaitForAsync<AffectRemove>(a => a.Type == GuildSkills.FirstAffect, Timeout, ct);
        bool reaches = true;
        await Server.OnTheTickAsync(() => reaches = ((PlayerEntity)crisPlayer).CanReceiveGuildSkill);
        reaches.Should().BeFalse();

        // the war ends: the effects go
        await ana.WaitForAsync<AffectRemove>(a => a.Type == GuildSkills.FirstAffect + 1, TimeSpan.FromSeconds(60), ct);
        await ana.SendAsync(new GuildUseSkill { SkillId = 157 }, ct);
        await ana.WaitForAsync<ChatOutcoming>(m => m.Message == Pt(Texts.GuildSkill.NotAtWar), Timeout, ct);
    }
}
