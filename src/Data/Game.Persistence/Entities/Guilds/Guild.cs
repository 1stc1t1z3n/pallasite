using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Pallasite.Game.Persistence.Entities.Guilds;

public class Guild
{
    /// <summary>
    /// Locks the guild's row until the transaction ends (an update that changes nothing). Every flow that must not run beside another of
    /// the same guild takes this one lock. 0 rows: the guild is gone
    /// </summary>
    public static Task<int> LockAsync(GameDbContext db, uint guildId, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(db);
        return db.Guilds.Where(x => x.Id == guildId).ExecuteUpdateAsync(x => x.SetProperty(g => g.LadderPoints, g => g.LadderPoints), token);
    }

    public uint Id { get; set; }

    [StringLength(12)] public required string Name { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public uint OwnerId { get; set; }
    public byte Level { get; set; }

    /// <summary>The level the guild had at the last step of its altar of power: the next one takes a higher one</summary>
    public byte AltarStepLevel { get; set; }
    public uint Experience { get; set; }
    /// <summary>
    /// Written at founding and at each level (<c>GuildConstants.MaxMembers</c>) so that an older build finds the right number;
    /// never read: the limit follows from <see cref="Level"/>
    /// </summary>
    public ushort MaxMemberCount { get; set; }
    public uint Gold { get; set; }

    /// <summary>Ladder points: a guild needs more than zero to fight a war (docs/design/guilds/guild-wars.md)</summary>
    public int LadderPoints { get; set; } = 1000;

    /// <summary>The level (0 to 7) of each guild skill, in the order of <c>GuildSkills.All</c>; the points free are worked out, not stored</summary>
    public byte SkillBlood { get; set; }
    public byte SkillBenediction { get; set; }
    public byte SkillArmour { get; set; }
    public byte SkillAcceleration { get; set; }
    public byte SkillWrath { get; set; }
    public byte SkillCasting { get; set; }

    /// <summary>The guild's spirit left; <c>null</c> is full (the maximum of the guild's level), so a level gained or an old guild needs no write</summary>
    public int? Spirit { get; set; }

    public uint Wins { get; set; }
    public uint Draws { get; set; }
    public uint Losses { get; set; }

    public ICollection<GuildMember> Members { get; set; } = null!;
    public ICollection<GuildRank> Ranks { get; set; } = null!;
    public GuildLand? Land { get; set; }
    public ICollection<GuildNews> News { get; set; } = null!;
    public Player Leader { get; set; } = null!;

    internal static void Configure(EntityTypeBuilder<Guild> builder, DatabaseFacade database)
    {
        // the order of the guild ranking of the site (management API)
        builder.HasIndex(x => new { x.Level, x.Experience, x.Id }).IsDescending(true, true, false);
        builder.HasOne(x => x.Leader)
            .WithMany(x => x.GuildsToLead)
            .HasForeignKey(x => x.OwnerId);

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
    }
}