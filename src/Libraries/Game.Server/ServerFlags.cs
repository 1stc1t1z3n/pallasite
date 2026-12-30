using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game;

/// <summary>
/// The flags of the whole server or of a kingdom (QM-09): a name and a number, like <c>sino_tocado_1</c>, for what concerns
/// everybody (a bell rung so many times, an event that is on). The database is the truth: the memory is a copy read once at the
/// start, changed only on the tick, and every change is queued as an addition (or a new value) for the write-behind queue, which
/// adds in the database, so nothing is lost if a batch is retried or another core adds meanwhile. With several channels each change is told to the others
/// (<see cref="FlagChanged"/>), whose memory follows; a message that is lost, one told while this process starts, and an addition and a new value given on
/// two channels at the same moment can leave the memories different until a restart, never the database. A name is
/// lower case letters, digits, <c>_</c> and <c>-</c>; a value stays within plus and minus <see cref="GameFlag.MaxValue"/>. If the outcome of a commit is not
/// known, the batch is written again and an addition may count twice.
/// </summary>
internal sealed class ServerFlags(IServiceScopeFactory scopes, WriteBehindQueue? queue = null, ICacheManager? cache = null, Channels.ChannelInfo? channel = null,
    SimulationThread? simulation = null, ILogger<ServerFlags>? logger = null) : ILoadable
{
    /// <summary>A flag another channel changed: what it added, or the new value</summary>
    public sealed class FlagChanged
    {
        public const string Channel = "flags:changed";
        public Guid Owner { get; set; }
        public string Name { get; set; } = "";
        public long Number { get; set; }
        public bool Sets { get; set; }
    }

    private readonly Guid _me = Guid.NewGuid();
    private readonly Dictionary<string, long> _values = new(StringComparer.Ordinal);

    private void Listen()
    {
        if (cache is null || channel is not { All.Count: > 1 }) return;
        var subscriber = cache.Shared.Subscribe();
        subscriber.Register<FlagChanged>(FlagChanged.Channel, change =>
        {
            if (change is null || change.Owner == _me || !GameFlag.IsValidName(change.Name)) return;
            if (simulation is null) Hear(change);
            else simulation.Posted.Enqueue(() => Hear(change));
        });
        subscriber.Listen();
    }

    // memory alone: the channel that changed it writes it
    private void Hear(FlagChanged change)
    {
        var number = Math.Clamp(change.Number, -GameFlag.MaxValue, GameFlag.MaxValue);
        _values[change.Name] = change.Sets ? number : Math.Clamp(Get(change.Name) + number, -GameFlag.MaxValue, GameFlag.MaxValue);
    }

    private void Tell(string name, long number, bool sets)
    {
        if (cache is not null && channel is { All.Count: > 1 }) _ = TellAsync(new FlagChanged { Owner = _me, Name = name, Number = number, Sets = sets });
    }

    private async Task TellAsync(FlagChanged change)
    {
        try
        {
            await cache!.Shared.PublishAsync(FlagChanged.Channel, change);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            logger?.LogWarning(e, "The flag {Name} was not told to the other channels: they see it after a restart", change.Name);
        }
    }

    public async Task LoadAsync(CancellationToken token = default)
    {
        Dictionary<string, long> saved;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            saved = await scope.ServiceProvider.GetRequiredService<IGameFlagRepository>().GetAllAsync(token);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // a server that starts without them would count from zero and show wrong numbers (a bell rung 40 times, shown as 0): it does not start
            throw new FatalLoadException($"the server flags could not be read from the database ({e.GetType().Name}: {e.Message}); run the migrations and check Database:ConnectionString");
        }

        _values.Clear();
        foreach (var (name, value) in saved) _values[name] = value;
        // after the read: heard before it, a change that the read already has would count twice. One that falls between the two is a lost message
        Listen();
    }

    /// <summary>The value of a flag, 0 if it was never set. On the tick</summary>
    public long Get(string name) => _values.GetValueOrDefault(name);

    /// <summary>Adds to a flag and returns the new value. On the tick</summary>
    public long Add(string name, long delta = 1)
    {
        GameFlag.Check(name, delta);
        var value = Math.Clamp(Get(name) + delta, -GameFlag.MaxValue, GameFlag.MaxValue);
        _values[name] = value;
        queue?.AddFlag(name, delta);
        Tell(name, delta, sets: false);
        return value;
    }

    private readonly Dictionary<string, long> _paced = new(StringComparer.Ordinal);

    /// <summary>
    /// True at most once in <paramref name="every"/> for the same key (what is shown to everybody, so it does not fill the chat): the first asker
    /// wins and the ones after it within the time are merged into it. Memory only, a restart starts it again. On the tick
    /// </summary>
    public bool Allow(string key, TimeSpan every, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        var now = time.GetTimestamp();
        if (_paced.TryGetValue(key, out var last) && time.GetElapsedTime(last, now) < every) return false;
        _paced[key] = now;
        return true;
    }

    /// <summary>Sets a flag (a GM's command). On the tick</summary>
    public void Set(string name, long value)
    {
        GameFlag.Check(name, value);
        _values[name] = value;
        queue?.SetFlag(name, value);
        Tell(name, value, sets: true);
    }
}
