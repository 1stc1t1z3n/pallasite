using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.GuildWars;

/// <summary>A war that is not over, in the memory of this process (tick only)</summary>
internal sealed class War(StoredWar stored)
{
    public uint Id { get; } = stored.Id;
    public uint A { get; } = stored.GuildA;
    public uint B { get; } = stored.GuildB;
    public string NameA { get; } = stored.NameA;
    public string NameB { get; } = stored.NameB;
    public uint OwnerA { get; } = stored.OwnerA;
    public uint OwnerB { get; } = stored.OwnerB;
    public uint DeclaredBy { get; } = stored.DeclaredBy;
    public byte Type { get; } = stored.Type;
    public GuildWarStatus Status { get; set; } = stored.Status;
    public DateTime ExpiresAt { get; } = stored.ExpiresAt;
    public DateTime StartsAt { get; set; } = stored.StartsAt ?? default;
    public DateTime EndsAt { get; set; } = stored.EndsAt ?? default;
    public int ScoreA { get; set; } = stored.ScoreA;
    public int ScoreB { get; set; } = stored.ScoreB;
    public int KillsA { get; set; } = stored.KillsA;
    public int KillsB { get; set; } = stored.KillsB;

    /// <summary>The time is up: out of the running pairs, no hit and no point, only the end write is left</summary>
    public bool Over { get; set; }

    /// <summary>Per (killer guild, victim): when the guild last scored on that player and how many times in a row within the window</summary>
    public Dictionary<(uint Guild, uint Victim), (DateTime At, int Times)> Recent { get; } = [];
    public bool Dirty { get; set; }
    public bool Busy { get; set; }
    public int EndMisses { get; set; }

    /// <summary>The copy of the war's map, on the process that serves the map (null for a field war)</summary>
    public World.Map? Copy { get; set; }

    /// <summary>The members on this channel were told on which one the grounds are</summary>
    public bool ToldWhere { get; set; }

    /// <summary>A war on a map that was waiting or running when this process read it: its copy is gone with the process that had it</summary>
    public bool Orphan { get; init; }

    /// <summary>On the map's process: the different members of each side who came onto the map since the start</summary>
    public readonly HashSet<uint> CameA = [], CameB = [];

    /// <summary>How a war on a map ends when not by its score: 0 a draw, 1 guild A wins, -1 guild B</summary>
    public int? Outcome { get; set; }

    /// <summary>When the war ends because a side has nobody on the map, one for each side (null: somebody is there)</summary>
    public DateTime? NobodyA, NobodyB;

    /// <summary>The last time this process wrote (the map's process) or read (the others) that the war is being run</summary>
    public DateTime LastLook { get; set; }
    public DateTime LastFlush { get; set; }

    /// <summary>The kind with flags to carry</summary>
    public const byte FlagType = 2;

    /// <summary>The flags of a flag war (guild A's, guild B's) and their bases, while they stand on the copy</summary>
    public WarFlag[]? Flags { get; set; }

    public World.Entities.MonsterEntity?[] Bases { get; set; } = [];

    /// <summary>Where a side lands on the copy (and where its flag and base stand)</summary>
    public (int X, int Y) Landing(uint guild, World.Map copy)
    {
        var (x, y) = Type == FlagType
            ? guild == A ? (68, 69) : (171, 182)
            : guild == A ? (48, 52) : (183, 206);
        return ((int)copy.Position.X + x * 100, (int)copy.Position.Y + y * 100);
    }

    public bool Open => Status is GuildWarStatus.Waiting or GuildWarStatus.OnWar;
    public uint Target => DeclaredBy == A ? B : A;
    public bool Has(uint guild) => guild == A || guild == B;
    public uint Other(uint guild) => guild == A ? B : A;
    public string NameOf(uint guild) => guild == A ? NameA : NameB;
    public int ScoreOf(uint guild) => guild == A ? ScoreA : ScoreB;
}
