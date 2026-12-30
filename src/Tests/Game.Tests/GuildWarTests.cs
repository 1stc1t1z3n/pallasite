#pragma warning disable CA2000 // the second core is disposed by its await using
#pragma warning disable xUnit1051 // the awaited calls are the code under test; the fake clock ends them, not a token
using AwesomeAssertions;
using Core.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Pallasite;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Guild;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Caching.InMemory;
using Pallasite.Core.Event;
using Pallasite.Game;
using Pallasite.Networking;
using Pallasite.Game.Extensions;
using Pallasite.Game.GuildWars;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.Persistence.Extensions;
using Pallasite.Tests;

namespace Game.Tests;

/// <summary>S2-32: the guild wars, rule by rule, over a real database (docs/design/guild-wars.md)</summary>
public sealed class GuildWarTests(TestDatabases databases) : IAsyncLifetime
{
    private const uint ANA = 2; // leader of Alpha
    private const uint BEN = 4; // member of Alpha, level 10
    private const uint CRIS = 3; // leader of Bravo
    private const uint DORA = 5; // member of Bravo, level 30
    private const uint EVA = 6; // leader of Charlie

    private sealed class Bot
    {
        public required IPlayerEntity Entity { get; init; }
        public readonly List<object> Sent = [];
        public IEnumerable<string> Chat => Sent.OfType<ChatOutcoming>().Select(c => c.Message);
        public IEnumerable<GuildWarState> States => Sent.OfType<GuildWarState>();
        public IEnumerable<GuildWarPoint> Points => Sent.OfType<GuildWarPoint>();
        public IEnumerable<GuildWarPair> Listed => Sent.OfType<GuildWarList>().SelectMany(l => l.Pairs);
        public IEnumerable<GuildWarPair> Ended => Sent.OfType<GuildWarEndList>().SelectMany(l => l.Pairs);
    }

    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);
    private readonly List<Bot> _online = [];
    private readonly GameOptions _options = new() { Guild = { WarMinMembers = 1, WarCommandSeconds = 0, LadderMinKills = 1 } };
    private ServiceProvider _services = null!;
    private IWorld _world = null!;
    private GuildWarManager _wars = null!;
    private uint _alpha, _bravo, _charlie;
    private Bot _ana = null!, _ben = null!, _cris = null!, _dora = null!, _eva = null!;

    public async ValueTask InitializeAsync()
    {
        var provider = TestDatabases.CurrentProvider;
        _services = await BuildAsync(provider, await databases.CreateAsync(provider));
        _world = Substitute.For<IWorld>();
        _world.GetPlayers().Returns(_ => _online.Select(b => b.Entity).ToList());
        _world.GetPlayerByPid(Arg.Any<uint>()).Returns(c => _online.Select(b => b.Entity).FirstOrDefault(p => p.Player.Id == c.Arg<uint>()));
        await SeedAsync();
        _wars = NewManager();
    }

    public async ValueTask DisposeAsync()
    {
        _wars.Dispose();
        await _services.DisposeAsync();
    }

    private readonly InMemoryRedisStore _shared = new();

    private GuildWarManager NewManager(IWorld? world = null)
    {
        var cache = Substitute.For<ICacheManager>();
        cache.Shared.Returns(_shared);
        return new GuildWarManager(NullLogger<GuildWarManager>.Instance, cache,
            _services.GetRequiredService<IServiceScopeFactory>(), Options.Create(_options), world ?? _world, null, _time);
    }

    private async Task<ServiceProvider> BuildAsync(DatabaseProvider provider, string connectionString)
    {
        var experience = Substitute.For<IGuildExperienceManager>();
        experience.GetNeededExperience(Arg.Any<byte>()).Returns(600_000u);
        experience.MaxLevel.Returns((byte)3);
        var services = new ServiceCollection()
            .AddSingleton<TimeProvider>(_time)
            .Configure<GameOptions>(o => o.Guild = _options.Guild)
            .AddLogging()
            .AddSingleton(Substitute.For<IHostEnvironment>())
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton(experience)
            .AddScoped<IGuildManager, GuildManager>();
        services.AddOptions<DatabaseOptions>(HostingOptions.MODE_GAME).Configure(x =>
        {
            x.Provider = provider;
            x.ConnectionString = connectionString;
        });
        var built = services.AddGameDatabase().BuildServiceProvider();
        await using var scope = built.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GameDbContext>().Database.MigrateAsync();
        return built;
    }

    private static Player NewPlayer(uint id, string name, byte level = 1) => new()
    {
        Id = id, AccountId = Guid.NewGuid(), Name = name, Empire = EEmpire.SHINSOO, CreatedAt = default, UpdatedAt = default,
        PlayerClass = 0, SkillGroup = 0, PlayTime = 0, Level = level, Experience = 0, Gold = 0, St = 0, Ht = 0, Dx = 0, Iq = 0,
        PositionX = 0, PositionY = 0, Health = 1, Mana = 1, Stamina = 0, BodyPart = 0, HairPart = 0, GivenStatusPoints = 0,
        AvailableStatusPoints = 0, AvailableSkillPoints = 0
    };

    private async Task SeedAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        db.Players.AddRange(NewPlayer(ANA, "Ana"), NewPlayer(CRIS, "Cris"), NewPlayer(BEN, "Ben", 10),
            NewPlayer(DORA, "Dora", 30), NewPlayer(EVA, "Eva"));
        await db.SaveChangesAsync();
        var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        _alpha = (await guilds.CreateGuildAsync("Alpha", ANA)).Id;
        _bravo = (await guilds.CreateGuildAsync("Bravo", CRIS)).Id;
        _charlie = (await guilds.CreateGuildAsync("Charlie", EVA)).Id;
        await guilds.AddMemberAsync(_alpha, BEN, GuildConstants.DEFAULT_JOIN_RANK);
        await guilds.AddMemberAsync(_bravo, DORA, GuildConstants.DEFAULT_JOIN_RANK);
        _ana = Online(ANA, "Ana", _alpha, 1);
        _ben = Online(BEN, "Ben", _alpha, 10);
        _cris = Online(CRIS, "Cris", _bravo, 1);
        _dora = Online(DORA, "Dora", _bravo, 30);
        _eva = Online(EVA, "Eva", _charlie, 1);
    }

    private readonly IMap _map = Substitute.For<IMap>();

    private Bot Online(uint id, string name, uint? guild, byte level, List<Bot>? core = null)
    {
        var connection = Substitute.For<IGameConnection>();
        connection.Locale.Returns("en");
        var bot = new Bot { Entity = Substitute.For<IPlayerEntity>() };
        void Keep<T>() where T : class, IPacketSerializable => connection.When(c => c.Send(Arg.Any<T>())).Do(c => bot.Sent.Add(c.Arg<T>()));
        Keep<ChatOutcoming>();
        Keep<GuildWarState>();
        Keep<GuildWarPoint>();
        Keep<GuildWarList>();
        Keep<GuildWarEndList>();
        Keep<GuildName>();
        bot.Entity.Connection.Returns(connection);
        bot.Entity.Player.Returns(new PlayerData { Id = id, Name = name, GuildId = guild, Level = level, Empire = EEmpire.SHINSOO });
        bot.Entity.Guild.Returns(guild is { } g ? new GuildData { Id = g, Name = "", OwnerId = id is ANA or CRIS or EVA ? id : 0 } : null);
        bot.Entity.Name.Returns(name);
        bot.Entity.Empire.Returns(EEmpire.SHINSOO);
        bot.Entity.Map.Returns(_map); // duels need both in view of each other
        (core ?? _online).Add(bot);
        return bot;
    }

    private static string Say(Text text, params object[] args) => args.Length switch
    {
        0 => text.Format(Language.En),
        1 => text.Format(Language.En, args[0]),
        2 => text.Format(Language.En, args[0], args[1]),
        _ => text.Format(Language.En, args[0], args[1], args[2])
    };

    private async Task<GuildWar[]> RowsAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildWars.AsNoTracking()
            .Where(w => w.Status != GuildWarStatus.Dropped).ToArrayAsync(); // dropped ones only keep a pair waiting
    }

    private async Task<Guild> GuildRowAsync(uint id)
    {
        await using var scope = _services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.AsNoTracking().FirstAsync(x => x.Id == id);
    }

    private async Task AdvanceAsync(TimeSpan by)
    {
        _time.Advance(by);
        _wars.Advance();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (_wars.Working) await Task.Delay(5, limit.Token);
    }

    private async Task DeclareAndAcceptAsync()
    {
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        await _wars.AcceptAsync(_cris.Entity, "Alpha");
    }

    private async Task StartWarAsync()
    {
        await DeclareAndAcceptAsync();
        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarStartSeconds));
    }

    [Fact]
    public async Task AWarAnotherCoreEnded_WhoseMessageNeverCame_IsToldWithItsResultAsync()
    {
        await StartWarAsync();
        var row = (await RowsAsync()).Single();
        // as another core would, with nothing announced
        var store = new GuildWarStore(_services.GetRequiredService<IServiceScopeFactory>());
        await store.EndAsync(row.Id, 30, 10, 5, 1, 0, _time.GetUtcNow().UtcDateTime, TimeSpan.FromHours(12), outcome: 1,
            token: TestContext.Current.CancellationToken);

        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));

        _ben.Chat.Should().ContainSingle(c => c.StartsWith("Your guild won the war against Bravo: 30 to 10."));
        _dora.Chat.Should().ContainSingle(c => c.StartsWith("Your guild lost the war against Alpha: 10 to 30."));
        _ben.States.Should().Contain(s => s.Phase == GuildWarPhase.End);
        _wars.IsAtWar(_alpha).Should().BeFalse();
    }

    // ---- declaring

    [Fact]
    public async Task Declare_WritesTheDeclaration_AndTellsBothLeadersAsync()
    {
        await _wars.DeclareAsync(_ana.Entity, "bravo", 0); // the name is found whatever its case

        var row = (await RowsAsync()).Should().ContainSingle().Subject;
        (row.Status, row.GuildAId, row.GuildBId, row.DeclaredBy).Should().Be((GuildWarStatus.Declared, _alpha, _bravo, _alpha));
        _ana.Chat.Should().Contain(Say(Texts.War.Declared, "Bravo"));
        _ana.States.Should().ContainSingle(s => s.Phase == GuildWarPhase.SendDeclare && s.Guild == _alpha && s.Enemy == _bravo);
        _cris.Chat.Should().Contain(Say(Texts.War.Asked, "Alpha"));
        _cris.States.Should().ContainSingle(s => s.Phase == GuildWarPhase.ReceiveDeclare && s.Guild == _bravo && s.Enemy == _alpha);
        _cris.Sent.OfType<GuildName>().Should().Contain(n => n.Id == _alpha && n.Name == "Alpha");
        _ben.Sent.OfType<GuildWarState>().Should().BeEmpty("the other members are told nothing");
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeFalse("a declaration is no war");
    }

    [Theory]
    [InlineData("not-in-guild")]
    [InlineData("not-leader")]
    [InlineData("type")]
    [InlineData("flag")]
    [InlineData("map-not-served")]
    [InlineData("unknown")]
    [InlineData("self")]
    [InlineData("own-too-small")]
    [InlineData("target-too-small")]
    [InlineData("own-no-ladder")]
    [InlineData("target-no-ladder")]
    [InlineData("leader-offline")]
    [InlineData("target-busy")]
    [InlineData("already")]
    public async Task Declare_EachRule_IsRefusedWithItsText_AndWritesNothingAsync(string rule)
    {
        var declarer = _ana;
        var target = "Bravo";
        var type = 0;
        Text expected;
        object[] args = [];
        switch (rule)
        {
            case "not-in-guild":
                declarer = Online(99, "Loner", null, 1);
                expected = Texts.War.NoGuild;
                break;
            case "not-leader":
                declarer = _ben;
                expected = Texts.War.NotLeader;
                break;
            case "type": // the option is on by default, and no map is named: the server runs and refuses this kind alone
                _options.Guild.WarMapsEnabled.Should().BeTrue();
                type = 1;
                expected = Texts.War.NoMap;
                break;
            case "flag":
                type = 2;
                expected = Texts.War.NoMap;
                break;
            case "map-not-served":
                _options.Guild.WarArenaMap = "nowhere";
                _world.GetMapByName("nowhere").Returns((IMap?)null);
                type = 1;
                expected = Texts.War.NoMap;
                break;
            case "unknown":
                target = "Nowhere";
                expected = Texts.War.UnknownGuild;
                args = ["Nowhere"];
                break;
            case "self":
                target = "Alpha";
                expected = Texts.War.Self;
                break;
            case "own-too-small":
                _options.Guild.WarMinMembers = 2;
                expected = Texts.War.CannotFightOwn;
                args = [2];
                declarer = _eva; // Charlie has one member; Bravo has two
                break;
            case "target-too-small":
                _options.Guild.WarMinMembers = 2;
                target = "Charlie";
                expected = Texts.War.CannotFightTheirs;
                args = ["Charlie", 2];
                break;
            case "own-no-ladder":
                await SetLadderAsync(_alpha, 0);
                expected = Texts.War.CannotFightOwn;
                args = [1];
                break;
            case "target-no-ladder":
                await SetLadderAsync(_bravo, 0);
                expected = Texts.War.CannotFightTheirs;
                args = ["Bravo", 1];
                break;
            case "leader-offline":
                _online.Remove(_cris);
                expected = Texts.War.LeaderOffline;
                args = ["Bravo"];
                break;
            case "target-busy":
                await StartWarAsync(); // Alpha and Bravo fight; Charlie asks Bravo
                declarer = _eva;
                expected = Texts.War.TargetBusy;
                args = ["Bravo"];
                break;
            default: // already: a declaration of the other guild waits
                await _wars.DeclareAsync(_cris.Entity, "Alpha", 0);
                expected = Texts.War.Already;
                args = [];
                break;
        }

        var before = (await RowsAsync()).Length;
        if (rule == "own-too-small") target = "Bravo";
        await _wars.DeclareAsync(declarer.Entity, target, type);

        declarer.Chat.Should().Contain(Say(expected, args));
        (await RowsAsync()).Length.Should().Be(before);
    }

    private async Task SetLadderAsync(uint guild, int points)
    {
        await using var scope = _services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.Where(x => x.Id == guild)
            .ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, points));
    }

    [Fact]
    public async Task Declare_CountsADeclarationWrittenAndNotYetKnownHereAsync()
    {
        _options.Guild.WarMaxAsked = 1;
        var now = _time.GetUtcNow().UtcDateTime;
        // another guild's declaration against Bravo is written; this process has not taken it in yet
        await new GuildWarStore(_services.GetRequiredService<IServiceScopeFactory>())
            .DeclareAsync(_charlie, _bravo, _charlie, 0, now, now.AddMinutes(5), TimeSpan.Zero, int.MaxValue, TestContext.Current.CancellationToken);

        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);

        _ana.Chat.Should().Contain(Say(Texts.War.AskedTooMuch, "Bravo"));
        (await RowsAsync()).Should().ContainSingle();
    }

    // not on SQLite, which has one writer at a time: nothing there can wait for one row while it holds another
    [Theory]
    [InlineData(DatabaseProvider.MYSQL)]
    [InlineData(DatabaseProvider.POSTGRESQL)]
    public async Task TheEndOfAWar_TakesTheGuildRowsLowestFirstAsync(DatabaseProvider provider)
    {
        var ct = TestContext.Current.CancellationToken;
        await StartWarAsync();
        var war = (await RowsAsync()).Single();
        await using var scope = _services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        await using var other = await db.Database.BeginTransactionAsync(ct); // a flow that takes both rows, as a declaration does
        await Guild.LockAsync(db, _alpha, ct);
        var store = new GuildWarStore(_services.GetRequiredService<IServiceScopeFactory>());

        // Bravo wins: the guild of the higher id is the first the ladder writes
        var end = Task.Run(() => store.EndAsync(war.Id, 0, 10, 0, 10, 1, _time.GetUtcNow().UtcDateTime, TimeSpan.FromDays(1), token: ct), ct);
        await Task.Delay(TimeSpan.FromSeconds(1), ct); // until the end waits for a row
        await Guild.LockAsync(db, _bravo, ct);
        await other.CommitAsync(ct);

        (await end).Should().NotBeNull($"{provider}: neither waits for the other");
    }

    [Fact]
    public async Task Declare_TwiceFromTheSameGuild_IsRefusedWhileTheFirstWaitsAsync()
    {
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        await _wars.DeclareAsync(_ana.Entity, "Charlie", 0);

        _ana.Chat.Should().Contain(Say(Texts.War.OwnBusy));
        (await RowsAsync()).Should().ContainSingle();
    }

    // ---- answering

    [Fact]
    public async Task Accept_StartsTheCountdown_AndTheWarRunsOnlyWhenItEndsAsync()
    {
        await DeclareAndAcceptAsync();

        var row = (await RowsAsync()).Single();
        row.Status.Should().Be(GuildWarStatus.Waiting);
        foreach (var bot in new[] { _ana, _ben, _cris, _dora })
        {
            bot.Chat.Should().Contain(Say(Texts.War.Accepted, "Alpha", "Bravo", 60));
            bot.States.Should().Contain(s => s.Phase == GuildWarPhase.WaitStart);
        }

        _eva.Chat.Should().NotContain(c => c.Contains("Alpha"));
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeFalse("it does not run yet");

        await AdvanceAsync(TimeSpan.FromSeconds(59));
        (await RowsAsync()).Single().Status.Should().Be(GuildWarStatus.Waiting);
        await AdvanceAsync(TimeSpan.FromSeconds(1));

        (await RowsAsync()).Single().Status.Should().Be(GuildWarStatus.OnWar);
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeTrue();
        _wars.AreEnemies(_dora.Entity, _ben.Entity).Should().BeTrue();
        _wars.AreEnemies(_ben.Entity, _eva.Entity).Should().BeFalse();
        _wars.AreEnemies(_ben.Entity, _ana.Entity).Should().BeFalse("same guild");
        _ben.Chat.Should().Contain(Say(Texts.War.Started, "Bravo", 30));
        _ben.States.Should().Contain(s => s.Phase == GuildWarPhase.OnWar && s.Enemy == _bravo);
        _eva.Listed.Should().ContainSingle(p => p.First == _alpha && p.Second == _bravo, "everyone online sees who is at war");
    }

    [Fact]
    public async Task Accept_OnlyTheTargetLeader_OnlyWhenAsked_AndOnlyBeforeItRunsOutAsync()
    {
        await _wars.AcceptAsync(_cris.Entity, "Alpha");
        _cris.Chat.Should().Contain(Say(Texts.War.NoDeclaration, "Alpha"));

        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        await _wars.AcceptAsync(_dora.Entity, "Alpha");
        _dora.Chat.Should().Contain(Say(Texts.War.NotLeader));
        await _wars.AcceptAsync(_ana.Entity, "Bravo");
        _ana.Chat.Should().Contain(Say(Texts.War.NoDeclaration, "Bravo"), "the declaring guild cannot accept its own");
        (await RowsAsync()).Single().Status.Should().Be(GuildWarStatus.Declared);

        _time.Advance(TimeSpan.FromMinutes(_options.Guild.DeclarationMinutes));
        await _wars.AcceptAsync(_cris.Entity, "Alpha");
        _cris.Chat.Should().Contain(Say(Texts.War.Expired, "Alpha", "Bravo"));
        (await RowsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Accept_WhenAGuildCannotFightAnyMore_DropsTheDeclarationAsync()
    {
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        _options.Guild.WarMinMembers = 3;

        await _wars.AcceptAsync(_cris.Entity, "Alpha");

        (await RowsAsync()).Should().BeEmpty();
        _cris.Chat.Should().Contain(Say(Texts.War.Cancelled, "Alpha", "Bravo"));
        _ana.Chat.Should().Contain(Say(Texts.War.Cancelled, "Alpha", "Bravo"));
    }

    [Fact]
    public async Task Refuse_DropsIt_TellsTheAsker_AndTheSamePairCoolsDownAsync()
    {
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);

        await _wars.RefuseAsync(_eva.Entity, "Alpha"); // not the asked guild
        _eva.Chat.Should().Contain(Say(Texts.War.NoDeclaration, "Alpha"));
        await _wars.RefuseAsync(_ben.Entity, "Alpha"); // a member: memory says it is not the leader
        _ben.Chat.Should().Contain(Say(Texts.War.NotLeader));
        await _wars.RefuseAsync(_dora.Entity, "Alpha");
        _dora.Chat.Should().Contain(Say(Texts.War.NotLeader));
        (await RowsAsync()).Should().ContainSingle();

        await _wars.RefuseAsync(_cris.Entity, "Alpha");

        (await RowsAsync()).Should().BeEmpty();
        _cris.Chat.Should().Contain(Say(Texts.War.Refused, "Alpha"));
        _ana.Chat.Should().Contain(Say(Texts.War.RefusedBy, "Bravo"));
        _ana.States.Should().Contain(s => s.Phase == GuildWarPhase.Refuse);

        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        _ana.Chat.Should().Contain(Say(Texts.War.Cooldown, 10, "Bravo"));
        _time.Advance(TimeSpan.FromMinutes(_options.Guild.DeclareCooldownMinutes));
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        (await RowsAsync()).Should().ContainSingle("the cooldown is over");
    }

    [Fact]
    public async Task Declaration_RunsOutByItself_TellsTheLeaders_AndCoolsTheSamePairAsync()
    {
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);

        await AdvanceAsync(TimeSpan.FromMinutes(_options.Guild.DeclarationMinutes) - TimeSpan.FromSeconds(1));
        (await RowsAsync()).Should().ContainSingle();
        await AdvanceAsync(TimeSpan.FromSeconds(1));

        (await RowsAsync()).Should().BeEmpty();
        _ana.Chat.Should().Contain(Say(Texts.War.Expired, "Alpha", "Bravo"));
        _cris.Chat.Should().Contain(Say(Texts.War.Expired, "Alpha", "Bravo"));
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        _ana.Chat.Should().Contain(c => c.Contains(" before declaring war on Bravo"));
    }

    [Fact]
    public async Task Start_WhenAGuildFellBelowTheMinimum_CancelsTheWarAsync()
    {
        _options.Guild.WarMinMembers = 2;
        await DeclareAndAcceptAsync();
        await using (var scope = _services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().RemoveMemberAsync(BEN);
        }

        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarStartSeconds));

        (await RowsAsync()).Should().BeEmpty();
        _cris.Chat.Should().Contain(Say(Texts.War.Cancelled, "Alpha", "Bravo"));
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeFalse();
        _wars.IsAtWar(_alpha).Should().BeFalse();
    }

    // ---- points

    [Fact]
    public async Task Kill_ScoresTheVictimsLevel_ForTheKillersGuild_AndTellsBothGuildsAsync()
    {
        await StartWarAsync();

        _wars.Killed(_ben.Entity, _dora.Entity).Should().BeTrue();
        _wars.Killed(_dora.Entity, _ben.Entity).Should().BeTrue();
        _wars.Killed(_ben.Entity, _dora.Entity).Should().BeTrue("the same victim again, a moment later, scores half");

        _ana.Points.Last().Should().BeEquivalentTo(new { Gaining = _alpha, Other = _bravo, Points = 45 });
        _cris.Points.Last().Should().BeEquivalentTo(new { Gaining = _alpha, Other = _bravo, Points = 45 });
        _dora.Points.Select(p => (p.Gaining, p.Points)).Should().Contain([(_alpha, 30), (_bravo, 10), (_alpha, 45)]);
        _eva.Points.Should().BeEmpty();
    }

    [Fact]
    public async Task Kill_OutsideAWar_Or_WithinAGuild_Or_OfAnotherGuild_ScoresNothingAsync()
    {
        _wars.Killed(_ben.Entity, _dora.Entity).Should().BeFalse("no war");
        await DeclareAndAcceptAsync();
        _wars.Killed(_ben.Entity, _dora.Entity).Should().BeFalse("it waits to start");
        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarStartSeconds));
        _wars.Killed(_ben.Entity, _ana.Entity).Should().BeFalse("same guild");
        _wars.Killed(_ben.Entity, _eva.Entity).Should().BeFalse("not the enemy");

        _ben.Points.Should().BeEmpty();
    }

    [Fact]
    public async Task Scores_AreWrittenEveryTenSeconds_AndWithTheEndAsync()
    {
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity);

        await AdvanceAsync(TimeSpan.FromSeconds(9));
        (await RowsAsync()).Single().ScoreA.Should().Be(0);
        await AdvanceAsync(TimeSpan.FromSeconds(2));
        (await RowsAsync()).Single().ScoreA.Should().Be(30);
    }

    // ---- the end

    [Fact]
    public async Task End_TheHigherScoreWins_TheLadderMoves_AndEveryoneIsToldAsync()
    {
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity); // Alpha 30
        _wars.Killed(_dora.Entity, _ben.Entity); // Bravo 10

        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));

        var row = (await RowsAsync()).Single();
        (row.Status, row.WinnerId, row.ScoreA, row.ScoreB).Should().Be((GuildWarStatus.Ended, _alpha, 30, 10));
        var (alpha, bravo) = (await GuildRowAsync(_alpha), await GuildRowAsync(_bravo));
        (alpha.LadderPoints, alpha.Wins, alpha.Losses, alpha.Draws).Should().Be((1050, 1u, 0u, 0u));
        (bravo.LadderPoints, bravo.Wins, bravo.Losses, bravo.Draws).Should().Be((930, 0u, 1u, 0u));
        _ben.Chat.Should().Contain(Say(Texts.War.Won, "Bravo", 30, 10)).And.Contain(Say(Texts.War.Ladder, 1050));
        _dora.Chat.Should().Contain(Say(Texts.War.Lost, "Alpha", 10, 30)).And.Contain(Say(Texts.War.Ladder, 930));
        _ben.States.Should().Contain(s => s.Phase == GuildWarPhase.End);
        _eva.Ended.Should().ContainSingle(p => p.First == _alpha && p.Second == _bravo);
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeFalse();
        _wars.IsAtWar(_alpha).Should().BeFalse();
    }

    [Fact]
    public async Task End_Draw_ChangesNoPoints_AndCountsOneDrawForEachAsync()
    {
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity); // 30
        for (var i = 0; i < 3; i++)
        {
            _time.Advance(TimeSpan.FromMinutes(_options.Guild.RepeatKillMinutes + 1)); // each kill of Ben counts in full again
            _wars.Killed(_dora.Entity, _ben.Entity); // 10, 20, 30: a tie
        }

        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));

        var row = (await RowsAsync()).Single();
        (row.Status, row.WinnerId).Should().Be((GuildWarStatus.Ended, null));
        foreach (var id in new[] { _alpha, _bravo })
        {
            var guild = await GuildRowAsync(id);
            (guild.LadderPoints, guild.Wins, guild.Losses, guild.Draws).Should().Be((1000, 0u, 0u, 1u));
        }

        _ben.Chat.Should().Contain(Say(Texts.War.Draw, "Bravo", 30, 30));
    }

    [Fact]
    public async Task End_TheSamePairAgainWithin12Hours_GivesTheWinnerHalfTheGainAsync()
    {
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity);
        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));
        (await GuildRowAsync(_bravo)).LadderPoints.Should().Be(930);

        _time.Advance(TimeSpan.FromMinutes(_options.Guild.DeclareCooldownMinutes));
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity);
        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));

        // 5 % of 930 is 46, halved to 23; the loser pays 7 % of 930 (65) as always
        (await GuildRowAsync(_alpha)).LadderPoints.Should().Be(1050 + 23);
        (await GuildRowAsync(_bravo)).LadderPoints.Should().Be(930 - 65);

        _time.Advance(TimeSpan.FromHours(_options.Guild.LadderRepeatHours));
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity);
        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));
        (await GuildRowAsync(_alpha)).LadderPoints.Should().Be(1050 + 23 + 43, "865 * 5 / 100, whole again after 12 hours");
    }

    [Fact]
    public async Task End_ByAnotherCore_IsNotDoneTwiceAsync()
    {
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity);
        var store = new GuildWarStore(_services.GetRequiredService<IServiceScopeFactory>());
        var id = (await RowsAsync()).Single().Id;

        (await store.EndAsync(id, 30, 0, 1, 0, 1, _time.GetUtcNow().UtcDateTime, TimeSpan.FromHours(12)))!.Winner.Should().Be(_alpha);
        (await store.EndAsync(id, 30, 0, 1, 0, 1, _time.GetUtcNow().UtcDateTime, TimeSpan.FromHours(12))).Should().BeNull();

        (await GuildRowAsync(_alpha)).Wins.Should().Be(1u);
    }

    [Fact]
    public async Task StartWithoutTheDatabase_RefusesDeclarations_AndReadsAgainUntilItWorksAsync()
    {
        var store = new GuildWarStore(_services.GetRequiredService<IServiceScopeFactory>());
        var reads = 0;
        _wars.Dispose();
        _wars = NewManager();
        _wars.ReadWars = async token =>
        {
            if (++reads <= 2) throw new InvalidOperationException("the database is down");
            return await store.LoadAsync(token);
        };

        await _wars.LoadAsync(); // the first read fails
        reads.Should().Be(1);
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        _ana.Chat.Should().Contain(Say(Texts.War.NotReady));
        (await RowsAsync()).Should().BeEmpty("nothing was declared while the wars were not read");

        for (var i = 0; i < 30 && reads < 3; i++) // the loop tries again every few seconds
        {
            _time.Advance(TimeSpan.FromSeconds(1));
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        reads.Should().Be(3, "two failed reads, then the one that works");
        await Task.Delay(50, TestContext.Current.CancellationToken);
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        (await RowsAsync()).Should().ContainSingle();
    }

    // ---- a restart

    [Fact]
    public async Task Restart_LoadsTheWarsAndTheirScores_AndTheClockFinishesWhatIsDueAsync()
    {
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity);
        await AdvanceAsync(TimeSpan.FromSeconds(11)); // the score is written
        _wars.Dispose();

        _wars = NewManager();
        await _wars.LoadWarsAsync();
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeTrue("the war still runs");
        _wars.IsAtWar(_alpha).Should().BeTrue();
        _wars.Killed(_dora.Entity, _ben.Entity);
        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));

        var row = (await RowsAsync()).Single();
        (row.Status, row.ScoreA, row.ScoreB).Should().Be((GuildWarStatus.Ended, 30, 10), "the saved 30 and the new 10");
    }

    [Fact]
    public async Task Restart_ADeclarationThatRanOut_AndAWaitingWarThatIsDue_AreDealtWithAtOnceAsync()
    {
        await DeclareAndAcceptAsync(); // Alpha-Bravo waits
        await _wars.DeclareAsync(_eva.Entity, "Alpha", 0); // refused: Alpha is busy
        _wars.Dispose();
        _time.Advance(TimeSpan.FromMinutes(20)); // the server was off

        _wars = NewManager();
        await _wars.LoadWarsAsync();
        await AdvanceAsync(TimeSpan.Zero);

        (await RowsAsync()).Single().Status.Should().Be(GuildWarStatus.OnWar, "a due start happens at once");
        await AdvanceAsync(TimeSpan.FromMinutes(40));
        (await RowsAsync()).Single().Status.Should().Be(GuildWarStatus.Ended, "and a due end too, with its end time kept");
        (await GuildRowAsync(_alpha)).Draws.Should().Be(1u);
    }

    // ---- members leaving and being expelled

    [Fact]
    public async Task TryRemoveMember_RemovesTheMemberAndStartsTheWaitingTime_OnlyOfThatGuildAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        (await guilds.TryRemoveMemberAsync(_bravo, BEN)).Should().BeFalse("Ben is a member of Alpha, not of Bravo");
        (await guilds.GetJoinPenaltyAsync(BEN)).WithdrawDays.Should().Be(0);

        (await guilds.TryRemoveMemberAsync(_alpha, BEN)).Should().BeTrue();
        (await db.GuildMembers.AsNoTracking().AnyAsync(x => x.PlayerId == BEN)).Should().BeFalse();
        (await db.Players.AsNoTracking().FirstAsync(x => x.Id == BEN)).GuildId.Should().BeNull();
        (await guilds.GetJoinPenaltyAsync(BEN)).WithdrawDays.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task TryRemoveMember_IsRefusedWhileTheGuildWaitsToFightOrFights_AndNothingChangesAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);

        await _wars.AcceptAsync(_cris.Entity, "Alpha");
        (await guilds.TryRemoveMemberAsync(_alpha, BEN)).Should().BeFalse("waiting to start");
        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarStartSeconds));
        (await guilds.TryRemoveMemberAsync(_alpha, BEN)).Should().BeFalse("running");
        (await scope.ServiceProvider.GetRequiredService<GameDbContext>().GuildMembers.AsNoTracking().AnyAsync(x => x.PlayerId == BEN)).Should().BeTrue();
        (await guilds.GetJoinPenaltyAsync(BEN)).WithdrawDays.Should().Be(0, "a refused removal starts no waiting time");
    }

    [Fact]
    public async Task SetMemberRank_GivesRanksTwoToFifteen_OnlyToMembersOfThatGuild_AndNeverToTheOwnerAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        var db = scope.ServiceProvider.GetRequiredService<GameDbContext>();
        (await guilds.SetMemberRankAsync(_alpha, BEN, 6)).Should().BeTrue();
        (await db.GuildMembers.AsNoTracking().SingleAsync(x => x.PlayerId == BEN)).RankPosition.Should().Be(6);
        (await guilds.SetMemberRankAsync(_alpha, BEN, 1)).Should().BeFalse("rank 1 is the owner's");
        (await guilds.SetMemberRankAsync(_alpha, BEN, 16)).Should().BeFalse("there are 15 ranks");
        (await guilds.SetMemberRankAsync(_bravo, BEN, 5)).Should().BeFalse("Ben is not in Bravo");
        (await guilds.SetMemberRankAsync(_alpha, ANA, 5)).Should().BeFalse("the owner keeps rank 1");
        (await db.GuildMembers.AsNoTracking().SingleAsync(x => x.PlayerId == ANA)).RankPosition.Should().Be(1);
    }

    /// <summary>
    /// A removal and the accept of a war on the same guild: the accept is half done (its transaction holds the guild's row, the war is
    /// Waiting but not committed) when the removal starts. The removal waits for it and then sees the war: the war wins, nobody leaves.
    /// </summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
#pragma warning disable xUnit1026 // the provider picks the database (TestDatabases.CurrentProvider), not the body
    public Task MemberRemovalRacingTheAccept_WaitsForIt_AndIsRefusedAsync(DatabaseProvider provider) => RemovalRacingTheAcceptAsync(false);

    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public Task DisbandRacingTheAccept_WaitsForIt_AndIsRefusedAsync(DatabaseProvider provider) => RemovalRacingTheAcceptAsync(true);
#pragma warning restore xUnit1026

    private async Task RemovalRacingTheAcceptAsync(bool disband)
    {
        var ct = TestContext.Current.CancellationToken;
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        var war = (await RowsAsync()).Single();
        await using var acceptScope = _services.CreateAsyncScope();
        var acceptDb = acceptScope.ServiceProvider.GetRequiredService<GameDbContext>();
        await using var accepting = await acceptDb.Database.BeginTransactionAsync(ct);
        await acceptDb.Guilds.Where(x => x.Id == _alpha).ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints), ct);

        await acceptDb.GuildWars.Where(x => x.Id == war.Id).ExecuteUpdateAsync(x => x.SetProperty(w => w.Status, GuildWarStatus.Waiting)
            .SetProperty(w => w.StartsAt, DateTime.UtcNow).SetProperty(w => w.EndsAt, DateTime.UtcNow.AddMinutes(5)), ct);

        var removal = Task.Run(async () =>
        {
            await using var scope = _services.CreateAsyncScope();
            var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
            return disband ? await guilds.TryDisbandGuildAsync(_alpha, ANA) : await guilds.TryRemoveMemberAsync(_alpha, BEN);
        }, ct);
        await Task.Delay(300, ct);
        removal.IsCompleted.Should().BeFalse("the removal waits for the row of the guild");

        await accepting.CommitAsync(ct);

        (await removal).Should().BeFalse("the war was accepted first");
        await using var check = _services.CreateAsyncScope();
        (await check.ServiceProvider.GetRequiredService<GameDbContext>().GuildMembers.AsNoTracking().AnyAsync(x => x.PlayerId == BEN, ct)).Should().BeTrue();
    }

    /// <summary>
    /// A declaration from another core arrives before the read at start: the war is in memory already. The read then adds the wars that
    /// are not in memory (the other one of the database) and not the one that is: each war once.
    /// </summary>
    [Fact]
    public async Task ReadingTheWars_AfterTheMessageOfOne_AddsTheOthers_AndNotThatOneAgainAsync()
    {
        var fresh = NewManager();
        var soon = DateTime.UtcNow.AddMinutes(5);
        fresh.Apply(new GuildWarManager.Message
        {
            OwnerCore = Guid.NewGuid(), Kind = GuildWarManager.MessageKind.Declared, WarId = 77, A = _alpha, B = _bravo, NameA = "Alpha",
            NameB = "Bravo", DeclaredBy = _alpha, ExpiresAt = soon
        });
        fresh.WarCount.Should().Be(1, "the message put the war in memory");

        fresh.ReadWars = _ => Task.FromResult(new[]
        {
            new StoredWar(77, _alpha, _bravo, "Alpha", "Bravo", _alpha, 0, GuildWarStatus.Declared, soon, null, null, null, 0, 0),
            new StoredWar(78, _alpha, _charlie, "Alpha", "Charlie", _alpha, 0, GuildWarStatus.Declared, soon, null, null, null, 0, 0),
        });
        await fresh.LoadWarsAsync();

        fresh.WarCount.Should().Be(2, "war 77 once, and war 78 that only the read knew");
        fresh.Dispose();
    }

    /// <summary>A war message that came before the read at start put the war in memory: the read does not add it a second time</summary>
    [Fact]
    public async Task ReadingTheWars_TwiceOrAfterTheirMessage_KeepsEachWarOnceAsync()
    {
        await StartWarAsync();
        _wars.WarCount.Should().Be(1);
        var fresh = NewManager();
        await fresh.LoadWarsAsync();
        await fresh.LoadWarsAsync(); // the read again (the retry of the start, or a message that came first)
        fresh.WarCount.Should().Be(1);
        fresh.Dispose();
    }

    // ---- disbanding and deleting

    [Fact]
    public async Task Disband_IsRefusedWhileTheGuildWaitsToFightOrFights_AndNotForADeclarationAsync()
    {
        await using var scope = _services.CreateAsyncScope();
        var guilds = scope.ServiceProvider.GetRequiredService<IGuildManager>();
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        (await guilds.IsAtWarAsync(_alpha)).Should().BeFalse("a declaration holds nothing");

        await _wars.AcceptAsync(_cris.Entity, "Alpha");
        (await guilds.IsAtWarAsync(_alpha)).Should().BeTrue();
        (await guilds.IsAtWarAsync(_charlie)).Should().BeFalse();
        (await guilds.TryDisbandGuildAsync(_bravo, CRIS)).Should().BeFalse("waiting to start");
        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarStartSeconds));
        (await guilds.TryDisbandGuildAsync(_alpha, ANA)).Should().BeFalse("running");
        (await guilds.GetGuildByIdAsync(_alpha)).Should().NotBeNull();

        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));
        (await guilds.TryDisbandGuildAsync(_alpha, ANA)).Should().BeTrue("the war is over");
        (await guilds.GetGuildByIdAsync(_alpha)).Should().BeNull();
    }

    [Fact]
    public async Task Disband_WithOnlyADeclaration_DeletesItWithTheGuildAsync()
    {
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        await using var scope = _services.CreateAsyncScope();

        (await scope.ServiceProvider.GetRequiredService<IGuildManager>().TryDisbandGuildAsync(_alpha, ANA)).Should().BeTrue();
        _wars.GuildGone(_alpha, "Alpha");

        (await RowsAsync()).Should().BeEmpty();
        await _wars.DeclareAsync(_cris.Entity, "Charlie", 0);
        (await RowsAsync()).Should().ContainSingle("Bravo is free to ask another guild");
    }

    [Fact]
    public async Task StaffDelete_OfAGuildAtWar_EndsItWithoutAResult_AndTellsTheOtherGuildAsync()
    {
        await StartWarAsync();
        await using (var scope = _services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().RemoveGuildAsync(_bravo);
        }

        _wars.GuildGone(_bravo, "Bravo");

        (await RowsAsync()).Should().BeEmpty("the war rows go with the guild");
        _ben.Chat.Should().Contain(Say(Texts.War.Gone, "Bravo"));
        _ben.States.Should().Contain(s => s.Phase == GuildWarPhase.End);
        _eva.Ended.Should().ContainSingle();
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeFalse();
        (await GuildRowAsync(_alpha)).LadderPoints.Should().Be(1000);
    }

    // ---- login

    [Fact]
    public async Task Login_GetsTheRunningWars_AndThePlayersOwnWarAndScoresAsync()
    {
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity);

        var late = Online(77, "Late", _alpha, 20);
        var stranger = Online(78, "Stranger", null, 20);
        _wars.Enter(late.Entity);
        _wars.Enter(stranger.Entity);

        late.Listed.Should().ContainSingle(p => p.First == _alpha && p.Second == _bravo);
        late.States.Should().ContainSingle(s => s.Phase == GuildWarPhase.OnWar && s.Enemy == _bravo);
        late.Points.Select(p => (p.Gaining, p.Points)).Should().Contain([(_alpha, 30), (_bravo, 0)]);
        stranger.Listed.Should().ContainSingle();
        stranger.States.Should().BeEmpty();
    }

    // ---- the hit rule

    [Fact]
    public async Task CanAttack_EnemiesMayHitAcrossPartyAndEmpire_AndOnlyWhileTheWarRunsAsync()
    {
        var pvp = new PvpManager(_world, new EventSystem(), _time, _wars);
        var party = new PartyData { LeaderId = 1 };
        _ben.Entity.Party.Returns(party);
        _dora.Entity.Party.Returns(party); // the same party: protects nobody from an enemy
        _ben.Entity.Empire.Returns(EEmpire.SHINSOO);
        _dora.Entity.Empire.Returns(EEmpire.SHINSOO);

        pvp.CanAttack(_ben.Entity, _dora.Entity).Should().BeFalse("no war: the same party");
        await StartWarAsync();
        pvp.CanAttack(_ben.Entity, _dora.Entity).Should().BeTrue();
        pvp.CanAttack(_dora.Entity, _ben.Entity).Should().BeTrue();
        pvp.CanAttack(_ben.Entity, _eva.Entity).Should().BeFalse("another guild, same empire, no duel");
        pvp.CanAttack(_ben.Entity, _ben.Entity).Should().BeFalse("never oneself");
        pvp.CanAttack(_ben.Entity, _ana.Entity).Should().BeFalse("the same guild");

        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));
        pvp.CanAttack(_ben.Entity, _dora.Entity).Should().BeFalse("the war is over");
    }

    [Fact]
    public async Task WarKill_IsNotADuelDeath_AndAPlainKillIsNotAWarKillAsync()
    {
        var pvp = new PvpManager(_world, new EventSystem(), _time, _wars);
        pvp.WarKill(_ben.Entity, _dora.Entity).Should().BeFalse("no war");
        await StartWarAsync();
        pvp.WarKill(_ben.Entity, _dora.Entity).Should().BeTrue();
        pvp.WarKill(_ben.Entity, _eva.Entity).Should().BeFalse();
        new PvpManager(_world, new EventSystem(), _time).WarKill(_ben.Entity, _dora.Entity).Should().BeFalse("no rules, no war");
    }

    // ---- two flows at once

    [Fact]
    public async Task TwoDeclarationsFromOneGuildAtOnce_WriteOneAsync()
    {
        await Task.WhenAll(_wars.DeclareAsync(_ana.Entity, "Bravo", 0), _wars.DeclareAsync(_ana.Entity, "Charlie", 0));

        (await RowsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Store_Declare_TwiceForOnePair_IsRefusedByTheDatabaseAsync()
    {
        var store = new GuildWarStore(_services.GetRequiredService<IServiceScopeFactory>());
        var now = DateTime.UtcNow;

        (await store.DeclareAsync(_bravo, _alpha, _bravo, 0, now, now.AddMinutes(5), TimeSpan.FromMinutes(10))).Should().NotBe(0u);
        (await store.DeclareAsync(_alpha, _bravo, _alpha, 0, now, now.AddMinutes(5), TimeSpan.FromMinutes(10))).Should().Be(0u);
        (await store.DeclareAsync(_alpha, 9999, _alpha, 0, now, now.AddMinutes(5), TimeSpan.FromMinutes(10))).Should().Be(0u, "the guild is gone");
        var row = (await RowsAsync()).Single();
        (row.GuildAId, row.GuildBId).Should().Be((_alpha, _bravo), "the lower id is always first");
    }

    /// <summary>The write of a war's life, on every provider: declare, accept, start, scores, end with the ladder in one transaction</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Store_WholeLife_OnEveryProviderAsync(DatabaseProvider provider)
    {
        _ = provider; // InitializeAsync built the database for it
        var store = new GuildWarStore(_services.GetRequiredService<IServiceScopeFactory>());
        var now = DateTime.UtcNow;
        var id = await store.DeclareAsync(_alpha, _bravo, _alpha, 0, now, now.AddMinutes(5), TimeSpan.FromMinutes(10));
        id.Should().NotBe(0u);
        (await store.StartAsync(id)).Should().BeFalse("only a waiting war starts");
        (await store.AcceptAsync(id, now.AddMinutes(1), now.AddMinutes(31))).Should().Be(AcceptResult.Done);
        (await store.AcceptAsync(id, now, now)).Should().Be(AcceptResult.Gone, "answered once");
        (await store.StartAsync(id)).Should().BeTrue();
        await store.SaveScoresAsync(id, 30, 10, 3, 1);
        (await store.LoadAsync()).Should().ContainSingle(w => w.Status == GuildWarStatus.OnWar && w.ScoreA == 30 && w.NameB == "Bravo");

        var end = await store.EndAsync(id, 30, 10, 3, 1, 1, now.AddMinutes(31), TimeSpan.FromHours(12));

        end.Should().BeEquivalentTo(new WarEnd(_alpha, 50, 70, 1050, 930));
        (await store.LoadAsync()).Should().BeEmpty();
        (await GuildRowAsync(_alpha)).LadderPoints.Should().Be(1050);
        (await GuildRowAsync(_bravo)).LadderPoints.Should().Be(930);
        await store.DropAsync(id, now);
        (await RowsAsync()).Should().ContainSingle("an ended war is history: it is not deleted");
    }

    // ---- the review of the guild wars: time, races, real fights, pace

    [Fact]
    public async Task Over_AtEndsAt_NoHitAndNoPoint_BeforeAnythingIsWrittenAsync()
    {
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity).Should().BeTrue();
        _time.Advance(TimeSpan.FromSeconds(_options.Guild.WarSeconds));

        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeFalse("the time is up, even before the clock ran");
        _wars.Killed(_dora.Entity, _ben.Entity).Should().BeFalse("no point after the time is up");
        _wars.Advance(); // the end write is in flight now, nothing is written yet by this thread
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeFalse();
        _wars.Killed(_dora.Entity, _ben.Entity).Should().BeFalse();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (_wars.Working) await Task.Delay(5, limit.Token);

        var row = (await RowsAsync()).Single();
        (row.Status, row.ScoreA, row.ScoreB).Should().Be((GuildWarStatus.Ended, 30, 0), "the point after the end was not counted");
    }

    private async Task<(GuildWarStore Store, uint Id)> WarOnTheStoreAsync(uint first, uint second, DateTime now)
    {
        var store = new GuildWarStore(_services.GetRequiredService<IServiceScopeFactory>());
        var id = await store.DeclareAsync(first, second, first, 0, now, now.AddMinutes(5), TimeSpan.FromMinutes(10));
        id.Should().NotBe(0u);
        return (store, id);
    }

    /// <summary>Four processes end the same war at the same instant: one writes the result and the counts, the others write nothing</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Store_End_ManyAtOnce_OnlyOneWritesAsync(DatabaseProvider provider)
    {
        _ = provider;
        var now = DateTime.UtcNow;
        var (store, id) = await WarOnTheStoreAsync(_alpha, _bravo, now);
        (await store.AcceptAsync(id, now, now.AddMinutes(30))).Should().Be(AcceptResult.Done);
        (await store.StartAsync(id)).Should().BeTrue();

        var ends = await Task.WhenAll(Enumerable.Range(0, 4)
            .Select(_ => store.EndAsync(id, 30, 10, 3, 1, 1, now.AddMinutes(30), TimeSpan.FromHours(12))));

        ends.Count(e => e is not null).Should().Be(1);
        var (alpha, bravo) = (await GuildRowAsync(_alpha), await GuildRowAsync(_bravo));
        (alpha.LadderPoints, alpha.Wins, alpha.Losses).Should().Be((1050, 1u, 0u));
        (bravo.LadderPoints, bravo.Wins, bravo.Losses).Should().Be((930, 0u, 1u));
    }

    /// <summary>Two accepts that name the same guild at the same instant: the database lets one war wait, the other finds the guild busy</summary>
    [Theory]
    [MemberData(nameof(TestDatabases.All), MemberType = typeof(TestDatabases))]
    public async Task Store_Accept_TwoWarsOfOneGuildAtOnce_OnlyOneWaitsAsync(DatabaseProvider provider)
    {
        _ = provider;
        var now = DateTime.UtcNow;
        var (store, first) = await WarOnTheStoreAsync(_alpha, _bravo, now);
        var second = await store.DeclareAsync(_charlie, _alpha, _charlie, 0, now, now.AddMinutes(5), TimeSpan.FromMinutes(10));

        var answers = await Task.WhenAll(store.AcceptAsync(first, now, now.AddMinutes(30)), store.AcceptAsync(second, now, now.AddMinutes(30)));

        answers.Should().BeEquivalentTo([AcceptResult.Done, AcceptResult.GuildBusy]);
        (await store.LoadAsync()).Count(w => w.Status == GuildWarStatus.Waiting).Should().Be(1);
    }

    [Fact]
    public async Task End_BelowTheMinimumOfKills_IsStillWon_ButTheLadderStaysAsync()
    {
        _options.Guild.LadderMinKills = 2;
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity); // one victim only, however high the score

        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));

        var (alpha, bravo) = (await GuildRowAsync(_alpha), await GuildRowAsync(_bravo));
        (alpha.LadderPoints, alpha.Wins, bravo.LadderPoints, bravo.Losses).Should().Be((1000, 1u, 1000, 1u));
        _ben.Chat.Should().Contain(Say(Texts.War.Won, "Bravo", 30, 0)).And.Contain(Say(Texts.War.Ladder, 1000));
    }

    [Fact]
    public async Task End_WithTheMinimumOfKillsOfDifferentVictims_MovesTheLadderAsync()
    {
        _options.Guild.LadderMinKills = 2;
        await StartWarAsync();
        _wars.Killed(_ben.Entity, _dora.Entity);
        _wars.Killed(_ben.Entity, _cris.Entity);

        await AdvanceAsync(TimeSpan.FromSeconds(_options.Guild.WarSeconds));

        (await GuildRowAsync(_alpha)).LadderPoints.Should().Be(1050);
        (await GuildRowAsync(_bravo)).LadderPoints.Should().Be(930);
        (await RowsAsync()).Single().KillsA.Should().Be(2);
    }

    [Fact]
    public async Task Kill_OfTheSameVictimAgain_ScoresHalfThenNothing_AndInFullAfterTheWindowAsync()
    {
        await StartWarAsync();

        _wars.Killed(_ben.Entity, _dora.Entity); // 30
        _wars.Killed(_ben.Entity, _dora.Entity); // + 15
        _wars.Killed(_ben.Entity, _dora.Entity).Should().BeTrue("still a war kill, which costs no alignment"); // + 0
        _time.Advance(TimeSpan.FromMinutes(_options.Guild.RepeatKillMinutes + 1));
        _wars.Killed(_ben.Entity, _dora.Entity); // + 30 again

        _ana.Points.Where(p => p.Gaining == _alpha).Select(p => p.Points).Should().Equal(30, 45, 45, 75);
    }

    [Fact]
    public async Task Commands_OfOnePlayer_GoAFewSecondsApart_AndOnlyTheLeaderGetsInAsync()
    {
        _options.Guild.WarCommandSeconds = 3;

        await _wars.DeclareAsync(_ben.Entity, "Bravo", 0); // not the leader: memory says so
        _ben.Chat.Should().Contain(Say(Texts.War.NotLeader));
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        await _wars.DeclareAsync(_ana.Entity, "Charlie", 0);

        _ana.Chat.Should().Contain(Say(Texts.War.TooFast));
        (await RowsAsync()).Should().ContainSingle();
        _time.Advance(TimeSpan.FromSeconds(3));
        _wars.Advance();
        await _wars.DeclareAsync(_ana.Entity, "Charlie", 0);
        _ana.Chat.Should().Contain(Say(Texts.War.OwnBusy), "after the pace the command is judged by its own rules");
    }

    [Fact]
    public async Task Declare_OnAGuildThatIsAskedByTooManyAtOnce_IsRefusedAsync()
    {
        _options.Guild.WarMaxAsked = 1;

        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        await _wars.DeclareAsync(_eva.Entity, "Bravo", 0);

        _eva.Chat.Should().Contain(Say(Texts.War.AskedTooMuch, "Bravo"));
        (await RowsAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Cooldown_OfAPair_SurvivesARestart_ItIsReadFromTheRowsAsync()
    {
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        await _wars.RefuseAsync(_cris.Entity, "Alpha");
        _wars.Dispose();
        _wars = NewManager();
        await _wars.LoadAsync();

        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);

        _ana.Chat.Should().Contain(Say(Texts.War.Cooldown, _options.Guild.DeclareCooldownMinutes, "Bravo"));
        _time.Advance(TimeSpan.FromMinutes(_options.Guild.DeclareCooldownMinutes));
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        (await RowsAsync()).Should().ContainSingle(w => w.Status == GuildWarStatus.Declared);
    }

    [Fact]
    public async Task StartedFromTheCache_IsBelievedOnlyIfTheRowSaysSoAsync()
    {
        var second = new List<Bot>();
        var (ben2, dora2) = (Online(BEN, "Ben", _alpha, 10, second), Online(DORA, "Dora", _bravo, 30, second));
        await using var core2 = new Core2(NewManager(WorldOf(second)));
        await core2.Wars.LoadAsync();
        await DeclareAndAcceptAsync(); // core 1 only: core 2 hears of both
        var id = (await RowsAsync()).Single().Id;
        await SettleAsync(() => core2.Wars.IsAtWar(_alpha));
        GuildWarManager.Message Forged(uint war) => new()
        {
            OwnerCore = Guid.NewGuid(), Kind = GuildWarManager.MessageKind.Started, WarId = war, A = _alpha, B = _bravo,
            NameA = "Alpha", NameB = "Bravo", StartsAt = _time.GetUtcNow().UtcDateTime, EndsAt = _time.GetUtcNow().UtcDateTime.AddHours(1)
        };

        await _shared.PublishAsync("guild:war", Forged(id)); // the row is still waiting
        await _shared.PublishAsync("guild:war", Forged(9999)); // no such war
        await Task.Delay(300);
        core2.Wars.AreEnemies(ben2.Entity, dora2.Entity).Should().BeFalse("the row does not say the war runs");

        (await new GuildWarStore(_services.GetRequiredService<IServiceScopeFactory>()).StartAsync(id)).Should().BeTrue();
        await _shared.PublishAsync("guild:war", Forged(id));
        await SettleAsync(() => core2.Wars.AreEnemies(ben2.Entity, dora2.Entity));
    }

    // ---- two core processes on one database and one shared cache

    private static IWorld WorldOf(List<Bot> online)
    {
        var world = Substitute.For<IWorld>();
        world.GetPlayers().Returns(_ => online.Select(b => b.Entity).ToList());
        world.GetPlayerByPid(Arg.Any<uint>()).Returns(c => online.Select(b => b.Entity).FirstOrDefault(p => p.Player.Id == c.Arg<uint>()));
        return world;
    }

    private static async Task SettleAsync(Func<bool> done)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (!done()) await Task.Delay(5, limit.Token);
    }

    [Fact]
    public async Task TwoCores_ADeclaration_AnAnswer_APoint_AndTheEnd_ReachThePlayersOfBothAsync()
    {
        // core 1 has the players of the seed; core 2 has its own bots of the same characters
        var second = new List<Bot>();
        var (ben2, cris2, dora2) = (Online(BEN, "Ben", _alpha, 10, second), Online(CRIS, "Cris", _bravo, 1, second), Online(DORA, "Dora", _bravo, 30, second));
        var ana2 = Online(ANA, "Ana", _alpha, 1, second);
        await using var core2 = new Core2(NewManager(WorldOf(second)));
        await core2.Wars.LoadAsync();
        await _wars.LoadAsync();

        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0); // on core 1
        await SettleAsync(() => cris2.States.Any(s => s.Phase == GuildWarPhase.ReceiveDeclare));
        cris2.Chat.Should().Contain(Say(Texts.War.Asked, "Alpha"), "the leader on core 2 is asked");
        ana2.States.Should().Contain(s => s.Phase == GuildWarPhase.SendDeclare);

        await core2.Wars.AcceptAsync(cris2.Entity, "Alpha"); // answered on core 2
        await SettleAsync(() => _ben.States.Any(s => s.Phase == GuildWarPhase.WaitStart));
        _ana.States.Should().Contain(s => s.Phase == GuildWarPhase.WaitStart);
        (await RowsAsync()).Single().Status.Should().Be(GuildWarStatus.Waiting);

        // both clocks reach the start: one core writes it, both tell their own players, once
        _time.Advance(TimeSpan.FromSeconds(_options.Guild.WarStartSeconds));
        _wars.Advance();
        core2.Wars.Advance();
        await SettleAsync(() => !_wars.Working && !core2.Wars.Working);
        await SettleAsync(() => _ben.States.Any(s => s.Phase == GuildWarPhase.OnWar) && ben2.States.Any(s => s.Phase == GuildWarPhase.OnWar));
        _ben.States.Count(s => s.Phase == GuildWarPhase.OnWar).Should().Be(1);
        ben2.States.Count(s => s.Phase == GuildWarPhase.OnWar).Should().Be(1);
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeTrue();
        core2.Wars.AreEnemies(ben2.Entity, dora2.Entity).Should().BeTrue();

        // a kill on core 2 scores on both
        core2.Wars.Killed(dora2.Entity, ben2.Entity).Should().BeTrue();
        await SettleAsync(() => _ana.Points.Any(p => p.Gaining == _bravo));
        _ana.Points.Last().Points.Should().Be(10);
        _ben.Entity.Player.Level.Should().Be(10);

        // a kill on core 1 for the other side: the totals agree on both
        _wars.Killed(_ben.Entity, _dora.Entity).Should().BeTrue();
        await SettleAsync(() => dora2.Points.Any(p => p.Gaining == _alpha));
        dora2.Points.Last().Points.Should().Be(30);

        // both clocks reach the end: the ladder moves once, and every player is told once
        _time.Advance(TimeSpan.FromSeconds(_options.Guild.WarSeconds));
        _wars.Advance();
        core2.Wars.Advance();
        await SettleAsync(() => !_wars.Working && !core2.Wars.Working);
        await SettleAsync(() => _ben.States.Any(s => s.Phase == GuildWarPhase.End) && dora2.States.Any(s => s.Phase == GuildWarPhase.End));
        (await GuildRowAsync(_alpha)).LadderPoints.Should().Be(1050);
        (await GuildRowAsync(_bravo)).LadderPoints.Should().Be(930);
        _ben.Chat.Count(c => c == Say(Texts.War.Won, "Bravo", 30, 10)).Should().Be(1);
        ben2.Chat.Count(c => c == Say(Texts.War.Won, "Bravo", 30, 10)).Should().Be(1);
        dora2.Chat.Count(c => c == Say(Texts.War.Lost, "Alpha", 10, 30)).Should().Be(1);
        _dora.Chat.Count(c => c == Say(Texts.War.Lost, "Alpha", 10, 30)).Should().Be(1);
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeFalse();
        core2.Wars.AreEnemies(ben2.Entity, dora2.Entity).Should().BeFalse();
    }

    [Fact]
    public async Task TwoCores_ARefusal_AndAGuildGone_ReachTheOtherCoreAsync()
    {
        var second = new List<Bot>();
        var (ana2, cris2) = (Online(ANA, "Ana", _alpha, 1, second), Online(CRIS, "Cris", _bravo, 1, second));
        await using var core2 = new Core2(NewManager(WorldOf(second)));
        await core2.Wars.LoadAsync();
        await _wars.LoadAsync();

        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        await SettleAsync(() => cris2.States.Any(s => s.Phase == GuildWarPhase.ReceiveDeclare));
        await core2.Wars.RefuseAsync(cris2.Entity, "Alpha");
        await SettleAsync(() => _ana.States.Any(s => s.Phase == GuildWarPhase.Refuse));
        _ana.Chat.Should().Contain(Say(Texts.War.RefusedBy, "Bravo"));
        ana2.Chat.Should().Contain(Say(Texts.War.RefusedBy, "Bravo"));
        (await RowsAsync()).Should().BeEmpty();
        await core2.Wars.DeclareAsync(cris2.Entity, "Alpha", 0);
        cris2.Chat.Should().Contain(c => c.Contains(" before declaring war on Alpha"), "core 2 cools the pair too");

        _time.Advance(TimeSpan.FromMinutes(_options.Guild.DeclareCooldownMinutes));
        await StartWarOn2Async(core2, cris2);
        await using (var scope = _services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IGuildManager>().RemoveGuildAsync(_bravo);
        }

        _wars.GuildGone(_bravo, "Bravo");
        await SettleAsync(() => ana2.States.Any(s => s.Phase == GuildWarPhase.End));
        ana2.Chat.Should().Contain(Say(Texts.War.Gone, "Bravo"));
        core2.Wars.AreEnemies(ana2.Entity, cris2.Entity).Should().BeFalse();
    }

    [Fact]
    public async Task ALeaderWhoPlaysOnAnotherProcess_CountsAsOnlineAsync()
    {
        _online.Remove(_cris); // Cris is not on this process
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        _ana.Chat.Should().Contain(Say(Texts.War.LeaderOffline, "Bravo"));

        // what the process Cris is on keeps in the shared cache while he plays
        await _shared.SetAsync("friends:online:cris", "1");
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        _ana.States.Should().Contain(s => s.Phase == GuildWarPhase.SendDeclare);
    }

    [Fact]
    public async Task ARunningMapWarWhoseMapsProcessIsGone_EndsAsADrawAfterTenMinutesAsync()
    {
        _options.Guild.WarArenaMap = "far"; // the substitute world serves no map: this process is not the map's
        var store = new GuildWarStore(_services.GetRequiredService<IServiceScopeFactory>());
        var now = _time.GetUtcNow().UtcDateTime;
        var id = await store.DeclareAsync(_alpha, _bravo, _alpha, 1, now, now.AddMinutes(5), TimeSpan.Zero);
        await store.AcceptAsync(id, now, now.AddHours(48));
        await store.StartAsync(id);
        (await store.TouchHostAsync(id, now)).Should().BeTrue();
        await _wars.LoadWarsAsync();

        await AdvanceAsync(TimeSpan.FromMinutes(9));
        (await RowsAsync()).Single().Status.Should().Be(GuildWarStatus.OnWar, "the map's process was heard of 9 minutes ago");

        await AdvanceAsync(TimeSpan.FromMinutes(2));
        var row = (await RowsAsync()).Single();
        (row.Status, row.WinnerId).Should().Be((GuildWarStatus.Ended, (uint?)null));
        var guild = await GuildRowAsync(_alpha);
        (guild.Draws, guild.LadderPoints).Should().Be((1u, _options.Guild.LadderStart));
        _ana.Chat.Should().Contain(Say(Texts.War.Draw, "Bravo", 0, 0));
        _wars.AreEnemies(_ben.Entity, _dora.Entity).Should().BeFalse();

        (await store.TouchHostAsync(id, _time.GetUtcNow().UtcDateTime)).Should().BeFalse("a process that comes back late does not run it");
    }

    [Theory]
    [InlineData(10, 0, 0, 30, 10, 1)] // both sides empty: the higher score
    [InlineData(10, 0, 0, 10, 30, -1)]
    [InlineData(10, 0, 0, 20, 20, 0)]
    [InlineData(10, 2, 0, 0, 90, 1)] // the side with people, whatever the score
    [InlineData(10, 0, 1, 90, 0, -1)]
    [InlineData(4, 2, 0, 30, 0, 0)] // before 5 minutes: a draw
    [InlineData(4, 0, 0, 30, 10, 0)]
    public void AnEmptySide_DecidesTheWar(int minutes, int thereA, int thereB, int scoreA, int scoreB, int outcome) =>
        LadderRules.EmptySideOutcome(TimeSpan.FromMinutes(minutes), thereA, thereB, scoreA, scoreB).Should().Be(outcome);

    private async Task StartWarOn2Async(Core2 core2, Bot cris2)
    {
        await _wars.DeclareAsync(_ana.Entity, "Bravo", 0);
        await SettleAsync(() => cris2.States.Count(s => s.Phase == GuildWarPhase.ReceiveDeclare) >= 2);
        await core2.Wars.AcceptAsync(cris2.Entity, "Alpha");
        _time.Advance(TimeSpan.FromSeconds(_options.Guild.WarStartSeconds));
        _wars.Advance();
        core2.Wars.Advance();
        await SettleAsync(() => !_wars.Working && !core2.Wars.Working);
        await SettleAsync(() => core2.Wars.AreEnemies(cris2.Entity, _ana.Entity));
    }

    private sealed class Core2(GuildWarManager wars) : IAsyncDisposable
    {
        public GuildWarManager Wars { get; } = wars;

        public ValueTask DisposeAsync()
        {
            Wars.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task CanAttack_EnemiesInADuel_Or_InOnePartyWhileTheyFight_MayHitAsync()
    {
        var pvp = new PvpManager(_world, new EventSystem(), _time, _wars);
        await StartWarAsync();
        pvp.Request(_ben.Entity, _dora.Entity);
        pvp.Request(_dora.Entity, _ben.Entity); // a duel between the two enemies
        pvp.IsDueling(_ben.Entity).Should().BeTrue();

        pvp.CanAttack(_ben.Entity, _dora.Entity).Should().BeTrue();
        pvp.Died(_dora.Entity, _ben.Entity).Should().BeTrue("a death in the duel is a duel death, which gives the war no point");

        // allies in a party with each other stay safe from each other, and a war enemy in the same party is not
        var party = new PartyData { LeaderId = 1 };
        _ben.Entity.Party.Returns(party);
        _ana.Entity.Party.Returns(party);
        pvp.CanAttack(_ben.Entity, _ana.Entity).Should().BeFalse("same guild, same party");
        _dora.Entity.Party.Returns(party);
        pvp.CanAttack(_ben.Entity, _dora.Entity).Should().BeTrue("enemies in one party");
    }
}
