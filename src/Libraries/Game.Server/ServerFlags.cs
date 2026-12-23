using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game;

/// <summary>
/// The flags of the whole server or of a kingdom (QM-09): a name and a number, like <c>sino_tocado_1</c>, for what concerns
/// everybody (a bell rung so many times, an event that is on). The database is the truth: the memory is a copy read once at the
/// start, changed only on the tick, and every change is queued as an addition (or a new value) for the write-behind queue, which
/// adds in the database, so nothing is lost if a batch is retried or another core adds meanwhile (this core sees the sum after a restart). A name is
/// lower case letters, digits, <c>_</c> and <c>-</c>; a value stays within plus and minus <see cref="GameFlag.MaxValue"/>. If the outcome of a commit is not
/// known, the batch is written again and an addition may count twice.
/// </summary>
internal sealed class ServerFlags(IServiceScopeFactory scopes, WriteBehindQueue? queue = null) : ILoadable
{
    private readonly Dictionary<string, long> _values = new(StringComparer.Ordinal);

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
    }
}
