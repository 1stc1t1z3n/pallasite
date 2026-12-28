using Pallasite.API;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.World;
using Pallasite.Core.Event;
using Pallasite.Game.Extensions;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game;

/// <summary>
/// "Ask to join the party" (<c>/party_request</c>): whoever of a party is asked, the question goes to its leader, who has ten seconds. On the tick
/// </summary>
// ponytail: like the parties, the requests live in this process; a leader on another one is "not available"
public sealed class PartyRequests(IPartyManager parties, EventSystem events)
{
    public static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(10);

    /// <summary>Our choice: how long the same player waits before asking the same leader again after a no or no answer</summary>
    public static readonly TimeSpan AskAgainWait = TimeSpan.FromSeconds(30);

    /// <summary>Our choice: how many requests may wait for one leader at once</summary>
    public const int MaxWaiting = 3;

    private sealed record Request(uint Leader, PlayerEntity Asker);

    /// <summary>The pairs that still wait before the next question</summary>
    internal int Refusals => _said.Count;

    private readonly Dictionary<uint, Request> _open = []; // by who asks: one at a time
    private readonly HashSet<(uint Asker, uint Leader)> _said = []; // the answer was no, or none came: forgotten when the wait ends

    /// <summary><paramref name="vid"/> is the one clicked: a leader or a member</summary>
    internal void Ask(PlayerEntity asker, uint vid)
    {
        var world = asker.Map?.World;
        if (world is null || asker.Look(vid) is not PlayerEntity target) // his own map, and nobody he may not see
        {
            asker.SendText(Texts.Party.NotFound);
            return;
        }

        if (target == asker) return;
        if (parties.GetPartyByMemberId(target.Player.Id) is not { } party)
        {
            asker.SendText(Texts.Party.RequestNoParty, target.Name);
            return;
        }

        if (world.GetPlayerByPid(party.LeaderId) is not PlayerEntity leader)
        {
            asker.SendText(Texts.Party.RequestLeaderAway);
            return;
        }

        // one left open by who has since left the game or warped is dead: the vid its answer would name is gone
        if (_open.TryGetValue(asker.Player.Id, out var open) && ReferenceEquals(open.Asker, asker))
        {
            asker.SendText(Texts.Party.RequestPending);
            return;
        }

        if (Refused(leader, asker)) return;
        var pair = (asker.Player.Id, leader.Player.Id);
        if (_said.Contains(pair))
        {
            asker.SendText(Texts.Party.RequestWait, leader.Name);
            return;
        }

        if (_open.Values.Count(x => x.Leader == leader.Player.Id && ReferenceEquals(world.GetPlayerByPid(x.Asker.Player.Id), x.Asker)) >= MaxWaiting)
        {
            asker.SendText(Texts.Party.RequestTooMany, leader.Name);
            return;
        }

        var request = new Request(leader.Player.Id, asker);
        _open[asker.Player.Id] = request;
        uint askerId = asker.Player.Id, leaderId = leader.Player.Id;
        string leaderName = leader.Name;
        events.EnqueueEvent(() =>
        {
            // this request only: answered, the asker may have another one open by now
            if (_open.TryGetValue(askerId, out var now) && ReferenceEquals(now, request))
            {
                _open.Remove(askerId);
                No(askerId, leaderId);
                if (world.GetPlayerByPid(askerId) is { } waiting) Unanswered(waiting, Texts.Party.RequestNoAnswer, world.GetPlayerByPid(leaderId), leaderName);
            }

            return TimeSpan.Zero;
        }, AnswerWait);

        asker.SendText(Texts.Party.RequestSent, leader.Name);
        leader.SendText(Texts.Party.RequestAsks, asker.Name);
        leader.SendChatCommand("PartyRequest " + asker.Vid);
    }

    /// <summary>The leader's answer about the player <paramref name="vid"/>; one that waits no more is ignored</summary>
    internal void Answer(PlayerEntity leader, uint vid, bool yes)
    {
        var world = leader.Map?.World;
        // only among those who asked him (at most MaxWaiting), wherever they stand; one who left or warped since is another entity
        var request = _open.Values.FirstOrDefault(x => x.Leader == leader.Player.Id && x.Asker.Vid == vid);
        if (world is null || request is null || !ReferenceEquals(world.GetPlayerByPid(request.Asker.Player.Id), request.Asker)) return;
        var asker = request.Asker;
        _open.Remove(asker.Player.Id);

        if (!yes)
        {
            No(asker.Player.Id, leader.Player.Id);
            Unanswered(asker, Texts.Party.RequestDenied, leader, leader.Name);
            return;
        }

        // the party he asked for must still be there and be this leader's
        if (parties.GetPartyByMemberId(leader.Player.Id)?.LeaderId != leader.Player.Id)
        {
            asker.SendText(Texts.Party.RequestLeaderAway);
            return;
        }

        if (!Refused(leader, asker)) PartyRules.Admit(leader, asker, parties, world);
    }

    /// <summary>The line about a no; a leader the asker may not see is just not available, and not named</summary>
    private static void Unanswered(IPlayerEntity asker, Text line, IPlayerEntity? leader, string leaderName)
    {
        if (leader is not null && leader.IsHiddenFrom(asker)) asker.SendText(Texts.Party.RequestLeaderAway);
        else asker.SendText(line, leaderName);
    }

    private void No(uint asker, uint leader)
    {
        _said.Add((asker, leader)); // not there yet: he cannot ask while it is
        events.EnqueueEvent(() =>
        {
            _said.Remove((asker, leader));
            return TimeSpan.Zero;
        }, AskAgainWait);
    }

    /// <summary>The conditions, looked at when he asks and again at a yes; the reason is told</summary>
    private bool Refused(PlayerEntity leader, PlayerEntity asker)
    {
        if (asker.Invisible) return true; // began to watch while the question was open; no line says why
        if (leader.IsHiddenFrom(asker)) asker.SendText(Texts.Party.RequestLeaderAway);
        else if (leader.RefusesFrom(asker, Friends.BlockMode.PartyRequest)) asker.SendText(Texts.Party.RequestDenied, leader.Name); // no reason given
        else if (asker.InMatch || asker.CopyPlace is not null) asker.SendText(Texts.Party.RequestNotHere);
        else if (leader.CopyPlace is not null) asker.SendText(Texts.Party.RequestLeaderInDungeon);
        else
        {
            switch (PartyRules.CheckJoin(leader, asker, parties))
            {
                case PartyJoinError.None: return false;
                case PartyJoinError.DifferentEmpire: asker.SendText(Texts.Party.DifferentEmpire); break;
                case PartyJoinError.LevelGap: asker.SendText(Texts.Party.RequestLevelGap); break;
                case PartyJoinError.AlreadyInParty: asker.SendText(Texts.Party.RequestYouInParty); break;
                default:
                    asker.SendText(Texts.Party.FullCannotJoin);
                    leader.SendText(Texts.Party.Full);
                    break;
            }
        }

        return true;
    }
}
