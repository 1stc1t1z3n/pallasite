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
public sealed class PartyRequests(IPartyManager parties, EventSystem events, TimeProvider time)
{
    public static readonly TimeSpan AnswerWait = TimeSpan.FromSeconds(10);

    /// <summary>Our choice: how long the same player waits before asking the same leader again after a no or no answer</summary>
    public static readonly TimeSpan AskAgainWait = TimeSpan.FromSeconds(30);

    /// <summary>Our choice: how many requests may wait for one leader at once</summary>
    public const int MaxWaiting = 3;

    private sealed record Request(uint Leader);

    private readonly Dictionary<uint, Request> _open = []; // by who asks: one at a time
    private readonly Dictionary<(uint Asker, uint Leader), long> _said = []; // when the answer was no, or none came

    /// <summary><paramref name="vid"/> is the one clicked: a leader or a member</summary>
    internal void Ask(PlayerEntity asker, uint vid)
    {
        var world = asker.Map?.World;
        if (world?.GetPlayerById(vid) is not PlayerEntity target || target.IsHiddenFrom(asker))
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

        if (_open.ContainsKey(asker.Player.Id))
        {
            asker.SendText(Texts.Party.RequestPending);
            return;
        }

        if (Refused(leader, asker)) return;
        var pair = (asker.Player.Id, leader.Player.Id);
        if (_said.TryGetValue(pair, out var since) && time.GetElapsedTime(since) < AskAgainWait)
        {
            asker.SendText(Texts.Party.RequestWait, leader.Name);
            return;
        }

        if (_open.Values.Count(x => x.Leader == leader.Player.Id) >= MaxWaiting)
        {
            asker.SendText(Texts.Party.RequestTooMany, leader.Name);
            return;
        }

        var request = new Request(leader.Player.Id);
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
                world.GetPlayerByPid(askerId)?.SendText(Texts.Party.RequestNoAnswer, leaderName);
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
        if (world?.GetPlayerById(vid) is not PlayerEntity asker || !_open.TryGetValue(asker.Player.Id, out var request) ||
            request.Leader != leader.Player.Id) return;
        _open.Remove(asker.Player.Id);

        if (!yes)
        {
            No(asker.Player.Id, leader.Player.Id);
            asker.SendText(Texts.Party.RequestDenied, leader.Name);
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

    private void No(uint asker, uint leader) => _said[(asker, leader)] = time.GetTimestamp();

    /// <summary>The conditions, looked at when he asks and again at a yes; the reason is told</summary>
    private bool Refused(PlayerEntity leader, PlayerEntity asker)
    {
        if (leader.RefusesFrom(asker, Friends.BlockMode.PartyRequest)) asker.SendText(Texts.Party.RequestDenied, leader.Name); // no reason given
        else if (asker.InMatch) asker.SendText(Texts.Party.RequestNotHere);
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
