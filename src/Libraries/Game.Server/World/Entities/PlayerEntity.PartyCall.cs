using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.Core.Event;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// The leader calls a member to his side (CG-19, docs/design/party-roles.md). Moving somebody needs his yes: the member is asked with the dialogue
// that the dungeon entry uses, and goes only if he says yes in time and everything is still true when he answers. On the tick
public partial class PlayerEntity
{
    private PartyOptions _partyOptions = new();
    private TimeSpan? _lastCallAt; // on HitClock: when this leader last asked (a refused or unanswered call counts)
    private Quest.InternalQuest? _callQuest; // the question that waits on this MEMBER, to close it when the time is up

    /// <summary>For the tests: the wait between two calls is over</summary>
    internal void ForgetTheLastCall() => _lastCallAt = null;

    /// <summary>The leader's Leadership level (0 when not learned)</summary>
    internal int LeadershipLevel => (int)(Skills[ESkill.LEADERSHIP]?.Level ?? ESkillLevel.UNLEARNED);

    /// <summary>The text that says why this player cannot take part in a call now (as the one called or the one who calls), or null</summary>
    private Text? WhyBusyForCall()
    {
        if (Dead || LeftTheGame || Map is null || CopyPlace is not null || InMatch || InDuel || InWarFight || EnemyOfAWarInSight()) return Texts.PartyCall.Busy;
        return InFight(_partyOptions.CallFightSeconds) ? Texts.PartyCall.Busy : null;
    }

    /// <summary>A free place beside the leader, at the radius of the option, the first of 12 around him where somebody can stand</summary>
    private bool TryPlaceBeside(PlayerEntity leader, out int x, out int y)
    {
        (x, y) = (0, 0);
        if (leader.Map is not IMovementTerrain terrain) return false;
        var radius = _partyOptions.CallRadius;
        for (var i = 0; i < 12; i++)
        {
            var angle = (i + (int)(Player.Id % 12)) % 12 * Math.PI / 6; // a start that depends on who is called: several members do not all go to the same spot
            var (px, py) = (leader.PositionX + (int)Math.Round(Math.Cos(angle) * radius), leader.PositionY + (int)Math.Round(Math.Sin(angle) * radius));
            if (!terrain.IsWalkable(px, py)) continue;
            (x, y) = (px, py);
            return true;
        }

        return false;
    }

    /// <summary>
    /// The leader asks to call <paramref name="member"/>. Refused with a text on the first thing that is not true; else the member gets the question
    /// </summary>
    internal void CallMember(PlayerEntity member)
    {
        var party = Party;
        if (party is null || member.Player.Id == Player.Id || !party.Members.Any(m => m.Id == member.Player.Id)) return;
        if (party.LeaderId != Player.Id) { this.SendText(Texts.PartyCall.LeaderOnly); return; }
        if (LeadershipLevel < _partyOptions.CallFromLeadership) { this.SendText(Texts.PartyCall.NeedsLeadership, _partyOptions.CallFromLeadership); return; }
        if (member.LeftTheGame || !ReferenceEquals(member.Map, Map)) { this.SendText(Texts.PartyCall.NotHere, member.Name); return; }
        if (WhyBusyForCall() is not null) { this.SendText(Texts.PartyCall.YouBusy); return; }
        if (member.WhyBusyForCall() is not null || member._callQuest is not null) { this.SendText(Texts.PartyCall.Busy, member.Name); return; }
        if (_lastCallAt is { } last && HitClock - last < TimeSpan.FromSeconds(_partyOptions.CallWaitSeconds))
        {
            this.SendText(Texts.PartyCall.Wait, (int)Math.Ceiling((last + TimeSpan.FromSeconds(_partyOptions.CallWaitSeconds) - HitClock).TotalSeconds));
            return;
        }

        if (!member.TryPlaceBeside(this, out _, out _)) { this.SendText(Texts.PartyCall.NoPlace, member.Name); return; }
        if (member.GetQuestInstance<Quest.InternalQuest>() is not { } quest) return; // nothing to ask with
        _lastCallAt = HitClock;
        this.SendText(Texts.PartyCall.Asked, member.Name);
        _ = member.AskCallAsync(this, quest);
    }

    private async Task AskCallAsync(PlayerEntity leader, Quest.InternalQuest quest)
    {
        _callQuest = quest;
        var language = ((Pallasite.API.Game.World.IPlayerEntity)this).Language;
        var timeout = _events.EnqueueEvent(() =>
        {
            if (ReferenceEquals(_callQuest, quest)) quest.CloseAsk(); // the time is up: the same as a refusal
            return TimeSpan.Zero;
        }, TimeSpan.FromSeconds(_partyOptions.CallAnswerSeconds));
        try
        {
            var answer = await quest.AskAsync([Texts.PartyCall.Question.Format(language, leader.Name)],
                Texts.PartyCall.Yes.Format(language), Texts.PartyCall.No.Format(language));
            _events.CancelEvent(timeout);
            if (answer is not 0)
            {
                if (answer is not null) leader.SendText(Texts.PartyCall.Refused, Name);
                return;
            }

            quest.EndQuest();
            _callQuest = null;
            GoToLeader(leader);
        }
        catch (OperationCanceledException)
        {
            // the dialogue was cancelled by a death, a warp or a logout: nothing to do
        }
        finally
        {
            if (ReferenceEquals(_callQuest, quest)) _callQuest = null;
        }
    }

    /// <summary>The yes came: everything is looked at again, since the answer took time, and then the member is put beside the leader</summary>
    private void GoToLeader(PlayerEntity leader)
    {
        if (Party is not { } party || !ReferenceEquals(party, leader.Party) || party.LeaderId != leader.Player.Id || leader.LeftTheGame) return;
        if (WhyBusyForCall() is not null || leader.WhyBusyForCall() is not null || !ReferenceEquals(leader.Map, Map)) { leader.SendText(Texts.PartyCall.Busy, Name); return; }
        if (!TryPlaceBeside(leader, out var x, out var y)) { leader.SendText(Texts.PartyCall.NoPlace, Name); return; }
        Move(x, y); // the same map: no reconnection (a bigger map jump would be a Warp)
        leader.SendText(Texts.PartyCall.Done, Name);
    }
}
