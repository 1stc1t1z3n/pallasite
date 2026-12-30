using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Core.Timekeeping;
using Pallasite.API.Extensions;
using Pallasite.API.Features;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Quest;
using Pallasite.Caching;
using Pallasite.Caching.InMemory;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;
using Pallasite.Networking;

namespace Pallasite.Game.Quest.Scripts;

/// <summary>Who plays, and with what of the realm: the options of <c>--play-quest</c></summary>
internal sealed record QuestPlayOptions(byte Level = 0, EPlayerClassGendered Class = EPlayerClassGendered.WARRIOR_MALE, EEmpire Kingdom = EEmpire.SHINSOO, Language Language = Language.En)
{
    /// <summary>The data folder of the realm: its items, monsters and experience. Without it every number exists and is called what the script calls it</summary>
    public string? Data { get; init; }

    /// <summary>The realm's options: its places, limits and horses</summary>
    public string? Config { get; init; }
}

/// <summary>
/// A quest played with no client, server or database (docs/design/quests/quest-language.md, 8). It is not a second engine: the server's own services are put
/// together without a queue of writes, so nothing is saved and nothing waits, and the same <see cref="ScriptQuest"/> runs for a real <see cref="PlayerEntity"/>
/// who stands on a map that is only a list. Everything runs on the caller's thread and is over when the call returns, but for a talk that waits for its answer
/// </summary>
internal sealed class QuestPlay : IDisposable
{
    private const string EmptyMap = "play";

    private readonly ServiceProvider _services;
    private readonly PlayerEntity _player;
    private readonly PlayMap _map;
    private readonly Clock _clock;
    private readonly PlayConnection _connection;
    private readonly Dictionary<uint, MonsterEntity> _persons = [];
    private readonly Action<string> _say;
    private readonly string _key;
    private QuestStateData[]? _away; // what was saved when he left; null while he plays
    private Task _running = Task.CompletedTask;
    private readonly QuestPlayOptions _options;
    private readonly Dictionary<string, QuestPlace> _places;
    private readonly Seasons _seasons;
    private bool _borrowed; // the services belong to the play this one came from

    internal IServiceProvider Services => _services;
    public Dice Dice { get; }
    public ScriptDefinition Script { get; }

    /// <summary>What the client was sent of the talks, as it was sent</summary>
    public List<string> Pages => _connection.Pages;

    private QuestPlay(ServiceProvider services, ScriptDefinition script, QuestPlayOptions options, Dice dice, Clock clock, Action<string> say)
    {
        (_services, Script, Dice, _clock, _say, _key, _options) = (services, script, dice, clock, say, $"file:{script.Id}", options);
        _places = services.GetRequiredService<IOptions<GameOptions>>().Value.Quests.Places;
        _seasons = (Seasons)services.GetRequiredService<IEventPeriods>();
        _connection = new PlayConnection(new PlayServer(clock)) { Locale = Languages.Code(options.Language), Told = say };
        _map = new PlayMap(services.GetRequiredService<IWorld>()) { Name = EmptyMap };
        var level = options.Level == 0 ? (byte)Math.Clamp(script.MinLevel, 1, 255) : options.Level;
        _player = ActivatorUtilities.CreateInstance<PlayerEntity>(services, new PlayerData
        {
            Id = 1, AccountId = Guid.NewGuid(), Name = "Player", Level = level, PlayerClass = options.Class, Empire = options.Kingdom, PositionX = 1000, PositionY = 1000,
            St = 5, Ht = 5, Dx = 5, Iq = 5, MaxHp = 1000, Health = 1000, MaxSp = 1000, Mana = 1000,
        }, _connection);
        (_connection.Player, _player.Map) = (_player, _map);
        _map.SpawnEntity(_player);
        foreach (var npc in script.Persons.SelectMany(p => script.Names[p]).Distinct())
        {
            _persons[npc] = Quietly(() => Monster(npc));
            _map.SpawnEntity(_persons[npc]);
        }
    }

    /// <summary>The script is read as the start of the server reads it. Null: it has a fault, which was said</summary>
    public static async Task<QuestPlay?> StartAsync(string file, QuestPlayOptions options, int seed, Action<string> say, CancellationToken token = default)
    {
        var folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
        var id = Path.GetFileNameWithoutExtension(file);
        var report = new Content.ContentReport();
        var bytes = Content.ContentFiles.Read(folder, Path.GetFullPath(file), ScriptCompiler.MaxBytes, report);
        if (bytes is null || Files.QuestDefinition.Read(Path.GetFileName(file), bytes, report) is not { Script: { } script } || report.HasErrors)
        {
            say(report.ToText());
            return null;
        }

        var (clock, dice) = (new Clock(), new Dice(seed));
        var builder = new ConfigurationBuilder().AddPallasiteDefaults();
        if (options.Config is { } settings) builder.AddJsonFile(Path.GetFullPath(settings), optional: false).AddJsonFile(LocalSettings.Beside(settings), optional: true);
        IConfiguration config;
        try
        {
            config = builder.Build();
        }
        catch (Exception e) when (e is IOException or InvalidDataException)
        {
            say($"The config file cannot be read: {e.Message}");
            return null;
        }

        var services = new ServiceCollection()
            .AddSingleton(config)
            .AddLogging(log => log.ClearProviders().AddProvider(new Complaints(say)).SetMinimumLevel(LogLevel.Error))
            .AddSingleton<TimeProvider>(clock).AddSingleton(new ServerClock(clock))
            .AddSingleton<Random>(dice)
            .AddGameServices()
            .AddSingleton<IServerBase>(new PlayServer(clock))
            .AddSingleton<WriteBehindQueue>(_ => null!).AddScoped<PlayerSession>(_ => null!).AddScoped<GameDbContext, NoDatabase>() // no database and no writes: a player does without, and nothing waits for a save
            .AddSingleton<IItemRepository, NoItems>()
            .RemoveAll<StackExchange.Redis.IConnectionMultiplexer>() // a server on this machine keeps its cache: what is taken here is in memory
            .AddKeyedSingleton<IRedisStore, InMemoryRedisStore>(CacheStoreType.SHARED).AddKeyedSingleton<IRedisStore, InMemoryRedisStore>(CacheStoreType.SERVER)
            .RemoveAll<IDeleteCodeChecker>().RemoveAll<ISanctionService>().RemoveAll<IAccountLanguageWriter>().RemoveAll<IHttpClientFactory>() // nor is the auth server of the realm's settings asked anything
            .Replace(ServiceDescriptor.Singleton<TimeProvider>(clock))
            .Replace(ServiceDescriptor.Singleton<IEventPeriods>(p => new Seasons(p.GetRequiredService<Periods.EventPeriods>(), clock)))
            .Replace(ServiceDescriptor.Singleton<IFileProvider>(_ => new PlayFiles(folder, id, options.Data)))
            .Configure<GameOptions>(o =>
            {
                var next = 0;
                foreach (var place in script.AllPlaces) o.Quests.Places.TryAdd(place, new QuestPlace { Map = EmptyMap, X = 20_000 * ++next, Y = 20_000 });
            });
        if (options.Data is null)
        {
            var made = new MadeUp(script);
            services.Replace(ServiceDescriptor.Singleton<IItemManager>(made)).Replace(ServiceDescriptor.Singleton<IMonsterManager>(made)).Replace(ServiceDescriptor.Singleton<IExperienceManager>(made));
        }

        var provider = services.BuildServiceProvider();
        try
        {
            if (options.Data is not null)
            {
                await provider.GetRequiredService<IItemManager>().LoadAsync(token);
                await provider.GetRequiredService<IMonsterManager>().LoadAsync(token);
                await ((ILoadable)provider.GetRequiredService<IExperienceManager>()).LoadAsync(token);
            }

            if (Missing(provider, script.Persons.SelectMany(p => script.Names[p])) is { } missing) throw new FatalLoadException(missing);
            await provider.GetRequiredService<QuestTexts>().LoadAsync(token);
            var quests = (QuestManager)provider.GetRequiredService<IQuestManager>();
            await quests.LoadDefinitionsAsync(token);
            provider.GetRequiredService<QuestTexts>().AddScript(script.Id, script.Texts);
            var play = new QuestPlay(provider, script, options, dice, clock, say);
            play.Begin();
            return play;
        }
        catch (FatalLoadException e)
        {
            await provider.DisposeAsync();
            say(e.Message);
            return null;
        }
    }

    /// <summary>Another new player, at the hour of the first: the server and the script are the same, so it costs little. This play is over</summary>
    public QuestPlay Again()
    {
        QuestTimers.CancelAll(_player);
        _clock.Restart();
        _seasons.Restart();
        Dice.Laid.Clear();
        Dice.Decides = null;
        var play = new QuestPlay(_services, Script, _options, Dice, _clock, _say) { _borrowed = true };
        play.Begin();
        return play;
    }

    private void Begin()
    {
        ComeIn([]);
        foreach (var before in Script.After) Finished(before);
    }

    private static string? Missing(IServiceProvider services, IEnumerable<uint> monsters) =>
        monsters.Where(m => services.GetRequiredService<IMonsterManager>().GetMonster(m) is null).ToArray() is { Length: > 0 } none ? $"the data has no person or monster {string.Join(", ", none)}" : null;

    public void Dispose()
    {
        QuestTimers.CancelAll(_player);
        _player.Dispose();
        if (!_borrowed) _services.Dispose();
    }

    // ---- what it is like now

    private ScriptQuest Quest => (ScriptQuest)_player.Quests[_key];

    public QuestState State => Quest.State;

    public PlayerEntity Player => _player;

    /// <summary>A page waits: 1 for the next page, 2 for one of <see cref="Options"/>, 3 for a word; 0 when nobody is talking</summary>
    public int Waits => _player.CurrentQuest is null || Pages.Count == 0 ? 0 : Pages[^1].EndsWith("[NEXT]", StringComparison.Ordinal) ? 1 : Pages[^1].EndsWith("[INPUT]", StringComparison.Ordinal) ? 3 : 2;

    public string[] Options => Waits == 2 ? OptionsOf(Pages[^1]) : [];

    /// <summary>The word that the box asks for</summary>
    public string? WordAsked => Quest.WordAsked;

    public ScriptStep? Step => Script.StepNamed(State.Name);

    public DateTimeOffset Now => _clock.GetUtcNow();

    public Dictionary<uint, int> Bag => _player.Inventory.Items.GroupBy(i => i.ItemId).ToDictionary(g => g.Key, g => g.Sum(i => i.Count));

    public (Dictionary<uint, int> Bag, uint Yang, uint Experience, byte Level, byte Horse) Holds => (Bag, _player.Player.Gold, _player.Player.Experience, _player.Player.Level, _player.Player.HorseLevel);

    public IEnumerable<string> Panel() => Quest.Panel();

    /// <summary>A saved name as the script writes its value</summary>
    public string Shown(string flag, int value)
    {
        if (flag == ScriptDefinition.RoundAt) return value >= Quest.PeriodOf(Script.During!).Start ? "in this period" : "before this period";
        if (!Script.Variables.TryGetValue(flag, out var saved)) return value.ToString(CultureInfo.InvariantCulture);
        if (saved.Time) return value == 0 ? "0" : value - Quest.Now is var left && left > 0 ? $"in {ScriptQuest.Lasting(left)}" : "over";
        return saved.Words?.FirstOrDefault(w => w.Value == value).Key ?? value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Where the player is, for whoever wants to know if he was there before: moments as what is left of them, and one that is over as any other that is</summary>
    public string Standing() => $"{State.Name}|{_player.Player.SkillGroup}|{_player.Player.HorseLevel}|" + string.Join(',', State.Flags.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f =>
        $"{f.Key}={(f.Key == "day" ? Math.Max(-1, f.Value - _player.QuestDay) : f.Key == ScriptDefinition.RoundAt ? f.Value >= Quest.PeriodOf(Script.During!).Start ? 1 : 0 : Script.Variables.GetValueOrDefault(f.Key) is { Time: true } ? Math.Max(-1, f.Value - Quest.Now) : f.Value)}")) + string.Concat(Script.Periods.Select(p => $"|{Quest.IsOn(p, null)}"));

    public (string State, KeyValuePair<string, int>[] Flags) Saved => (State.Name, [.. State.Flags]);

    // ---- what the player does. Null: done, else why not

    public string? Talk(string person)
    {
        if (!Script.Persons.Contains(person)) return $"'{person}' is no person of the script: {string.Join(", ", Script.Persons)}";
        foreach (var npc in Script.Names[person])
        {
            if (!Quest.NpcClickEvents.Exists(e => e.NpcId == npc && e.Condition?.Invoke(_player) != false)) continue;
            Follow(_services.GetRequiredService<GameEventManager>().OnNpcClickAsync(npc, _player, Beside(npc)));
            return null;
        }

        return $"{person} has nothing to say to him now";
    }

    public string? Hand(string item, string person)
    {
        if (!Script.Persons.Contains(person)) return $"'{person}' is no person of the script: {string.Join(", ", Script.Persons)}";
        if (Number(item) is not { } number) return NoName(item);
        if (_player.Inventory.Items.FirstOrDefault(i => i.ItemId == number) is not { } stack) return $"he has no {item}: 'bag {item} 1' puts one there";
        foreach (var npc in Script.Names[person])
        {
            if (!GameEventManager.AQuestTakes(npc, _player, stack, 1)) continue;
            _player.GivingTo = Beside(npc);
            Follow(_services.GetRequiredService<GameEventManager>().OnNpcGiveAsync(npc, _player, stack, 1));
            return null;
        }

        return $"{person} does not take it now";
    }

    public string? Kill(string monster, int count)
    {
        if (!Script.Names.TryGetValue(monster, out var numbers)) numbers = Number(monster) is { } given ? [given] : [];
        if (numbers.Length == 0) return NoName(monster);
        if (Missing(_services, numbers) is { } missing) return missing;
        var (fell, left) = (new List<ItemInstance>(), false);
        for (var i = 0; i < count; i++)
        {
            var asked = Array.Find(numbers, n => Quest.Asks(new QuestEventArgs(QuestEventKind.Kill, n)) is not null);
            var victim = Quietly(() => Monster(asked == 0 ? numbers[0] : asked));
            _player.RaiseKillToQuests(victim);
            foreach (var drop in _player.RollQuestDrops(victim) ?? [])
            {
                fell.Add(new ItemInstance { ItemId = drop.ItemId, Count = drop.Count }); // a stack takes the one that joins it
                var granted = _player.GrantAsync(new PlayerEntity.Grant([drop]));
                Follow(granted);
                if (!granted.IsCompletedSuccessfully || !granted.Result.Done) left = true;
            }
        }

        foreach (var kind in fell.GroupBy(d => d.ItemId)) _say($"[drop] {QuestPlayTool.NameOf(Script, kind.Key)} {kind.Sum(d => d.Count)}{(Script.Steps.Any(s => s.Drops.Any(d => d.Item == kind.Key && d.Tradeable)) ? ", which he may trade" : "")}");
        if (left) _say("[drop] his bag is full: what did not fit stays on the ground");
        return null;
    }

    public string? Arrive(string place)
    {
        if (!Script.PlaceNames.TryGetValue(place, out var called)) return $"'{place}' is no place of the script: {string.Join(", ", Script.PlaceNames.Keys)}";
        if (ScriptDefinition.PlaceIn(called, (int)_player.Player.Empire) is not { } name || !_places.TryGetValue(name, out var at)) return "his kingdom has no such place";
        _map.Name = at.Map;
        _player.CheckQuestAreas(-1_000_000, -1_000_000); // he comes from outside
        (_player.PositionX, _player.PositionY) = (at.X, at.Y);
        _player.CheckQuestAreas(at.X, at.Y);
        return null;
    }

    public string? Put(string item, int count)
    {
        if (Number(item) is not { } number || _services.GetRequiredService<IItemManager>().GetItem(number) is not { } proto) return NoName(item);
        for (var left = count; left > 0;)
        {
            var some = Math.Min(left, Inventory.MostInOnePlace(proto.Flags));
            var granted = _player.GrantAsync(new PlayerEntity.Grant([_services.GetRequiredService<IItemManager>().CreateItem(proto, (byte)some)]));
            Follow(granted);
            if (!granted.IsCompletedSuccessfully || !granted.Result.Done) return "his bag is full";
            left -= some;
        }

        return null;
    }

    /// <param name="free">The places that stay free</param>
    public string? FillBag(int free = 0)
    {
        // one of a kind that joins no other and that the script does not know, in every place that is left
        var junk = _services.GetRequiredService<IItemManager>() is ItemManager realm
            ? realm.Items.Where(i => i.Size == 1 && !Script.Names.Values.Any(n => n.Contains(i.Id))).OrderBy(i => (i.Flags & Inventory.StackableFlag) != 0).FirstOrDefault()?.Id : MadeUp.Junk;
        if (junk is not { } filler) return "the bag cannot be filled: the data has no item that takes one place and is none of the script's";
        EmptyBag([filler]);
        var placed = new Stack<ItemInstance>();
        for (var item = New(); _player.Bag.TryPlaceFirstFree(item); item = New()) placed.Push(item);
        if (placed.Count < free) return $"only {placed.Count} places of his bag are free";
        for (; free > 0; free--) _player.Inventory.RemoveItem(placed.Pop());
        return null;

        ItemInstance New() => new() { ItemId = filler, Count = 1 };
    }

    /// <param name="of">Only of these; null: of everything</param>
    public void EmptyBag(uint[]? of = null)
    {
        foreach (var item in _player.Inventory.Items.Where(i => of?.Contains(i.ItemId) != false).ToArray()) _player.Inventory.RemoveItem(item);
    }

    public string? Wear(string item)
    {
        var number = Number(item);
        foreach (var goal in Step?.Goals.Where(g => g.Kind == GoalKind.Wear) ?? []) if (Script.Names.GetValueOrDefault(item) == goal.Worn) number = Quest.Mine(goal.Worn);
        if (number is not { } worn) return NoName(item);
        _player.Inventory.EquipmentWindow.SetItem(new ItemInstance { Id = Guid.NewGuid(), ItemId = worn, Count = 1 }, (ushort)(_player.Inventory.Size + (int)EquipmentSlot.WEAPON)); // which place does not matter to a quest
        _player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Equip, worn));
        return null;
    }

    public string? Buy(string item, int count)
    {
        if (Put(item, count) is { } full) return full;
        _player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.ShopBuy, Number(item)!.Value, (uint)count));
        return null;
    }

    public string? Use(string item)
    {
        if (Number(item) is not { } number) return NoName(item);
        if (Quest.UseOf(number) is null) return $"the script says nothing of the use of {item}";
        if (_player.Inventory.Items.FirstOrDefault(i => i.ItemId == number) is not { } stack) return $"he has no {item}: 'bag {item} 1' puts one there";
        if (_player.CurrentQuest is not null) return "a talk waits for his answer";
        Follow(Quest.UseAsync(stack));
        return null;
    }

    public string? Duel(byte level)
    {
        using var other = ActivatorUtilities.CreateInstance<PlayerEntity>(_services, new PlayerData { Id = 2, AccountId = Guid.NewGuid(), Name = "Other", Level = level }, new PlayConnection(_connection.Server));
        _player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.DuelEnd, Other: other, Won: true));
        return null;
    }

    public string? ChoosePath(string path)
    {
        if (path is not ("a" or "b")) return "a path is a or b";
        if (_player.Player.Level < Skills.PlayerSkills.MINIMUM_LEVEL) return $"a path is chosen from level {Skills.PlayerSkills.MINIMUM_LEVEL}";
        _player.Skills.SetSkillGroup(path == "a" ? ESkillGroup.BRANCH_A : ESkillGroup.BRANCH_B);
        return null;
    }

    /// <summary>A point in the first skill of his path, or that skill up to a grade of a grand master</summary>
    public string? RaiseSkill(int grade)
    {
        if (_player.Player.SkillGroup == 0) return "he has no path yet: 'path a' or 'path b'";
        var first = (ESkill)(Quest.FirstSkill(_player.Player.SkillGroup) ?? 0);
        if (_player.Skills[first] is not API.Game.Skills.Skill skill) return "his class has no such skill";
        skill.Level = grade > 0 ? (ESkillLevel)((int)ESkillLevel.GRAND_MASTER_G1 + grade - 1) : (ESkillLevel)1;
        _player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.SkillUp, (uint)first, 1));
        return null;
    }

    public string? Ride(bool on)
    {
        if (!on) _player.GetOffHorse();
        else
        {
            if (_player.Player.HorseLevel == 0) return "he has no horse: 'horse 1' gives him one";
            _clock.Pass(TimeSpan.FromSeconds(10)); // who got off a moment ago cannot get on
            if (_player.GetOnHorse(anywhere: true) is { } why) return why.Format(_player.Language);
        }

        return null;
    }

    public void SetHorse(byte level) => _player.GiveHorse(level);

    public void SetYang(uint yang) => _player.Player.Gold = yang;

    public void SetLevel(byte level)
    {
        _player.Player.Level = level;
        _player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.LevelUp, level));
    }

    /// <summary>The server puts him somewhere else</summary>
    public void Place() => _player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Placed));

    public void SetMap(string name) => _map.Name = name;

    /// <summary>He walks away from whoever he talks to, with the window open</summary>
    public void Leave() => _player.PositionX += 50_000;

    /// <summary>Everything the step asks for is there, however it is done: for a goal that one player alone at a terminal cannot reach</summary>
    public string? Reach()
    {
        if (Step is not { Counts: true } step) return "this step asks for nothing but a talk";
        foreach (var goal in step.Goals)
            if (goal.Flag is { } flag) State.SetFlag(flag, goal is { Kind: GoalKind.Arrive, InOrder: false } ? (1 << goal.Count) - 1 : goal.Count);
        _player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Login), Quest); // as at his return: the step looks at what is done
        return null;
    }

    public string? Letter()
    {
        if (_player.CurrentQuest is not null) return "a talk waits for his answer";
        Follow(Quest.OpenLetterAsync());
        return null;
    }

    /// <summary>The line of a quest that comes by itself, while it waits for his click</summary>
    public string? Waiting => Quest.Waiting;

    /// <summary>He is as old as the quest asks, or the hunt that comes next</summary>
    public void GrowUp()
    {
        if (_player.Player.Level < Quest.MinLevel) SetLevel((byte)Quest.MinLevel);
    }

    public void Wait(TimeSpan time)
    {
        _clock.Pass(time);
        if (_away is not null) return;
        _services.GetRequiredService<QuestTimers>().Update();
        Quest.TickArrow(); // what the server looks at once a second
    }

    /// <summary>Time in which the server has not looked at anything yet</summary>
    internal void PassUnseen(TimeSpan time) => _clock.Pass(time);

    public bool AnyPeriodIsOn => Script.Periods.Any(p => Quest.IsOn(p, null));

    /// <summary>A period of the script ends now, or the next one of its name begins, as when the operator writes the dates of another year</summary>
    /// <param name="period">Its name in the script</param>
    public string? Season(string period, string what)
    {
        if (!Script.PeriodNames.TryGetValue(period, out var name)) return $"'{period}' is no period of the script: {string.Join(", ", Script.PeriodNames.Keys)}";
        if (what is not ("on" or "over")) return $"period {period} on, or period {period} over";
        if (Quest.IsOn(name, null) == (what == "on")) return $"it is {what} already";
        if (what == "over") _seasons.End(name);
        Wait(TimeSpan.FromSeconds(1)); // who accepted in this second accepted before the next one
        if (what == "on") _seasons.Begin(name);
        return null;
    }

    public bool IsAway => _away is not null;

    public void GoAway()
    {
        if (_away is not null) return;
        _player.CurrentQuest?.Cancel();
        _player.GetOffHorse();
        _player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Logout));
        QuestTimers.CancelAll(_player);
        _away = [.. _player.Quests.Values.OfType<Quest>().Where(q => !q.State.IsEmpty).Select(q => q.State.ToData(null))];
    }

    public void ComeBack()
    {
        if (_away is { } saved) ComeIn(saved);
    }

    /// <summary>His quests are made anew from what was saved, as at each login</summary>
    /// <param name="playing">He was not away: a step that ends when he leaves the game goes on, and he is in the saddle if he was</param>
    public void ComeIn(IReadOnlyCollection<QuestStateData> saved, bool playing = false)
    {
        _away = null;
        _player.Quests.Clear();
        _player.QuestListens = 0;
        _services.GetRequiredService<IQuestManager>().InitializePlayer(_player, saved);
        if (playing) Quest.PlaysOn();
        foreach (var other in saved.Where(s => s.QuestId != Script.Id)) Finished(other.QuestId);
        _player.SendQuestLetters();
        _player.RaiseQuestEvent(new QuestEventArgs(QuestEventKind.Login));
    }

    /// <summary>Another quest that he did before</summary>
    public void Finished(string quest)
    {
        if (quest == Script.Id) return;
        var state = new QuestState(quest);
        state.SetName("done");
        _player.Quests[quest] = new OtherQuest(state, _player);
    }

    public string? Answer(int option)
    {
        if (Waits != 2) return "no question waits for an answer";
        if (option < 0 || option >= Options.Length) return $"there is no answer {option}";
        _player.CurrentQuest!.Answer((byte)option);
        return null;
    }

    public string? Next()
    {
        if (Waits != 1) return "no page waits to be turned";
        _player.CurrentQuest!.Answer(254);
        return null;
    }

    public string? Type(string text)
    {
        if (Waits != 3) return "no box waits for a word";
        ((Quest)_player.CurrentQuest!).Input(text);
        return null;
    }

    public void Close() => _player.CurrentQuest?.Cancel();

    /// <summary>What the server would have logged as a failure is said; a talk that is not over must be waiting for an answer</summary>
    public string? Trouble()
    {
        if (_running.IsFaulted) return $"it failed: {_running.Exception!.GetBaseException().Message}";
        return _running.IsCompleted || _player.CurrentQuest is not null ? null : "it waits for something that is not an answer";
    }

    private void Follow(Task what)
    {
        if (_running.IsCompleted) _running = what;
        else if (what.IsFaulted) _say($"it failed: {what.Exception!.GetBaseException().Message}");
    }

    private uint? Number(string name) => Script.Names.GetValueOrDefault(name) is { Length: > 0 } numbers ? numbers[0] : uint.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : null;

    private string NoName(string name) => $"'{name}' is neither a number nor a name of the script: {string.Join(", ", Script.Names.Keys)}";

    private uint Beside(uint npc)
    {
        var person = _persons[npc];
        (person.PositionX, person.PositionY) = (_player.PositionX, _player.PositionY);
        return person.Vid;
    }

    private MonsterEntity Monster(uint number) => ActivatorUtilities.CreateInstance<MonsterEntity>(_services, _map, NullLogger.Instance, number, _player.PositionX, _player.PositionY, 0f);

    /// <summary>Without the dice: what a monster draws when it is made is nothing of the quest</summary>
    private T Quietly<T>(Func<T> make)
    {
        Dice.Quiet = true;
        try
        {
            return make();
        }
        finally
        {
            Dice.Quiet = false;
        }
    }

    // ---- pages

    public static string[] OptionsOf(string page) =>
        page.IndexOf("[QUESTION ", StringComparison.Ordinal) is var at and >= 0 ? [.. page[(at + 10)..page.IndexOf(']', at)].Split('|').Select(o => o[(o.IndexOf(';', StringComparison.Ordinal) + 1)..])] : [];

    public static string[] LinesOf(string page)
    {
        var end = page.IndexOf("[QUESTION ", StringComparison.Ordinal);
        var text = (end < 0 ? page : page[..end]).Replace("[NEXT]", "", StringComparison.Ordinal).Replace("[DONE]", "", StringComparison.Ordinal).Replace("[INPUT]", "", StringComparison.Ordinal);
        return text.Split("[ENTER]", StringSplitOptions.RemoveEmptyEntries);
    }

    // ---- what stands in for the rest of the server

    /// <summary>Stands still but for <c>wait</c>, so the same commands always give the same talk</summary>
    private sealed class Clock : TimeProvider
    {
        private readonly DateTimeOffset _start = System.GetUtcNow();
        private TimeSpan _passed;
        public void Pass(TimeSpan time) => _passed += time;
        public void Restart() => _passed = TimeSpan.Zero;
        public override DateTimeOffset GetUtcNow() => _start + _passed;
        public override long GetTimestamp() => _passed.Ticks + TimeSpan.TicksPerDay;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    }

    /// <summary>The periods of the realm's options, until a command begins or ends one. One that the options do not have is on from the start</summary>
    private sealed class Seasons(IEventPeriods realm, Clock clock) : IEventPeriods
    {
        private readonly Dictionary<string, (DateTimeOffset Start, DateTimeOffset End)> _set = new(StringComparer.OrdinalIgnoreCase);
        private readonly (DateTimeOffset Start, DateTimeOffset End) _first = (clock.GetUtcNow().AddDays(-1), clock.GetUtcNow().AddDays(60));

        public void Restart() => _set.Clear();
        public void Begin(string name) => _set[name] = (clock.GetUtcNow(), clock.GetUtcNow().AddDays(60));

        public void End(string name)
        {
            TryGet(name, out var start, out _);
            _set[name] = (start, clock.GetUtcNow());
        }

        public bool TryGet(string name, out DateTimeOffset start, out DateTimeOffset end)
        {
            if (!_set.TryGetValue(name, out var set) && realm.TryGet(name, out start, out end)) return true;
            (start, end) = set == default ? _first : set;
            return true;
        }
    }

    /// <summary>No provider: whatever asked it for a row, or gave it one, would throw</summary>
    private sealed class NoDatabase() : GameDbContext(NullLoggerFactory.Instance, null!, []);

    /// <summary>The table of the items: nothing is in it and nothing is kept, but a new item gets its id</summary>
    private sealed class NoItems : IItemRepository
    {
        public Task<IReadOnlyList<ItemInstance>> GetItemsForPlayerAsync(uint playerId, WindowType window) => Task.FromResult<IReadOnlyList<ItemInstance>>([]);
        public Task<ItemInstance?> GetItemAsync(Guid id) => Task.FromResult<ItemInstance?>(null);
        public Task DeletePlayerItemsAsync(uint playerId) => Task.CompletedTask;
        public Task DeleteItemAsync(ItemInstance item) => Task.CompletedTask;
        public Task SaveItemAsync(ItemInstance item) => SaveItemToDatabaseAsync(item);

        public Task SaveItemToDatabaseAsync(ItemInstance item)
        {
            if (item.Id == Guid.Empty) item.Id = Guid.NewGuid();
            return Task.CompletedTask;
        }
    }

    private sealed class OtherQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
    {
        public override void Init()
        {
        }
    }

    private sealed class PlayServer(TimeProvider clock) : IServerBase
    {
        public ServerClock Clock { get; } = new(clock);
        public IPAddress IpAddress => IPAddress.Loopback;
        public IPAddress AdvertisedIpAddress => IPAddress.Loopback;
        public ushort Port => 0;
        public Task Listening => Task.CompletedTask;
        public void RemoveConnection(IConnection connection) { }
        public Task CallListenerAsync(IConnection connection, IPacketSerializable packet) => Task.CompletedTask;
        public void CallConnectionListener(IConnection connection) { }
    }

    /// <summary>Keeps the pages and says the lines of the chat; the rest of what a client is sent has no place in a terminal</summary>
    private sealed class PlayConnection(IServerBase server) : IGameConnection
    {
        public List<string> Pages { get; } = [];
        public Action<string>? Told { get; init; }
        public Guid Id { get; } = Guid.NewGuid();
        public EPhase Phase { get; set; } = EPhase.GAME;
        public IPAddress RemoteIpAddress => IPAddress.Loopback;
        public IPAddress BoundIpAddress => IPAddress.Loopback;
        public Task? ExecuteTask { get; }
        public IServerBase Server => server;
        public Guid? AccountId { get; set; }
        public string Username { get; set; } = "player";
        public IPlayerEntity? Player { get; set; }
        public string Locale { get; set; } = "";
        public uint SessionKey { get; set; }
        public bool WarpPending { get; set; }
        public bool HandleHandshake(GcHandshakeData handshake) => true;
        public void Close(bool expected = true) => Told?.Invoke("the server would have closed his connection");
        public Task StartAsync(CancellationToken token = default) => Task.CompletedTask;

        public void Send<T>(T packet) where T : IPacketSerializable
        {
            if (packet is QuestScript page) Pages.Add(page.Source);
            else if (packet is ChatOutcoming { MessageType: not ChatMessageType.COMMAND } chat) Told?.Invoke($"[chat] {chat.Message}");
        }
    }

    /// <summary>A map that is only the list of who is there</summary>
    private sealed class PlayMap(IWorld world) : IMap
    {
        private readonly Dictionary<uint, IEntity> _entities = [];
        public string Name { get; set; } = "";
        public Coordinates Position => default;
        public uint UnitX => 0;
        public uint UnitY => 0;
        public uint Width => 0;
        public uint Height => 0;
        public IWorld World => world;
        public IReadOnlyCollection<IEntity> Entities => _entities.Values;
        public TownCoordinates? TownCoordinates => null;
        public IEntity? GetEntity(uint vid) => _entities.GetValueOrDefault(vid);

        public void SpawnEntity(IEntity entity)
        {
            _entities[entity.Vid] = entity;
            entity.Map = this;
        }

        public void DespawnEntity(IEntity entity) => _entities.Remove(entity.Vid);
        public bool IsPositionInside(int x, int y) => true;
        public void Update(TickContext ctx) { }
        public void AddGroundItem(ItemInstance item, int x, int y, uint amount = 0, string? ownerName = null, TimeSpan? lifetime = null) { }
    }

    /// <summary>Without the realm's data every number is an item that stacks and a monster, called what the script calls it</summary>
    private sealed class MadeUp(ScriptDefinition script) : IItemManager, IMonsterManager, IExperienceManager
    {
        /// <summary>What fills a bag</summary>
        public const uint Junk = uint.MaxValue;

        private readonly Dictionary<uint, ItemData> _items = [];
        private readonly Dictionary<uint, MonsterData> _monsters = [];

        private string NameOf(uint id) => script.Names.FirstOrDefault(n => n.Value.Contains(id)).Key?.Replace('_', ' ') ?? id.ToString(CultureInfo.InvariantCulture);

        public ItemData? GetItem(uint id)
        {
            if (!_items.TryGetValue(id, out var item))
                _items[id] = item = new ItemData { Id = id, Size = 1, Name = NameOf(id), TranslatedName = NameOf(id), Flags = id == Junk ? 0 : Inventory.StackableFlag, AntiFlags = uint.MaxValue, Values = new int[6], Sockets = new int[3] };
            return item;
        }

        public bool TryGetItem(uint id, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out ItemData? itemData) => (itemData = GetItem(id)) is not null;
        public ItemData? GetItemByName(ReadOnlySpan<char> name) => null;
        public ItemInstance CreateItem(ItemData proto, byte count = 1) => new() { ItemId = proto.Id, Count = count };

        public MonsterData? GetMonster(uint id)
        {
            if (!_monsters.TryGetValue(id, out var monster))
                _monsters[id] = monster = new MonsterData { Id = id, Type = script.Persons.Any(p => script.Names[p].Contains(id)) ? EEntityType.NPC : EEntityType.MONSTER, Name = NameOf(id), TranslatedName = NameOf(id), Level = 1, Hp = 1 };
            return monster;
        }

        public System.Collections.Immutable.ImmutableArray<MonsterData> GetMonsters() => [];
        public byte MaxLevel => 0;
        public uint GetNeededExperience(byte level) => 100_000_000;
        public Task LoadAsync(CancellationToken token = default) => Task.CompletedTask;
    }

    /// <summary>The script and its texts, from where they are, as the <c>quests</c> folder of a server; the rest from the realm's data</summary>
    private sealed class PlayFiles(string folder, string id, string? data) : IFileProvider, IDisposable
    {
        private readonly PhysicalFileProvider _quests = new(folder);
        private readonly IFileProvider _data = data is null ? new NullFileProvider() : new PhysicalFileProvider(Path.GetFullPath(data));

        public void Dispose()
        {
            _quests.Dispose();
            (_data as IDisposable)?.Dispose();
        }

        private bool Shows(string name) => name == id + ScriptCompiler.Suffix || name == id + ".json" || name == QuestTexts.Realm + ".json";

        public IDirectoryContents GetDirectoryContents(string subpath) =>
            subpath.Trim('/') == "quests" ? new Listing([.. _quests.GetDirectoryContents("").Where(f => Shows(f.Name))])
            : subpath.Trim('/').StartsWith("quests", StringComparison.Ordinal) ? NotFoundDirectoryContents.Singleton : _data.GetDirectoryContents(subpath);

        public IFileInfo GetFileInfo(string subpath) => subpath.StartsWith("quests/", StringComparison.Ordinal)
            ? Shows(subpath[7..]) ? _quests.GetFileInfo(subpath[7..]) : new NotFoundFileInfo(subpath) : _data.GetFileInfo(subpath);

        public IChangeToken Watch(string filter) => NullChangeToken.Singleton;

        private sealed class Listing(IFileInfo[] files) : IDirectoryContents
        {
            public bool Exists => true;
            public IEnumerator<IFileInfo> GetEnumerator() => ((IEnumerable<IFileInfo>)files).GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => files.GetEnumerator();
        }
    }

    /// <summary>What the server would write in its log as an error</summary>
    private sealed class Complaints(Action<string> say) : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) say($"[log] {formatter(state, exception)}{(exception is null ? "" : $" ({exception.GetBaseException().Message})")}");
        }

        public void Dispose() { }
    }
}

#pragma warning disable CA5394 // the dice of a play, not of a game
/// <summary>The dice of a play: what was laid down for them, else what they draw, which is said</summary>
internal sealed class Dice(int seed) : Random(seed)
{
    /// <summary>What the next draws give, held to what each may be</summary>
    public Queue<int> Laid { get; } = new();

    /// <summary>Decides a draw between two numbers, both included, when nothing was laid down</summary>
    public Func<int, int, int>? Decides { get; set; }

    public Action<string>? Told { get; set; }
    public bool Quiet { get; set; }

    public override int Next(int maxValue) => Next(0, maxValue);

    public override int Next(int minValue, int maxValue)
    {
        if (Quiet || maxValue - minValue < 2) return base.Next(minValue, maxValue);
        var last = maxValue - 1;
        var drawn = Laid.TryDequeue(out var laid) ? Math.Clamp(laid, minValue, last) : Decides?.Invoke(minValue, last) ?? base.Next(minValue, maxValue);
        Told?.Invoke($"[roll] {drawn} of {minValue} to {last}");
        return drawn;
    }

    /// <summary>A drop asks for a part of 1: 10 is under 10 %, as a <c>chance</c> has it</summary>
    public override double NextDouble() => Quiet ? base.NextDouble() : (Next(1, 101) - 1) / 100.0;
}
#pragma warning restore CA5394
