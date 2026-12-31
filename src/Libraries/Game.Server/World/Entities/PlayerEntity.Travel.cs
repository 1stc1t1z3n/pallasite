using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;

namespace Pallasite.Game.World.Entities;

// Going to another place by the player's own will (CT-09, docs/design/world/portals.md): the portals, and any NPC who takes people. On the tick
public partial class PlayerEntity
{
    private readonly PortalOptions _travel;
    private readonly IOnlyCopied? _onlyCopied;
    private readonly MapsOptions _maps;

    /// <summary>May this player enter the map by name? A map that is not open (<see cref="MapsOptions.Closed"/>) is the staff's: they have a permission group</summary>
    internal bool MayEnter(string mapName) => !_maps.IsClosed(mapName) || Groups.Count > 0;

    /// <summary>The lowest level of a map. A map that is not open has one that nobody reaches (255), and the staff, who may enter it, are not held by it</summary>
    private byte MapMinLevel(string mapName) => _maps.IsClosed(mapName) && Groups.Count > 0 ? (byte)0 : _travel.MinLevelOf(mapName);

    /// <summary>The limits of the map itself, before anything is taken from him: a map that is not open, or its lowest level (<see cref="PortalOptions.MinLevel"/>)</summary>
    internal (Text Text, int Argument)? WhyNotEnter(string mapName)
    {
        if (!MayEnter(mapName)) return (Texts.Travel.MapClosed, 0);
        var min = MapMinLevel(mapName);
        return GetPoint(EPoint.LEVEL) < min ? (Texts.Travel.Level, min) : null;
    }

    /// <summary>
    /// Inside the radius of some portal. A portal only takes who comes in from outside of all of them: who arrives on one, is put or
    /// pushed there, or was refused, has to walk out first
    /// </summary>
    private bool _onPortal;

    private bool _putHere; // since the map last looked: placed, not walked (Place)
    private TimeSpan? _lastFight, _lastBlow, _enteredAt, _lastGoto, _doorToldAt; // on HitClock

    /// <summary>Seconds between two lines of the old door of a dungeon map for one player (he steps in and out of the circle)</summary>
    private const int DoorLineSeconds = 5;

    /// <summary>The price of a journey is being written (<see cref="BeginPaying"/>)</summary>
    internal bool TravelPaying { get; private set; }

    /// <summary>
    /// While the price of a journey is written no portal and no other NPC takes the player, or he would be handed over before it is known.
    /// Around the write only, from before its first await, and closed before <see cref="TryTravel"/>, which refuses inside it:
    /// <c>using (player.BeginPaying()) { ... }</c>. It ends however the write ends, also with an exception. Ask
    /// <see cref="WhyNotTravel"/> first: with one open it refuses, and a second one is a mistake of the caller
    /// </summary>
    internal Paying BeginPaying()
    {
        if (TravelPaying) throw new InvalidOperationException("The price of a journey is being written already");
        TravelPaying = true;
        return new Paying(this);
    }

    internal readonly struct Paying(PlayerEntity player) : IDisposable
    {
        public void Dispose() => player.TravelPaying = false;
    }

    /// <summary>
    /// A hit given or taken, of a player or a monster, also one that was blocked. A tick of poison or fire is no <paramref name="blow"/>:
    /// it is a fight for the ways out of a map, not for the wait to leave the game
    /// </summary>
    internal void NoteFight() => NoteFight(blow: true);

    /// <inheritdoc cref="NoteFight()"/>
    internal void NoteFight(bool blow)
    {
        _lastFight = HitClock;
        if (blow) _lastBlow = HitClock;
    }

    /// <summary>A blow was given or taken in the last <paramref name="seconds"/> seconds (0 turns it off)</summary>
    private bool HadABlow(int seconds) => seconds > 0 && _lastBlow is { } at && HitClock - at < TimeSpan.FromSeconds(seconds);

    private TimeSpan? _lastPlayerFight;

    /// <summary>A hit between this player and another, given or taken: a clock of its own, for who may be held by players and not by monsters</summary>
    internal void NotePlayerFight() => _lastPlayerFight = HitClock;

    /// <summary>When the last hit was given or taken (<see cref="HitClock"/>), or null: a change of it is a fight since (the consent of a dungeon entry)</summary>
    internal TimeSpan? LastFightAt => _lastFight;

    /// <summary>Seconds still to wait after the last hit of a player or a monster before a way out is taken (the scroll of return's rule)</summary>
    internal int FightSecondsLeft => Math.Max(0, SecondsLeft(_lastFight, _travel.FightSeconds));

    /// <summary>A hit was given or taken in the last <paramref name="seconds"/> seconds (0 turns it off): the one clock of the portals and of the way out of a copy</summary>
    internal bool InFight(int seconds) => seconds > 0 && _lastFight is { } at && HitClock - at < TimeSpan.FromSeconds(seconds);

    /// <summary>
    /// The player came into the world, on a map: whatever portal is there does not take it. The wait for the next warp counts from here, as
    /// every warp makes a new entity, maybe on another process
    /// </summary>
    internal void EnterAt(Portal? portal)
    {
        StandOn(portal);
        _enteredAt = HitClock;
        ForgetTakingPart();
        JustArrived();
    }

    private void StandOn(Portal? portal) => (_onPortal, _putHere) = (portal is not null, false);

    /// <summary>The map looked at who moved: <paramref name="portal"/> is the open one the player stands on, or null</summary>
    internal void StepOn(Portal? portal)
    {
        var walkedIn = portal is not null && !_onPortal && !_putHere;
        StandOn(portal);
        if (!walkedIn) return;

        if (portal!.Door is { } door)
        {
            // it takes nobody: he is told where the guard is, not more than once in a while
            if (_doorToldAt is { } told && HitClock - told < TimeSpan.FromSeconds(DoorLineSeconds)) return;
            if (_onlyCopied?.TellDoor(door, this) == true) _doorToldAt = HitClock;
            return;
        }

        if (portal.Kind == EEntityType.WARP) TryTravel(portal.X, portal.Y, portal.Empire);
        else if (MayTravel(portal.Empire, inside: true))
        {
            _lastGoto = HitClock;
            Move(portal.X, portal.Y); // on the map of the player: a GOTO inside a copy stays in it (it shows him again)
        }
    }

    /// <summary>
    /// Why nobody can arrive at <paramref name="map"/>: no process serves it, or it only exists to be copied. The questions about the destination that
    /// do not depend on the player, asked by <see cref="TryTravel"/> and by what must know before it uses something up (the scroll of return)
    /// </summary>
    internal Text? WhyNotArrive(IMap? map)
    {
        if (map is RemoteMap { Host: null } down)
        {
            // everybody who walks into it: one line a minute for the map
            if (down.NextDownLog <= HitClock)
            {
                down.NextDownLog = HitClock + TimeSpan.FromMinutes(1);
                _logger.LogWarning("No process serves the map {Map}: nobody can travel to it (said once a minute)", down.Name);
            }

            return Texts.Travel.CannotTravel;
        }

        if (map is not null && _onlyCopied?.IsOnlyCopied(map.Name) == true)
        {
            // of the data of an NPC: a portal like this is closed when it enters its map
            _logger.LogWarning("Nobody travels to {Map}: it only exists to be copied", map.Name);
            return Texts.Travel.CannotTravel;
        }

        return null;
    }

    /// <summary>
    /// Takes the player to a point of the world, by a portal or by an NPC: asks <see cref="WhyNotTravel"/>, tells the player the reason, or
    /// begins the warp (the client connects again; the save, the key and the copy the player leaves are those of every warp). The lowest
    /// level is <paramref name="minLevel"/> or the one of the map (<see cref="PortalOptions.MinLevel"/>), the higher. The destination is of
    /// the data and never of the client. What it costs is taken by the caller, before (<see cref="TravelPaying"/>), and given back when this
    /// is false
    /// </summary>
    /// <param name="x">Of the world, in world units</param>
    /// <param name="y">See <paramref name="x"/></param>
    /// <param name="onlyFor">The kingdom it serves; NEUTRAL: all</param>
    /// <param name="minLevel">The lowest level, besides the one of the map</param>
    /// <param name="afterFight">See <see cref="WhyNotTravel"/>; an NPC gives true</param>
    /// <returns>
    /// True: the warp <b>began</b>, no more. The save comes after, and when it fails the session ends with no warp: the player is then where
    /// the database has him. False: nothing changed
    /// </returns>
    internal bool TryTravel(int x, int y, EEmpire onlyFor = EEmpire.NEUTRAL, byte minLevel = 0, bool afterFight = false)
    {
        _simulation?.AssertTick();
        var map = _world.GetMapAt((uint)x, (uint)y);
        if (map is not null && !MayEnter(map.Name))
        {
            this.SendText(Texts.Travel.MapClosed);
            return false;
        }

        if (!MayTravel(onlyFor, Math.Max(minLevel, map is null ? (byte)0 : MapMinLevel(map.Name)), afterFight)) return false;
        if (WhyNotArrive(map) is { } nobody)
        {
            this.SendText(nobody);
            return false;
        }

        Warp(x, y);
        return WarpTo is not null;
    }

    /// <summary>The town the scroll of the city takes him to: that of his kingdom on the map he stands on; none inside a copy (a dungeon has its own way out) or on a map with no town</summary>
    internal (int X, int Y)? TownForScroll() => CopyPlace is null ? TownPoint() : null;

    private bool MayTravel(EEmpire onlyFor, byte minLevel = 0, bool afterFight = false, bool inside = false)
    {
        if (WhyNotTravel(onlyFor, minLevel, afterFight, inside) is not { } why) return true;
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
    /// <param name="inside">To another point of the same map, with no reconnection: it has a shorter wait</param>
    internal (Text? Text, int Argument)? WhyNotTravel(EEmpire onlyFor = EEmpire.NEUTRAL, byte minLevel = 0, bool afterFight = false,
        bool inside = false, bool afterPlayerFight = false, bool deadToo = false)
    {
        if ((Dead && !deadToo) || !SessionGoesOn) return (null, 0); // dead, leaving, warping, or its session ends
        if (InWar) return (Texts.KingdomWar.NotHere, 0);
        // YangBusy: a yang unit whose outcome is not known. To the author of Reason.YangBusy (WhyNot, part B): its text goes here too
        if (PendingTrades != 0 || RewardPending || MarketBusy || YangBusy || TravelPaying) return (Texts.Travel.Busy, 0);
        if (Map is null || !NoWindowOpen || Trade is not null) return (Texts.Travel.CloseWindow, 0);
        if (_pvp.IsDueling(this)) return (Texts.Travel.InADuel, 0);
        if (EnemyOfAWarInSight()) return (Texts.Travel.InAWar, 0);
        if (afterFight && SecondsLeft(_lastFight, _travel.FightSeconds) is > 0 and var fight) return (Texts.Travel.InAFight, fight);
        if (afterPlayerFight && SecondsLeft(_lastPlayerFight, _travel.FightSeconds) is > 0 and var pvp) return (Texts.Travel.InAFight, pvp);
        if (SecondsLeft(inside ? _lastGoto : _enteredAt, inside ? _travel.GotoSeconds : _travel.WarpSeconds) is > 0 and var wait)
            return (Texts.Travel.TooSoon, wait);
        if (onlyFor != EEmpire.NEUTRAL && onlyFor != Empire) return (Texts.Travel.OtherKingdom, 0);
        return GetPoint(EPoint.LEVEL) < minLevel ? (Texts.Travel.Level, minLevel) : null;
    }

    private int SecondsLeft(TimeSpan? since, int wait) =>
        since is { } from ? (int)Math.Ceiling((from + TimeSpan.FromSeconds(wait) - HitClock).TotalSeconds) : 0;

    /// <summary>A guild war has no place of its own: it is fought where the two guilds see each other</summary>
    private bool EnemyOfAWarInSight()
    {
        if (Player.GuildId is null) return false;
        foreach (var entity in NearbyEntities)
        {
            if (entity is PlayerEntity { Dead: false } other && !other.IsHiddenFrom(this) && _pvp.AtWar(this, other)) return true;
        }

        return false;
    }
}
