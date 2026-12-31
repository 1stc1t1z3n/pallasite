using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Party;
using Pallasite.Core.Event;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// The leader calls a member to his side (CG-19, docs/design/social/party-roles.md). Moving somebody needs his yes: the member is asked with the dialogue
// that the dungeon entry uses, and goes only if he says yes in time and everything is still true when he answers. On the tick
public partial class PlayerEntity
{
    private PartyOptions _partyOptions = new();
    private TimeSpan? _lastCallAt; // on HitClock: when this leader last asked (a refused or unanswered call counts)
    private Dictionary<uint, TimeSpan>? _askAgainAt; // leader: member id -> HitClock before which that member is not asked again (after a "no" or no answer)
    private Quest.InternalQuest? _callQuest; // the question that waits on this MEMBER
    private long _callTimeout; // the event that ends that question when the time is up (0: none armed)
    private PartyData? _callsRefusedFor; // the party whose calls this member refused for good (until he leaves it)

    /// <summary>The timer of a question is armed (it is cancelled when the question ends in any way)</summary>
    internal bool CallTimeoutArmed => _callTimeout != 0;

    /// <summary>The leader's Leadership level (0 when not learned)</summary>
    internal int LeadershipLevel => (int)(Skills[ESkill.LEADERSHIP]?.Level ?? ESkillLevel.UNLEARNED);

    /// <summary>
    /// Whether this player cannot take part in a call now (as the one called or the one who calls): the shared list of what is open or pending
    /// (<see cref="WhyNot"/>: a trade, a shop, the storage, the sash, a dialog), and a duel, a war, a fight, an arena or a dungeon
    /// </summary>
    private bool BusyForCall() =>
        Dead || LeftTheGame || Map is null || CopyPlace is not null || InMatch || InDuel || InWarFight || EnemyOfAWarInSight() ||
        WhyNot(Activity.Dungeon) is not null || InFight(_partyOptions.CallFightSeconds);

    private static bool OnFoot(IMovementTerrain terrain, int x, int y) => terrain.IsWalkable(x, y);

    /// <summary>A walk in a straight line from (fx, fy) to (tx, ty) with no blocked ground on it, looked at every 50 units, the two ends too</summary>
    internal static bool LineIsFree(IMovementTerrain terrain, int fx, int fy, int tx, int ty)
    {
        var length = Math.Sqrt((double)(tx - fx) * (tx - fx) + (double)(ty - fy) * (ty - fy));
        var steps = Math.Max(1, (int)Math.Ceiling(length / 50));
        for (var i = 1; i <= steps; i++)
        {
            if (!OnFoot(terrain, fx + (tx - fx) * i / steps, fy + (ty - fy) * i / steps)) return false;
        }

        return true;
    }

    /// <summary>A free place beside the leader: the first of 12 around him where somebody can stand and the walk from him to it is free</summary>
    internal bool TryPlaceBeside(PlayerEntity leader, out int x, out int y)
    {
        (x, y) = (0, 0);
        if (leader.Map is not IMovementTerrain terrain) return false;
        var radius = _partyOptions.CallRadius;
        for (var i = 0; i < 12; i++)
        {
            var angle = (i + (int)(Player.Id % 12)) % 12 * Math.PI / 6; // a start that depends on who is called: several members do not all go to the same spot
            var (px, py) = (leader.PositionX + (int)Math.Round(Math.Cos(angle) * radius), leader.PositionY + (int)Math.Round(Math.Sin(angle) * radius));
            if (!LineIsFree(terrain, leader.PositionX, leader.PositionY, px, py)) continue;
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
        if (BusyForCall()) { this.SendText(Texts.PartyCall.YouBusy); return; }
        if (member.BusyForCall() || member._callQuest is not null) { this.SendText(Texts.PartyCall.Busy, member.Name); return; }
        if (ReferenceEquals(member._callsRefusedFor, party)) { this.SendText(Texts.PartyCall.Refused, member.Name); return; }
        if (WaitLeft(_lastCallAt, _partyOptions.CallWaitSeconds) is > 0 and var wait) { this.SendText(Texts.PartyCall.Wait, wait); return; }
        if (_askAgainAt is not null && _askAgainAt.TryGetValue(member.Player.Id, out var again) && HitClock < again)
        {
            this.SendText(Texts.PartyCall.Wait, (int)Math.Ceiling((again - HitClock).TotalSeconds));
            return;
        }

        if (!member.TryPlaceBeside(this, out _, out _)) { this.SendText(Texts.PartyCall.NoPlace, member.Name); return; }
        if (member.GetQuestInstance<Quest.InternalQuest>() is not { } quest) return; // nothing to ask with
        _lastCallAt = HitClock;
        this.SendText(Texts.PartyCall.Asked, member.Name);
        _ = member.AskCallAsync(this, quest, party);
    }

    /// <summary>A member who left the party is not remembered for the wait after a "no"</summary>
    internal void ForgetAsked(uint memberId) => _askAgainAt?.Remove(memberId);

    private int WaitLeft(TimeSpan? since, int seconds) =>
        since is { } from ? (int)Math.Ceiling((from + TimeSpan.FromSeconds(seconds) - HitClock).TotalSeconds) : 0;

    private void NoteNo(PlayerEntity member)
    {
        _askAgainAt ??= [];
        _askAgainAt[member.Player.Id] = HitClock + TimeSpan.FromSeconds(_partyOptions.CallRetrySeconds);
        this.SendText(Texts.PartyCall.Refused, member.Name);
    }

    private async Task AskCallAsync(PlayerEntity leader, Quest.InternalQuest quest, PartyData party)
    {
        _callQuest = quest;
        var language = ((Pallasite.API.Game.World.IPlayerEntity)this).Language;
        var timedOut = false;
        long timeout = 0;
        timeout = _events.EnqueueEvent(() =>
        {
            // the question that is open now is this one only while its own timer is the armed one
            if (_callTimeout != timeout) return TimeSpan.Zero;
            _callTimeout = 0;
            timedOut = true;
            quest.CloseAsk(); // the time is up: the same as no answer
            return TimeSpan.Zero;
        }, TimeSpan.FromSeconds(_partyOptions.CallAnswerSeconds));
        _callTimeout = timeout;
        try
        {
            var answer = await quest.AskAsync([Texts.PartyCall.Question.Format(language, leader.Name)],
                Texts.PartyCall.Yes.Format(language), Texts.PartyCall.No.Format(language), Texts.PartyCall.NoMore.Format(language));
            if (answer is Quest.QuestionAnswer.Yes)
            {
                quest.EndQuest(); // the question is a dialog: it must not count against its own answer
                _callQuest = null;
                GoToLeader(leader);
            }
            else if (answer is not null || timedOut)
            {
                if (answer is Quest.QuestionAnswer.Never) _callsRefusedFor = party;
                leader.NoteNo(this);
            }
        }
        catch (OperationCanceledException)
        {
            // the dialogue was cancelled by a death, a warp or a logout: nothing to do
        }
        finally
        {
            // whichever way the question ended, its timer goes with it: an old one never closes a later question
            if (_callTimeout != 0) _events.CancelEvent(_callTimeout);
            _callTimeout = 0;
            if (ReferenceEquals(_callQuest, quest)) _callQuest = null;
        }
    }

    /// <summary>The yes came: everything is looked at again, since the answer took time, and then the member is put beside the leader</summary>
    private void GoToLeader(PlayerEntity leader)
    {
        if (Party is not { } party || !ReferenceEquals(party, leader.Party) || party.LeaderId != leader.Player.Id || leader.LeftTheGame) return;
        if (BusyForCall() || leader.BusyForCall() || !ReferenceEquals(leader.Map, Map)) { leader.SendText(Texts.PartyCall.Busy, Name); return; }
        if (!TryPlaceBeside(leader, out var x, out var y)) { leader.SendText(Texts.PartyCall.NoPlace, Name); return; }
        Move(x, y); // the same map: no reconnection (a bigger map jump would be a Warp)
        leader.SendText(Texts.PartyCall.Done, Name);
    }
}
