using Pallasite.API.Game.World;

namespace Pallasite.API;

public interface IChatManager
{
    void Talk(IEntity entity, string message);
    /// <summary>A shout: read by the players of the speaker's kingdom and by staff, on every process</summary>
    Task ShoutAsync(IPlayerEntity speaker, string message);

    /// <summary>A line to every member of the speaker's party who is online on this channel, the speaker included; nothing without a party</summary>
    void PartyTalk(IPlayerEntity speaker, string message);

    /// <summary>A line to every member of the speaker's guild who is online, on every process, the speaker included; nothing without a guild</summary>
    Task GuildTalkAsync(IPlayerEntity speaker, string message);
    Task NoticeAsync(string message, bool big = false);
}