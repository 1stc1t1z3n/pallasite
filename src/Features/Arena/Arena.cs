using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Features;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.World;
using Pallasite.Game;

namespace Pallasite.Features.Arena;

/// <summary>
/// The queue of the arena in the real world: the players and parties of the core, the check and the matches of the contract, the clock of the
/// server once a second. Hears that a player left the game and that a match ended. Nothing starts a match until the copy of the core exists
/// (<see cref="IArenaMatches.TryStart"/> says so): the queue keeps everybody and tries again.
/// </summary>
internal sealed class Arena : IArenaPeople, IOn<PlayerLeft>, IOn<MatchEnded>
{
    private const int StartPoints = 1000;
    private readonly IWorld _world;
    private readonly IPartyManager _parties;
    private readonly IPlayerCheck _check;
    private readonly IScores _scores;
    private readonly TimeProvider _time;
    private readonly ArenaOptions _options;

    public Arena(IOptions<ArenaOptions> options, IGameTimers timers, IWorld world, IPartyManager parties, IPlayerCheck check,
        IArenaMatches matches, IScores scores, TimeProvider time, ILogger<Arena> logger)
    {
        (_options, _world, _parties, _check, _scores, _time) = (options.Value, world, parties, check, scores, time);
        Schedule = new ArenaSchedule(_options);
        Queue = new ArenaQueue(_options, Schedule, this, matches);
        timers.Every(TimeSpan.FromSeconds(1), () => Queue.Tick(_time.GetUtcNow()));
        logger.LogInformation("The arena queue is on: level {Level} and above", _options.MinLevel);
    }

    internal ArenaQueue Queue { get; }
    internal ArenaSchedule Schedule { get; }
    internal DateTimeOffset Now => _time.GetUtcNow();

    public ArenaPerson? Find(uint id)
    {
        if (_world.GetPlayerByPid(id) is not { } p) return null;
        var party = _parties.GetPartyByMemberId(id);
        return new ArenaPerson(id, p.Name, p.Player.Level, party?.LeaderId ?? 0, party is null ? [id] : [.. party.Members.Select(m => m.Id)]);
    }

    public Text? WhyNot(uint id) => _world.GetPlayerByPid(id) is { } p ? _check.WhyNot(p) : Text.None;

    public void Tell(uint id, Text text, params object[] args)
    {
        if (_world.GetPlayerByPid(id) is not { } p) return;
        switch (args.Length)
        {
            case 0: p.SendText(text); break;
            case 1: p.SendText(text, args[0]); break;
            default: p.SendText(text, args[0], args[1]); break;
        }
    }

    /// <summary>The list of a ranking and a size: "points-50-1", "points-75-2"</summary>
    internal string List(int range, int size) => $"points-{(range == 0 ? _options.MinLevel : _options.UpperFrom)}-{size}";

    /// <summary>Reads the points (outside the tick) and enters; he comes back to the tick to do it</summary>
    public async Task EnterAsync(uint id, int size)
    {
        if (Queue.Check(id, size, Now) is { } refusal)
        {
            Answer(id, refusal);
            return;
        }

        var me = Find(id)!.Value;
        var ids = size == 2 ? me.Party : [id];
        var range = ids.Max(m => Find(m)?.Level ?? 0) >= _options.UpperFrom ? 1 : 0;
        var total = 0;
        foreach (var m in ids)
        {
            var points = await _scores.GetAsync(m);
            total += points.GetValueOrDefault(List(range, size), StartPoints);
        }

        if (Queue.Enter(id, size, total / ids.Count, Now) is { } late) Answer(id, late); // it changed while the points were read
    }

    internal void Answer(uint id, ArenaRefusal refusal)
    {
        if (ReferenceEquals(refusal.Text, Text.None)) return;
        if (refusal.Arg is null) Tell(id, refusal.Text);
        else Tell(id, refusal.Text, refusal.Arg);
    }

    public void On(in PlayerLeft e) => Queue.Gone(e.PlayerId, Now);

    public void On(in MatchEnded e) => Queue.Ended();
}
