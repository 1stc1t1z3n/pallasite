using Pallasite.API.Packets;

namespace Pallasite.Game.World.Entities;

/// <summary>What the party places notice (B2-39, kind 5) knows of a player: where he is and whether anything about him must not be told</summary>
/// <param name="Id">The character</param>
/// <param name="Map">The map instance (a dungeon copy is its own); the same reference means the same place</param>
/// <param name="Left">He has left the game</param>
/// <param name="Guarded">In an arena match, a duel or a guild war: a position told there is a position seen</param>
internal readonly record struct PlaceView(uint Id, object? Map, int X, int Y, bool Left, bool Guarded);

/// <summary>The rules of kind 5 as functions, so that a table of cases can test them without a world</summary>
internal static class PartyPlaces
{
    /// <summary>
    /// The members to tell about, written to <paramref name="into"/> (at most <see cref="Notice.PartyPlacesMax"/>): on the receiver's map instance, not him, not
    /// gone, beyond <paramref name="viewDistance"/>, and nobody at all when the receiver is guarded or when the member is. Returns how many, and a hash of what they say
    /// </summary>
    public static int Far(in PlaceView self, ReadOnlySpan<PlaceView> party, int viewDistance, Span<PlaceView> into, out int hash)
    {
        hash = 0;
        if (self.Guarded) return 0;
        var count = 0;
        foreach (var mate in party)
        {
            if (mate.Id == self.Id || mate.Left || mate.Guarded || !ReferenceEquals(mate.Map, self.Map) || self.Map is null) continue;
            long dx = mate.X - self.X, dy = mate.Y - self.Y;
            if (dx * dx + dy * dy <= (long)viewDistance * viewDistance) continue;
            if (count == into.Length || count == Notice.PartyPlacesMax) break;
            into[count++] = mate;
            hash = HashCode.Combine(hash, mate.Id, mate.X, mate.Y);
        }

        return count;
    }
}

/// <summary>What the client was last told of the places: nothing again when nothing moved, one empty notice when nobody is out of sight any more, and a new start after a warp</summary>
internal struct PartyPlacesTold
{
    private int _count, _hash;

    /// <summary>True when a notice has to be sent for this look; the look is then what the client has</summary>
    public bool Changed(int count, int hash)
    {
        if (count == _count && (count == 0 || hash == _hash)) return false;
        (_count, _hash) = (count, hash);
        return true;
    }

    /// <summary>A login or a warp: the client forgot, so the next look is told again if there is anything to tell</summary>
    public void Forget() => (_count, _hash) = (0, 0);

    /// <summary>Something was told and is still on the client</summary>
    public readonly bool Holds => _count != 0;
}
