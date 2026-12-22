using Pallasite.API.Game.Types.Guild;

namespace Pallasite.API.Game.Guild;

public class GuildRankData
{
    public byte Position { get; set; }
    public string Name { get; set; } = "";
    public GuildRankPermissions Permissions { get; set; }
}
