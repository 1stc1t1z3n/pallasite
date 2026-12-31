using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Types.Skills;

namespace Pallasite.API.Core.Models;

public sealed class PlayerData
{
    public uint Id { get; set; }
    public Guid AccountId { get; set; }
    public string Name { get; set; } = "";
    public EPlayerClassGendered PlayerClass { get; set; }
    public ESkillGroup SkillGroup { get; set; }
    public ulong PlayTime { get; set; }
    public byte Level { get; set; } = 1;
    public uint Experience { get; set; }
    public uint Gold { get; set; }
    public byte St { get; set; }
    public byte Ht { get; set; }
    public byte Dx { get; set; }
    public byte Iq { get; set; }
    public int PositionX { get; set; }
    public int PositionY { get; set; }
    public long Health { get; set; }
    public long Mana { get; set; }
    public long Stamina { get; set; }
    public uint BodyPart { get; set; }
    public uint HairPart { get; set; }

    /// <summary>The sash's look for the character select (F2-04): vnum − 85000, + 1000 from 19 %; 0 without one</summary>
    public uint SashPart { get; set; }

    /// <summary>
    /// Unix seconds before which no soul stone can be read (a quest flag of the original's grand master
    /// training quest): one wait for all the skills, 8 to 12 hours after a read
    /// </summary>
    public int GrandMasterNextReadTime { get; set; }
    public uint GivenStatusPoints { get; set; }
    public uint AvailableStatusPoints { get; set; }

    /// <summary>How many times <c>/stat-</c> can still take a point back (S2-06, a count the original keeps too)</summary>
    public uint StatResetCount { get; set; }

    /// <summary>The horse (docs/design/characters/horse.md): 0 for none, 1 to 30. The columns that follow are meaningless without one</summary>
    public byte HorseLevel { get; set; }

    /// <summary>The name given to the horse, and until when it keeps it (UTC)</summary>
    public string? HorseName { get; set; }
    public DateTime? HorseNameUntil { get; set; }

    /// <summary>The UTC day of the last test of a level (one a day)</summary>
    public DateTime? HorseTestDay { get; set; }

    /// <summary>Health in points (0 dead, up to 3 + level) as it was when <see cref="HorseOutSince"/> began or the horse went home, and the milliseconds already outside toward the next point lost; read through <c>HorseRules</c></summary>
    public int HorseHealth { get; set; }
    public int HorseOutMs { get; set; }

    /// <summary>Stamina in thousandths of a full bar (0 to 3000) as it was at <see cref="HorseStaminaAt"/>; read through <c>HorseRules</c></summary>
    public int HorseStamina { get; set; }

    /// <summary>Since when the horse is out of the stable (health goes down); null: at home, nothing counts</summary>
    public DateTime? HorseOutSince { get; set; }

    /// <summary>Since when <see cref="HorseStamina"/> counts, riding down or resting up; null: it stands as it is</summary>
    public DateTime? HorseStaminaAt { get; set; }

    /// <summary>What the player refuses (bit mask), see <c>BlockMode</c> in the game server</summary>
    public byte BlockMode { get; set; }
    public uint MinWeaponDamage { get; set; }
    public uint MaxWeaponDamage { get; set; }
    public uint MinAttackDamage { get; set; }
    public uint MaxAttackDamage { get; set; }
    public uint MaxHp { get; set; }
    public uint MaxSp { get; set; }

    /// <summary>HP drawn at each level-up so far (saved, so the max HP is not drawn again on every load).</summary>
    public uint RandomHp { get; set; }

    /// <summary>SP drawn at each level-up so far (saved, so the max SP is not drawn again on every load).</summary>
    public uint RandomSp { get; set; }

    /// <summary>
    /// Alignment (rank), as the original: −200000 to 200000; the client shows a tenth of it and
    /// picks the title and the name colour from that.
    /// </summary>
    public int Alignment { get; set; }
    public EEmpire Empire { get; set; }
    public byte Slot { get; set; }

    /// <summary>The body shape chosen at the create (0 or 1): the look without an armour or a body costume (<see cref="BodyPart"/> is what is worn)</summary>
    public byte Shape { get; set; }
    public uint AvailableSkillPoints { get; set; }
    public uint? GuildId { get; set; }

    /// <summary>The character is marked to get a new name at the character screen, and cannot enter the game before</summary>
    public bool MustChangeName { get; set; }

    /// <summary>When the name was last changed; null: never</summary>
    public DateTime? NameChangedAt { get; set; }

    /// <summary>Copy for a snapshot (all members are values or immutable)</summary>
    public PlayerData Clone() => (PlayerData)MemberwiseClone();
}
