using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Skills;
using Pallasite.Game.Persistence.Entities.Guilds;

namespace Pallasite.Game.Persistence.Entities;

public class Player
{
    public required uint Id { get; set; }
    public required Guid AccountId { get; set; }
    public required DateTime CreatedAt { get; set; }
    public required DateTime UpdatedAt { get; set; }
    public required EEmpire Empire { get; set; }
    public required byte PlayerClass { get; set; }
    public required byte SkillGroup { get; set; }
    [DefaultValue(0)] public required ulong PlayTime { get; set; }
    [DefaultValue(1)] public required byte Level { get; set; }
    [DefaultValue(0)] public required uint Experience { get; set; }
    [DefaultValue(0)] public required uint Gold { get; set; }
    [DefaultValue(0)] public required byte St { get; set; }
    [DefaultValue(0)] public required byte Ht { get; set; }
    [DefaultValue(0)] public required byte Dx { get; set; }
    [DefaultValue(0)] public required byte Iq { get; set; }
    public required int PositionX { get; set; }
    public required int PositionY { get; set; }
    public required long Health { get; set; }
    public required long Mana { get; set; }
    public required long Stamina { get; set; }
    [DefaultValue(0)] public required uint BodyPart { get; set; }
    [DefaultValue(0)] public required uint HairPart { get; set; }
    [DefaultValue(0)] public uint SashPart { get; set; }
    [DefaultValue(0)] public int GrandMasterNextReadTime { get; set; }
    [StringLength(24)] public required string Name { get; set; }
    public bool MustChangeName { get; set; }
    public DateTime? NameChangedAt { get; set; }
    [DefaultValue(0)] public required uint GivenStatusPoints { get; set; }
    [DefaultValue(0)] public required uint AvailableStatusPoints { get; set; }
    [DefaultValue(0)] public required uint AvailableSkillPoints { get; set; }
    [DefaultValue(0)] public uint RandomHp { get; set; }
    [DefaultValue(0)] public uint RandomSp { get; set; }
    [DefaultValue(0)] public int Alignment { get; set; }
    [DefaultValue(0)] public uint StatResetCount { get; set; }

    [DefaultValue(0)] public byte HorseLevel { get; set; }
    [StringLength(24)] public string? HorseName { get; set; }
    public DateTime? HorseNameUntil { get; set; }
    public DateTime? HorseTestDay { get; set; }
    [DefaultValue(0)] public int HorseHealth { get; set; }
    [DefaultValue(0)] public int HorseOutMs { get; set; }
    [DefaultValue(0)] public int HorseStamina { get; set; }
    public DateTime? HorseOutSince { get; set; }
    public DateTime? HorseStaminaAt { get; set; }

    /// <summary>What the player refuses (a bit mask: exchange, party, guild, whisper, friend requests)</summary>
    [DefaultValue(0)] public byte BlockMode { get; set; }

    /// <summary>The place of the character on the select screen (0 to 3): chosen at its create, unique in the account, never moved</summary>
    [DefaultValue(0)] public byte Slot { get; set; }

    /// <summary>The body shape chosen at the create (0 or 1): what is shown when no armour or costume is worn. Never changed</summary>
    [DefaultValue(0)] public byte Shape { get; set; }

    /// <summary>
    /// Counts the selections of this character: only the last session that selected it can write it (ADR-003).
    /// Raised by character select alone, never by the write-behind queue, and not part of <c>PlayerData</c>.
    /// </summary>
    [DefaultValue(0)] public long SessionNumber { get; set; }


    public uint? GuildId { get; set; }
    public Guild? Guild { get; set; }

    /// <summary>When the player last left or was removed from a guild (start of the withdraw penalty)</summary>
    public DateTime? GuildWithdrawnAt { get; set; }

    /// <summary>When the player last disbanded a guild (start of the disband penalty)</summary>
    public DateTime? GuildDisbandedAt { get; set; }

    /// <summary>
    /// Guilds where the player is leader of. Should be empty or 1
    /// </summary>
    public ICollection<Guild> GuildsToLead { get; set; } = null!;

    public ICollection<GuildMember> Members { get; set; } = null!;
    public ICollection<GuildNews> WrittenGuildNews { get; set; } = null!;
    public ICollection<PlayerQuickSlot> QuickSlots { get; set; } = null!;
    public ICollection<PlayerShopPrice> ShopPrices { get; set; } = null!;
    public ICollection<PlayerAffect> Affects { get; set; } = null!;

    /// <summary>One character per slot of an account: two creates that race for a slot, the index decides</summary>
    public const string SLOT_INDEX = "IX_Players_AccountId_Slot";

    /// <summary>How SQLite names the same index when it refuses a row: by its columns, not by its name</summary>
    public const string SLOT_INDEX_SQLITE = "Players.AccountId, Players.Slot";

    internal static void Configure(EntityTypeBuilder<Player> builder, DatabaseFacade database)
    {
        // the order of the level ranking of the site (management API): the top is read from the index, not sorted
        builder.HasIndex(x => new { x.Level, x.Experience, x.Id }).IsDescending(true, true, false);
        builder.HasIndex(x => new { x.AccountId, x.Slot }).IsUnique().HasDatabaseName(SLOT_INDEX);
        if (database.IsSqlite() || database.IsNpgsql())
        {
            builder.Property(x => x.CreatedAt).HasDefaultValueSql("current_timestamp");
            builder.Property(x => x.UpdatedAt).HasDefaultValueSql("current_timestamp");
        }
        else if (database.IsMySql())
        {
            builder.Property(x => x.CreatedAt).HasDefaultValueSql("(CAST(CURRENT_TIMESTAMP AS DATETIME(6)))");
            builder.Property(x => x.UpdatedAt).HasDefaultValueSql("(CAST(CURRENT_TIMESTAMP AS DATETIME(6)))");
        }

        builder.HasOne(x => x.Guild)
            .WithMany()
            .HasForeignKey(x => x.GuildId)
            .HasPrincipalKey(x => x.Id)
            .OnDelete(DeleteBehavior.SetNull);


        builder.HasData([
            new Player
            {
                AccountId = Guid.Parse("E34FD5AB-FB3B-428E-935B-7DB5BD08A3E5"),
                Name = "Admin",
                St = 99,
                Ht = 99,
                Dx = 99,
                Iq = 99,
                Health = 99_999,
                Mana = 99_999,
                Experience = 0,
                Level = 99,
                PlayerClass = 0,
                CreatedAt = new DateTime(2024,
                    1,
                    1,
                    0,
                    0,
                    0,
                    DateTimeKind.Utc),
                Gold = 2_000_000_000,
                PositionX = 958870,
                PositionY = 272788,
                Id = 1,
                UpdatedAt = default,
                Empire = EEmpire.JINNO,
                SkillGroup = (byte)ESkillGroup.BRANCH_A,
                PlayTime = 0,
                Stamina = 0,
                BodyPart = 0,
                HairPart = 0,
                GivenStatusPoints = 0,
                AvailableStatusPoints = 0,
                AvailableSkillPoints = 99,
                // level 99 with the average per-level draw (40 HP, 20 SP) for the 98 level-ups
                RandomHp = 98 * 40,
                RandomSp = 98 * 20
            }
        ]);
    }
}