using System.Collections.Immutable;

namespace Pallasite.API.Game.Guild;

public class GuildData
{
    public uint Id { get; set; }
    public string Name { get; set; } = "";
    public uint OwnerId { get; set; }
    public byte Level { get; set; }
    public uint Experience { get; set; }
    public ushort MaxMemberCount { get; set; }
    public uint Gold { get; set; }

    /// <summary>The guild owns a plot (docs/design/guilds/guild-land.md)</summary>
    public bool HasLand { get; set; }
    public int LadderPoints { get; set; }
    /// <summary>The level (0 to 7) of the six guild skills, in the order of the skill table</summary>
    public ImmutableArray<byte> SkillLevels { get; set; } = [0, 0, 0, 0, 0, 0];

    /// <summary>The spirit left; <c>null</c> is full (the maximum of the guild's level)</summary>
    public int? Spirit { get; set; }

    public uint Wins { get; set; }
    public uint Draws { get; set; }
    public uint Losses { get; set; }
    public ImmutableArray<GuildMemberData> Members { get; set; }
    public ImmutableArray<GuildRankData> Ranks { get; set; }
}