using Microsoft.Extensions.DependencyInjection;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Party;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Guild;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// A staff member who watches (<c>/invisible</c>, docs/design/world/visibility.md): hidden as a hidden player is (<see cref="Hidden"/> is on, so everything
/// that asks <see cref="IsSeenBy"/> answers for him too), seen by staff of his rank or above only, and no part of the game.
/// </summary>
public partial class PlayerEntity
{
    private volatile bool _invisible; // written by the tick, read also by the connection's thread

    /// <summary>Only the tick changes it. It goes with him through a warp (the key of the warp says so) and ends when he leaves the game</summary>
    internal bool Invisible
    {
        get => _invisible;
        private set => _invisible = value;
    }

    private volatile bool _warWatcher; // as _invisible: written by the tick, read also by the connection's thread

    /// <summary>He watches a guild war from the Battle Bailiff (docs/design/guilds/guild-war-maps.md): <see cref="Invisible"/> as a staff member who watches is, to everybody, until he leaves the war's map</summary>
    internal bool WarWatching => _warWatcher;

    /// <summary>A staff member who watches: the one kind of watching that also hides that he is in the game</summary>
    internal bool StaffWatching => Invisible && !_warWatcher;

    /// <summary>
    /// He arrives on a war's copy to watch: before anybody gets him, and before he is in any map. A member of the staff who is hidden stays
    /// hidden staff: he is never made a war's watcher, whom everybody there counts and hears
    /// </summary>
    internal void ArriveToWatchWar()
    {
        if (!StaffWatching) _warWatcher = _invisible = Hidden = true;
    }

    /// <summary>2 for the operator group, 1 for any other permission group, 0 for none (as the sanctions rank accounts)</summary>
    internal int StaffRank => RankOf(Groups);

    /// <summary>The rank of somebody in <paramref name="groups"/>, also one who is on another process</summary>
    internal static int RankOf(ICollection<Guid> groups) => groups.Contains(PermGroup.OperatorGroup) ? 2 : groups.Count > 0 ? 1 : 0;

    /// <summary>He watches, and somebody of this rank may not know of him</summary>
    internal bool WatchesUnseenBy(int rank) => StaffWatching && rank < Math.Max(1, StaffRank);

    /// <summary>He watches and does nothing in the game: refused with a text, and it does not end the watching</summary>
    internal bool RefuseWatching()
    {
        if (!Invisible) return false;
        this.SendText(WarWatching ? Texts.War.Watching : Texts.Gm.Watching);
        return true;
    }

    /// <summary>The character who came by a warp while watching: invisible before anybody gets him, and before he is in any map</summary>
    internal void ArriveWatching()
    {
        // the permission may be gone since the warp began
        if (Services.GetRequiredService<ICommandManager>().CanUseCommand(this, "invisible")) Invisible = Hidden = true;
        else RecordWatching("watching ended");
    }

    /// <summary>He is in a fight or a match of any kind: watching does not begin there</summary>
    private bool InFightOrMatch => Dead || InMatch || InDuel || InFight(_logout.FightSeconds) || _pvp.InWar(this) ||
                                   War?.Fights(this) == true || Services.GetService<Quiz.QuizService>()?.Plays(this) == true;

    /// <summary><c>/invisible</c>. What it did, for the log of the staff commands; null when refused</summary>
    internal string? ToggleWatching()
    {
        _simulation?.AssertTick();
        var on = !Invisible;
        // in a dungeon nobody leaves his party, and a match counts who is in it
        if (on && (InFightOrMatch || (CopyPlace is not null && Party is not null)))
        {
            this.SendText(Texts.Gm.WatchingNotNow);
            return null;
        }

        if (on)
        {
            LeaveHisParty();
            CancelTrade(TradeEnd.Left);
            OwnShop?.Close(Shops.ShopEndReason.Left);
            Visiting?.Leave(this);
        }
        else
        {
            EndStealth(); // still watching: nothing of it is seen
        }

        SeeAgain(() =>
        {
            Invisible = on;
            Hidden = ComputeHidden();
            if (on) EndStealth(); // hidden all along: no packet says it
        });

        (Map as Map)?.Watched(on);
        PositionChanged = true; // the aggressive monsters near look again
        foreach (var member in Guild is null ? [] : _world.GetGuildMembers(Guild.Id))
        {
            if (member == this) continue;
            if (on) member.Connection.Send(new GuildMemberOfflinePacket { PlayerId = Player.Id });
            else member.Connection.Send(new GuildMemberOnlinePacket { PlayerId = Player.Id });
        }

        if (!on) TellGuildOfMe(); // what changed of him while he was hidden

        Services.GetService<Friends.FriendsManager>()?.SetUnseen(this, on);
        RefreshLoversOfThePair();
        this.SendText(on ? Texts.Gm.WatchingOn : Texts.Gm.WatchingOff);
        return on ? "watching started" : "watching ended";
    }

    /// <summary>Makes a change of who may see whom and puts on the screens, his and those near, what it changed</summary>
    private void SeeAgain(Action change)
    {
        // who saw whom before: the one question, asked on both sides of the change
        var near = NearbyEntities.OfType<PlayerEntity>().Select(x => (Other: x, SawHim: IsSeenBy(x), SawThem: x.IsSeenBy(this))).ToList();
        change();
        foreach (var (other, sawHim, sawThem) in near)
        {
            Change(this, other, sawHim);
            Change(other, this, sawThem);
        }
    }

    /// <summary>The groups read again from the database: until they are here the rank from before counts. A lost permission ends the watching</summary>
    private void PermissionsRead(IEnumerable<Guid> groups)
    {
        SeeAgain(() =>
        {
            Groups.Clear();
            foreach (var group in groups) Groups.Add(group);
        });
        if (StaffWatching && !Services.GetRequiredService<ICommandManager>().CanUseCommand(this, "invisible") && ToggleWatching() is { } ended)
            RecordWatching(ended + ": permission lost");
    }

    /// <summary><paramref name="subject"/> appears on or leaves the screen of <paramref name="viewer"/>, if the change made a difference</summary>
    private static void Change(PlayerEntity subject, PlayerEntity viewer, bool saw)
    {
        if (saw == subject.IsSeenBy(viewer)) return;
        if (!saw)
        {
            subject.ShowEntity(viewer.Connection);
            subject.CalledHorse?.ShowEntity(viewer.Connection);
            return;
        }

        viewer.Connection.Send(new RemoveCharacter { Vid = subject.Vid });
        if (subject.CalledHorse is { } horse) viewer.Connection.Send(new RemoveCharacter { Vid = horse.Vid });
        if (subject.TargetedBy.Remove(viewer))
        {
            viewer.Target = null;
            viewer.SendTarget();
        }
    }

    internal void LeaveHisParty(bool tell = false)
    {
        var parties = Services.GetRequiredService<IPartyManager>();
        if (parties.GetPartyByMemberId(Player.Id) is not { } party) return;
        var (before, disbanded) = parties.RemoveMember(party, Player.Id);
        if (tell && before.Count > 0 && !disbanded) this.SendText(Texts.Party.YouLeft); // the end of the party has its own line
        if (before.Count > 0) PartyRules.NotifyRemoval(before, disbanded, Player.Id, _world);
    }

    /// <summary>The start and the end of watching in the log of the staff commands, also an end that no command caused</summary>
    private void RecordWatching(string what) =>
        Services.GetService<IGmCommandLog>()?.Record(new GmCommandRecord(UtcNow.UtcDateTime, Player.AccountId, Player.Id, Name,
            "invisible", "", null, GmCommandResult.EXECUTED, what));
}
