using Pallasite.API.Core.Timekeeping;

namespace Pallasite.Game.World;

/// <summary>
/// The right of one character to stand on a map that is not the world's (a copy). It knows nothing of dungeons: a dungeon and an arena both
/// make one. It holds the character, the map, where the character comes in and where it goes out. While a character has one, every save
/// writes the exit as its position (<c>PlayerEntity.SyncRow</c>), so the database never has a position inside a copy and a crash
/// needs no repair (docs/design/dungeons/instances.md section 3). Only on the tick.
/// </summary>
internal sealed class Place(uint characterId, Map map, (int X, int Y) entry, (int X, int Y) exit)
{
    public uint CharacterId { get; } = characterId;

    /// <summary>The copy</summary>
    public Map Map { get; } = map;

    /// <summary>Where the character stands when it comes back: the start of the floor, which a dungeon moves</summary>
    public (int X, int Y) Entry { get; set; } = entry;

    public (int X, int Y) Exit { get; } = exit;

    /// <summary>Where the character looks when he is put on the start of the floor (the first thing the floor puts, from the file); null: as he stood</summary>
    public (int X, int Y)? Look { get; set; }

    /// <summary>Since when the character is not in the world on this map (null: it is, or it was not looked at yet)</summary>
    public ServerTimestamp? AbsentSince { get; set; }

    /// <summary>The character died here and was not stood up since, so a logout left it dead: it comes back alive only if the copy lets it. In memory, on the tick</summary>
    public bool Dead { get; set; }

    /// <summary>
    /// How a death on this copy restarts (a dungeon's floor, an arena); null: the server's own rule. It wins wholly over the rule of
    /// a guild war (its wait, <see cref="RestartRule.HereAllowed"/> and <see cref="RestartRule.HereFull"/>).
    /// Known limit: who logs out dead comes back alive in town at the next login, so a wait longer than a relogin can be skipped by
    /// one. Not measured: with the defaults (10 s and 7 s) it costs little, as the server holds no logout of its own (the client's
    /// countdown is the client's); a copy with a longer wait shares the limit.
    /// </summary>
    public RestartRule? Restart { get; set; }

    /// <summary>
    /// A match: the life and the SP the character had when he came in. The saves write these while he has this place, whatever happened in it
    /// (a death, a logout), so a match heals nobody and kills nobody
    /// </summary>
    public (long Health, long Mana)? Restore { get; set; }

    /// <summary>A match: the affects (type and apply) he had on him at the entry; a warp puts them back as new objects, so they are not kept by reference. They stay (a death takes none, the exit takes none); the others go at the exit</summary>
    public HashSet<(uint Type, Pallasite.API.Game.Types.Items.EApplyType ApplyOn)>? Brought { get; set; }

    /// <summary>He is here to watch a guild war: he arrives unseen and takes no part</summary>
    public bool Watching { get; set; }

    /// <summary>The match of this place is over for him: whatever keeps him in the copy (a warp that was pending) is tried again each second</summary>
    public bool Over { get; set; }

    /// <summary>
    /// What the character <b>did</b> in this copy, for the prize of a dungeon: phases that ran while it was in the copy, and in how many of them it
    /// acted (<c>PlayerEntity.Acted</c>: damage dealt, a heal or a blessing given). Being hit or blessed alone is no act. In memory, on the tick
    /// </summary>
    public int PhasesRan { get; set; }

    public int PhasesActed { get; set; }

    /// <summary>Which of the party he is, from 0: the entry, a floor and the exit put the members one or two paces apart by it, not all on one point (<c>DungeonManager.Spread</c>)</summary>
    public int Slot { get; set; }

    /// <summary>The character has been in the copy: from then on every phase that ends counts for it, also while it is away</summary>
    public bool Entered { get; set; }

    /// <summary>What the character did in the phase that runs, in points of life: the damage he dealt to monsters, the damage monsters dealt to him, the life he gave back to members</summary>
    public long Work { get; set; }

    /// <summary>The acts of the phase that runs: a blow that did damage, a blow taken from a monster, a healing that gave life back (one each)</summary>
    public int Acts { get; set; }

    /// <summary>Strengthening or cleansing skills he cast on members in the phase that runs (each counts half of what a phase asks)</summary>
    public int Casts { get; set; }

    /// <summary>The character was told, once, that what is left on the ground is lost with the copy</summary>
    public bool Told { get; set; }
}
