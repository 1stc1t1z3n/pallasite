using Pallasite.API.Extensions;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.Types.Skills;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;

namespace Pallasite.Game.World.Entities;

/// <summary>
/// A player others cannot see for some seconds (docs/design/visibility.md). Whoever may not see him gets no packet with his place,
/// his target or his name: <see cref="IsSeenBy"/> is the one question, asked where something about him is sent and where somebody
/// acts on him by a vid. A player who is not hidden costs one read of a flag.
/// </summary>
public partial class PlayerEntity
{
    /// <summary>The flag of the affects that hide: the stealth skill, and what an item does the same with</summary>
    private const uint HidingFlag = (uint)EAffectFlags.EUNHYUNG;

    /// <summary>On while an affect with the hiding flag is on him, or while he watches (<see cref="Invisible"/>). Only the tick changes it</summary>
    internal bool Hidden { get; private set; }

    /// <summary>
    /// Whether <paramref name="viewer"/> may know him: always when he is not hidden, and himself and his party (same map, in view)
    /// when he is; a staff member who watches sees him too, and one who watches is seen by staff of his rank or above only (one who watches a war by nobody). The lists of who is near stay as they are (they are about space); this is asked when something about him is sent.
    /// </summary>
    public bool IsSeenBy(IEntity viewer) =>
        !Hidden || ReferenceEquals(viewer, this) || (Invisible
            ? !WarWatching && viewer is PlayerEntity staff && !WatchesUnseenBy(staff.StaffRank)
            : InMyParty(viewer) || viewer is PlayerEntity { StaffWatching: true });

    /// <inheritdoc cref="IPlayerEntity.IsHiddenFrom"/>
    public bool IsHiddenFrom(IEntity viewer) => !IsSeenBy(viewer);

    private bool InMyParty(IEntity viewer) =>
        viewer is IPlayerEntity { Party: { } theirs } && Party is { } mine && theirs.Id == mine.Id;

    /// <summary>The entity with this vid as <paramref name="viewer"/> may act on it: a hidden player he may not see is not there for him,
    /// and nor is a thing on the ground (picking up asks the map itself)</summary>
    internal static IEntity? Known(IEntity? found, IEntity viewer) => found switch
    {
        PlayerEntity { Hidden: true } hidden when !hidden.IsSeenBy(viewer) => null,
        HorseEntity { Owner: { Hidden: true } owner } when !owner.IsSeenBy(viewer) => null, // his called horse follows him
        GroundItem => null,
        Lands.BuildingEntity => null, // a building is only seen
        _ => found,
    };

    /// <summary>A hidden player cannot drop an item or yang: refused with a text (picking up stays allowed)</summary>
    private bool RefuseHidden()
    {
        if (!Hidden) return false;
        this.SendText(Texts.Refusal.Hidden);
        return true;
    }

    /// <summary>The entity with this vid on his map, as he may know it (the same answer as for a vid that does not exist)</summary>
    internal IEntity? Look(uint vid) => Known(Map?.GetEntity(vid), this);

    private bool ComputeHidden()
    {
        if (Invisible) return true;
        for (var i = 0; i < _activeAffects.Count; i++)
        {
            if (!_activeAffects[i].IsPassive && (_activeAffects[i].Flag & HidingFlag) != 0) return true;
        }

        return false;
    }

    /// <summary>He is hidden since this moment: those who may not see him lose him, and a target on him is cleared</summary>
    private void WentHidden()
    {
        var remove = new RemoveCharacter { Vid = Vid };
        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity viewer && !IsSeenBy(viewer)) viewer.Connection.Send(remove);
        }

        if (CalledHorse is { } horse)
        {
            var gone = new RemoveCharacter { Vid = horse.Vid };
            foreach (var entity in NearbyEntities)
            {
                if (entity is PlayerEntity viewer && !IsSeenBy(viewer)) viewer.Connection.Send(gone);
            }
        }

        for (var i = TargetedBy.Count - 1; i >= 0; i--)
        {
            var viewer = TargetedBy[i];
            if (IsSeenBy(viewer)) continue;
            TargetedBy.RemoveAt(i);
            viewer.Target = null;
            viewer.SendTarget(); // empty once
        }
    }

    /// <summary>
    /// He is not hidden since this moment (<see cref="Hidden"/> is off): everybody who did not have him gets him as a player who arrives, and the
    /// aggressive monsters near look at him again (Map.UpdateView)
    /// </summary>
    private void CameOut()
    {
        PositionChanged = true;
        var guildSent = false;
        foreach (var entity in NearbyEntities)
        {
            if (entity is not PlayerEntity viewer || InMyParty(viewer) || viewer.StaffWatching) continue; // they had him
            if (!guildSent)
            {
                guildSent = true;
                SendGuildInfo(); // to his own connection, once and not once a viewer
            }

            ShowEntity(viewer.Connection, withGuild: false);
            CalledHorse?.ShowEntity(viewer.Connection);
        }
    }

    /// <summary>
    /// His party changed: the ones near who had him (or whom he had) by the old party and not by the new lose or get each other, as when somebody hides or comes out
    /// </summary>
    private void PartyChangedWhileNear(PartyData? old)
    {
        foreach (var entity in NearbyEntities)
        {
            if (entity is not PlayerEntity other) continue;
            var before = old is not null && other.Party is { } a && a.Id == old.Id;
            var now = Party is not null && other.Party is { } b && b.Id == Party.Id;
            if (before == now) continue;
            if (Hidden && !Invisible && !other.Invisible) // he is hidden to the others: the party was what showed him
            {
                if (now) ShowEntity(other.Connection);
                else other.Connection.Send(new RemoveCharacter { Vid = Vid });
                if (CalledHorse is { } mount)
                {
                    if (now) mount.ShowEntity(other.Connection);
                    else other.Connection.Send(new RemoveCharacter { Vid = mount.Vid });
                }
            }

            if (other.Hidden && !other.Invisible && !Invisible) // the other is hidden: his party was what showed him to this one
            {
                if (now) other.ShowEntity(Connection);
                else Connection.Send(new RemoveCharacter { Vid = other.Vid });
                if (other.CalledHorse is { } theirs)
                {
                    if (now) theirs.ShowEntity(Connection);
                    else Connection.Send(new RemoveCharacter { Vid = theirs.Vid });
                }
            }
        }
    }
}
