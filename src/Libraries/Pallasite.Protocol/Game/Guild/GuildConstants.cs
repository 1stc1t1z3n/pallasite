namespace Pallasite.API.Game.Guild;

public static class GuildConstants
{
    public const byte RANKS_LENGTH = 15;
    public const byte NEWS_COUNT_MAX = 12;
    public const byte NEWS_MESSAGE_MAX_LENGTH = 50;
    public const int MAX_NEWS_LOAD = 25;
    public const byte RANK_NAME_MAX_LENGTH = 8;
    public const int LEADER_RANK_POSITION = 1;
    public const int NAME_MAX_LENGTH = 12;
    public const byte MEMBERS_MAX_DEFAULT = 32;
    public const byte DEFAULT_JOIN_RANK = 15;
    /// <summary>An invite not answered by then is gone, as in the original</summary>
    public static readonly TimeSpan INVITE_TIMEOUT = TimeSpan.FromSeconds(10);
    public const int MAX_LEVEL = 20;
    public const ushort MEMBERS_MAX = 70;

    /// <summary>
    /// How many members a guild takes: 32 at level 1 and 2 more for each level, 70 at most. The one place for the
    /// number: whatever shows or checks it asks here (docs/design/guilds.md)
    /// </summary>
    public static ushort MaxMembers(byte level) =>
        (ushort)Math.Min(MEMBERS_MAX, MEMBERS_MAX_DEFAULT + 2 * Math.Max(level - 1, 0));
}
