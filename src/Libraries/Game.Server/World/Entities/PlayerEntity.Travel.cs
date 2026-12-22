using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// Going to another place by the player's own will (CT-09, docs/design/portals.md): the portals, and any NPC who takes people. On the tick
public partial class PlayerEntity
{
    private readonly PortalOptions _travel;

    /// <summary>
    /// Inside the radius of some portal. A portal only takes who comes in from outside of all of them: who arrives on one, is put or
    /// pushed there, or was refused, has to walk out first
    /// </summary>
    private bool _onPortal;

    private bool _putHere; // since the map last looked: placed, not walked (Place)
    private TimeSpan? _lastFight; // on HitClock

    /// <summary>A hit given or taken, of a player or a monster, also one that was blocked</summary>
    internal void NoteFight() => _lastFight = HitClock;

    /// <summary>The player came on a map: whatever portal is there does not take it</summary>
    internal void ArriveOn(Portal? portal) => (_onPortal, _putHere) = (portal is not null, false);

    /// <summary>The map looked at who moved: <paramref name="portal"/> is the open one the player stands on, or null</summary>
    internal void StepOn(Portal? portal)
    {
        var walkedIn = portal is not null && !_onPortal && !_putHere;
        ArriveOn(portal);
        if (!walkedIn) return;

        if (portal!.Kind == EEntityType.WARP) TryTravel(portal.X, portal.Y, portal.Empire);
        else if (MayTravel(portal.Empire))
        {
            Move(portal.X, portal.Y); // on the map of the player: a GOTO inside a copy stays in it
            ShowAgain();
        }
    }

    /// <summary>
    /// Takes the player to a point of the world, by a portal or by an NPC: asks <see cref="WhyNotTravel"/>, tells the player the reason, or
    /// begins the warp (the client connects again; the save, the key and the copy the player leaves are those of every warp). The lowest
    /// level is <paramref name="minLevel"/> or the one of the map (<see cref="PortalOptions.MinLevel"/>), the higher. The destination is of
    /// the data and never of the client. What it costs is taken by the caller, before, and given back when this is false
    /// </summary>
    /// <param name="x">Of the world, in world units</param>
    /// <param name="y">See <paramref name="x"/></param>
    /// <param name="onlyFor">The kingdom it serves; NEUTRAL: all</param>
    /// <param name="minLevel">The lowest level, besides the one of the map</param>
    /// <param name="afterFight">See <see cref="WhyNotTravel"/>; an NPC gives true</param>
    /// <returns>The warp began; false: nothing changed</returns>
    internal bool TryTravel(int x, int y, EEmpire onlyFor = EEmpire.NEUTRAL, byte minLevel = 0, bool afterFight = false)
    {
        _simulation?.AssertTick();
        var map = _world.GetMapAt((uint)x, (uint)y);
        if (!MayTravel(onlyFor, Math.Max(minLevel, map is null ? (byte)0 : _travel.MinLevelOf(map.Name)), afterFight)) return false;
        Warp(x, y); // it tells the player when no process has that map
        return WarpTo is not null;
    }

    private bool MayTravel(EEmpire onlyFor, byte minLevel = 0, bool afterFight = false)
    {
        if (WhyNotTravel(onlyFor, minLevel, afterFight) is not { } why) return true;
        if (why.Text is { } text) this.SendText(text, why.Argument);
        return false;
    }

    /// <summary>
    /// Why this player may not travel now, or null. No text in it: nobody is there to read one. A dialog counts as an open window, so an
    /// NPC ends his before he asks
    /// </summary>
    /// <param name="onlyFor">See <see cref="TryTravel"/></param>
    /// <param name="minLevel">See <see cref="TryTravel"/></param>
    /// <param name="afterFight">Refuses for <see cref="PortalOptions.FightSeconds"/> after a hit of a player or a monster: the way home of an
    /// NPC is no escape. A portal does not: one has to reach it on foot</param>
    internal (Text? Text, int Argument)? WhyNotTravel(EEmpire onlyFor = EEmpire.NEUTRAL, byte minLevel = 0, bool afterFight = false)
    {
        if (!CanReceiveReward) return (null, 0); // dead, leaving, warping, or its session ends
        if (!CanStartTrade || Trade is not null || PendingTrades != 0 || RewardPending || MarketBusy) return (Texts.Travel.CloseWindow, 0);
        if (_pvp.IsDueling(this)) return (Texts.Travel.InADuel, 0);
        if (EnemyOfAWarInSight()) return (Texts.Travel.InAWar, 0);
        var wait = TimeSpan.FromSeconds(_travel.FightSeconds);
        if (afterFight && _lastFight is { } last && HitClock - last is var since && since < wait)
            return (Texts.Travel.InAFight, (int)Math.Ceiling((wait - since).TotalSeconds));
        if (onlyFor != EEmpire.NEUTRAL && onlyFor != Empire) return (Texts.Travel.OtherKingdom, 0);
        return GetPoint(EPoint.LEVEL) < minLevel ? (Texts.Travel.Level, minLevel) : null;
    }

    /// <summary>A guild war has no place of its own: it is fought where the two guilds see each other</summary>
    private bool EnemyOfAWarInSight()
    {
        if (Player.GuildId is null) return false;
        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity { Dead: false } other && _pvp.AtWar(this, other)) return true;
        }

        return false;
    }
}
