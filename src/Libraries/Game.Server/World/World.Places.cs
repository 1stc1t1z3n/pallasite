using Microsoft.Extensions.Logging;
using Pallasite.API.Core.Timekeeping;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.World;

// The places of the characters on the copies (docs/design/instances.md). Tick thread only, as every piece of the world
public partial class World
{
    private static readonly TimeSpan PlaceCheckEvery = TimeSpan.FromSeconds(1);

    private readonly Dictionary<uint, Place> _places = new();
    private readonly List<Place> _placeScratch = new();
    private ServerTimestamp? _placesChecked;
    private ServerTimestamp _tickAt;

    /// <summary>The place of a character, or null</summary>
    internal Place? PlaceOf(uint characterId)
    {
        _simulation?.AssertTick();
        return _places.GetValueOrDefault(characterId);
    }

    internal int PlaceCount => _places.Count;

    /// <summary>Every place of the world, for a look that allocates nothing (the caller picks its copy's). On the tick</summary>
    internal Dictionary<uint, Place>.ValueCollection AllPlaces => _places.Values;

    /// <summary>The places on a copy, in a list that is the caller's</summary>
    internal List<Place> PlacesOn(Map copy) => [.. _places.Values.Where(p => p.Map == copy)];

    // a line this old says nothing any more to who reads it (our choice)
    private static readonly TimeSpan PlaceLostKept = TimeSpan.FromHours(1);

    // ponytail: in memory, so a restart forgets both (it closed every copy too); a saved row if they must outlive one
    private readonly Dictionary<uint, ServerTimestamp> _placeLost = new();
    private readonly Dictionary<uint, List<Action<PlayerEntity>>> _atLogin = new();
    private readonly Dictionary<(uint Character, string Key), Action<PlayerEntity>> _onceAtLogin = new(); // the newest of each key

    internal int PlaceLostWaiting => _placeLost.Count;

    /// <summary>What is to be saved for a character: now when he is in the game, else when he is next in it</summary>
    internal void NowOrAtLogin(uint characterId, Action<PlayerEntity> act)
    {
        if (GetPlayerByPid(characterId) is PlayerEntity { LeftTheGame: false, SpawnedOn: not null } player) act(player);
        else AtNextLogin(characterId, act);
    }

    /// <summary>Kept in memory for the next time the character is in the game: one for each key, the newest</summary>
    internal void OnceAtNextLogin(uint characterId, string key, Action<PlayerEntity> act) => _onceAtLogin[(characterId, key)] = act;

    private void AtNextLogin(uint characterId, Action<PlayerEntity> act)
    {
        if (_atLogin.TryGetValue(characterId, out var kept)) kept.Add(act);
        else _atLogin[characterId] = [act];
    }

    /// <summary>A character whose place was ended while he was away reads it now, or when he is next in the game</summary>
    internal void TellPlaceLost(uint characterId)
    {
        if (GetPlayerByPid(characterId) is PlayerEntity { LeftTheGame: false, SpawnedOn: not null } player) player.SendText(Texts.Dungeons.PlaceLost);
        else _placeLost[characterId] = _tickAt;
    }

    /// <summary>At the entry in the game</summary>
    internal void DoWhatWaited(PlayerEntity player)
    {
        if (_placeLost.Remove(player.Player.Id)) player.SendText(Texts.Dungeons.PlaceLost);
        if (_atLogin.Remove(player.Player.Id, out var kept))
        {
            foreach (var act in kept) act(player);
        }

        if (_onceAtLogin.Count == 0) return;
        foreach (var key in _onceAtLogin.Keys.Where(k => k.Character == player.Player.Id).ToList())
        {
            if (_onceAtLogin.Remove(key, out var act)) act(player); // taken out first: it may ask to be kept again
        }
    }

    /// <summary>
    /// At the selection of the character, before the client is told where it is: a character with a place stands at its entry, whatever the row
    /// says (the row has the exit). Runs on the tick, which owns the position.
    /// </summary>
    internal Task PutAtTheEntryAsync(PlayerEntity player) => _simulation is null ? PutAtTheEntryOnTheTickAsync(player) : _simulation.RunAsync(() => PutAtTheEntryOnTheTickAsync(player));

    private Task PutAtTheEntryOnTheTickAsync(PlayerEntity player)
    {
        if (_places.TryGetValue(player.Player.Id, out var place) && !place.Map.Closing)
        {
            if (place.Map.Rules is { } rules && (!rules.Admits(player) || (place.Dead && !rules.MayComeBack(player))))
            {
                RemovePlace(player.Player.Id); // not let back in (no deaths left, a level out of bounds): the row has the exit and that is where he stands
                return Task.CompletedTask;
            }

            place.Dead = false; // it comes back standing
            var at = Pallasite.Game.Dungeons.DungeonManager.Spread(place.Map, place.Entry, place.Slot); // one who comes back stands where his slot is, not on the others
            player.Face(place.Look, at.X, at.Y);
            player.PlaceAt(at.X, at.Y);
            player.PutAtEntry = place; // SpawnEntity looks again: the place may be gone by then
        }
        else if (!player.LeftTheGame && GetMapAt((uint)player.PositionX, (uint)player.PositionY) is Map saved)
        {
            // the other ways a login puts somebody elsewhere are decided here too, before the client is told where it stands
            // (SpawnEntity checks them again, for what changes between the two)
            if (player.Groups.Count == 0 && OnlyCopied is { } copied && copied.IsOnlyCopied(saved.Name) && !copied.MayStay(player, saved.Name)) saved = LeaveOnlyCopied(player, saved) as Map ?? saved;
            if (!player.MayEnter(saved.Name)) _ = LeaveClosed(player);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Gives a character a place on a copy of this world, from now: the copy counts it as somebody (it does not close for want of players while
    /// the character is on its way), and the saves of the character write the exit. The character comes in through <see cref="SpawnEntity"/>,
    /// which puts it on the map of its place. Null, and nothing changes: not a copy of this world (or one that closes), the character has a
    /// place already, or the entry is not inside the copy. One call in the tick that made the copy is the normal case.
    /// </summary>
    internal Place? Enter(uint characterId, Map copy, (int X, int Y) entry, (int X, int Y) exit)
    {
        ArgumentNullException.ThrowIfNull(copy);
        _simulation?.AssertTick();
        if (!copy.IsCopy || copy.Closing || !_copies.Contains(copy)) return null;
        if (!copy.IsPositionInside(entry.X, entry.Y)) return null;
        if (_places.ContainsKey(characterId)) return null;

        var place = new Place(characterId, copy, entry, exit);
        _places.Add(characterId, place);
        copy.PlaceCount++;
        // in the world already: its saves write the exit from now, and the database has it at once
        if (GetPlayerByPid(characterId) is PlayerEntity { LeftTheGame: false } player)
        {
            player.DismissHorse();
            player.EndGuildEffects(); // the guild skills do not reach into a dungeon or a match; no warp keeps them, the way into a war's copy either
            // the one place that gives a place (the dungeons and the arena both come here): a rider stays in the saddle only for a copy that takes horses,
            // and his warp gets him on again where he arrives
            if (!copy.Horses) player.GetOffHorse();
            player.CopyPlace = place;
            player.SavePlayerSnapshot();
        }

        return place;
    }

    /// <summary>Takes the place of a character away. The entity that holds it keeps writing the exit until it leaves the world</summary>
    internal bool RemovePlace(uint characterId)
    {
        _simulation?.AssertTick();
        if (!_places.Remove(characterId, out var place)) return false;
        place.Map.PlaceCount--;
        place.Map.Rules?.PlaceEnded(characterId);
        // a copy's own restart rule ends with the place (its points are inside the copy): one who is dead stands up by the ordinary rule
        place.Restart = null;
        if (GetPlayerByPid(characterId) is PlayerEntity holder && holder.CopyPlace == place) holder.Restart = holder.StandardRestart;
        // not on that copy (it left by another way, or never came): its saves write where it is. On the copy it keeps the place until its warp
        // sets the destination, which is what the closing of the copy and a staff warp do. One on a warp keeps it too: on the way in, his saves
        // must not write the entry of a copy he no longer has a place on
        if (GetPlayerByPid(characterId) is PlayerEntity { WarpTo: null } player && player.CopyPlace == place && player.SpawnedOn != place.Map) player.CopyPlace = null;
        return true;
    }

    /// <summary>Once a second: a character that is not in the world on its map for <c>Game:Dungeons:AbsentSeconds</c> loses its place</summary>
    private void UpdatePlaces(TickContext ctx)
    {
        if (_placesChecked is { } last && ctx.ElapsedSince(last) < PlaceCheckEvery) return;
        _placesChecked = ctx.Timestamp;

        foreach (var (character, since) in _placeLost)
        {
            if (ctx.ElapsedSince(since) >= PlaceLostKept) _placeLost.Remove(character);
        }

        var absent = TimeSpan.FromSeconds(Dungeons.AbsentSeconds);
        _placeScratch.Clear();
        _placeScratch.AddRange(_places.Values);
        foreach (var place in _placeScratch)
        {
            if (GetPlayerByPid(place.CharacterId) is PlayerEntity { LeftTheGame: false } player && player.SpawnedOn == place.Map)
            {
                place.AbsentSince = null;
                if (place.Over) player.LeaveToExit(); // the match let him go and the warp did not begin (one was pending): again
                continue;
            }

            if (place.AbsentSince is not { } since) place.AbsentSince = ctx.Timestamp;
            else if (ctx.ElapsedSince(since) >= absent && !place.Map.ForWar) // who signed up for a war stays signed up until it ends
            {
                _logger.LogInformation("The place of character {Id} on copy {Number} of {Map} ended: absent for {Seconds} s", place.CharacterId,
                    place.Map.Number, place.Map.Name, Dungeons.AbsentSeconds);
                RemovePlace(place.CharacterId);
            }
        }

        _placeScratch.Clear();
    }

    /// <summary>
    /// A copy that closes: its places end and whoever is in it goes to its exit. Done before it is emptied, and again each tick it stays
    /// (nothing new can come: <see cref="Enter"/> and <see cref="SpawnEntity"/> refuse a closing copy)
    /// </summary>
    private void ReleasePlaces(Map copy)
    {
        if (copy.PlaceCount > 0)
        {
            _placeScratch.Clear();
            foreach (var place in _places.Values)
            {
                if (place.Map == copy) _placeScratch.Add(place);
            }

            foreach (var place in _placeScratch) RemovePlace(place.CharacterId);
            _placeScratch.Clear();
        }

        foreach (var entity in copy.Entities)
        {
            if (entity is PlayerEntity player) player.LeaveToExit();
        }
    }
}
