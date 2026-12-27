using Pallasite.API.Core.Models;
using Pallasite.API.Packets;
using Pallasite.Game.Quest.Scripts;

namespace Pallasite.Game.World.Entities;

// Logging out dead settles the death as a restart on the spot: the loss at the logout (SettleDeathLoss), the character saved
// where he fell (SyncRow). What is left of the wait goes with the character, so a quick relog gains nothing. A place with a
// return of its own (a copy), or one that allows no restart on the spot, keeps its rule and none of this applies
public partial class PlayerEntity
{
    /// <summary>The server's own row in the quest states: the time (as the quests save theirs) the wait ends, the wait of that death, and whether he stands with all his life</summary>
    private const string DeadLogoutRow = "_dead_logout", UntilFlag = "until", WaitFlag = "wait", FullFlag = "full";

    private (DateTimeOffset Until, TimeSpan Wait, bool Full)? _loggedOutDead; // read at the load, used once when he is in the game
    private bool _standsAfterTheWait;

    private bool StandsWhereHeFell => CopyPlace is null && Restart.HereAllowed;

    private void SaveLoggedOutDead()
    {
        if (!StandsWhereHeFell) return;
        var left = Restart.HereWait - (HitClock - _diedAt);
        // 1: no wait left, only the protection after a restart is due
        var until = left > TimeSpan.Zero ? (int)Math.Ceiling((UtcNow + left - ScriptQuest.Epoch).TotalSeconds) : 1;
        SaveQuestState(new QuestStateData(DeadLogoutRow, "", [
            new(UntilFlag, until), new(WaitFlag, (int)Restart.HereWait.TotalSeconds), new(FullFlag, Restart.HereFull ? 1 : 0),
        ]));
    }

    private void NoteLoggedOutDead(IReadOnlyCollection<QuestStateData>? saved)
    {
        var flags = saved?.FirstOrDefault(s => s.QuestId == DeadLogoutRow)?.Flags;
        if (flags is not { Count: > 0 }) return;
        var until = flags.FirstOrDefault(f => f.Key == UntilFlag).Value;
        var wait = TimeSpan.FromSeconds(flags.FirstOrDefault(f => f.Key == WaitFlag).Value);
        _loggedOutDead = (ScriptQuest.Epoch.AddSeconds(until), wait, flags.Any(f => f.Key == FullFlag && f.Value > 0));
    }

    /// <summary>
    /// In the game again after a logout while dead: held dead for what is left of the wait, else alive as he was saved.
    /// Returns the seconds of protection his entry gets. On the tick
    /// </summary>
    private int ComeBackFromDeath()
    {
        if (_loggedOutDead is not { } death) return _entryProtectSeconds;
        _loggedOutDead = null;
        SaveQuestState(new QuestStateData(DeadLogoutRow, "", [])); // used up

        // a war's wait is longer than the server's own and holds for both restarts: it stays the wait of this death
        var rule = _standardRestart with { HereWait = death.Wait, HereFull = death.Full };
        if (death.Wait > _standardRestart.HereWait) rule = rule with { TownWait = death.Wait };
        var left = death.Until - UtcNow;
        if (left > rule.HereWait) left = rule.HereWait; // the clock went back
        if (left <= TimeSpan.Zero || CopyPlace is not null) return Math.Max(_protectSeconds, _entryProtectSeconds);

        Restart = rule;
        _diedAt = HitClock - (rule.HereWait - left);
        Health = 0;
        Dead = true;
        _standsAfterTheWait = true;
        this.SendPoints();
        var dead = new CharacterDead { Vid = Vid };
        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity player && IsSeenBy(player)) player.Connection.Send(dead);
        }

        Connection.Send(dead); // opens his restart window
        return 0;
    }
}
