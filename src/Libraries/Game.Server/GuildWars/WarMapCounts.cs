namespace Pallasite.Game.GuildWars;

/// <summary>The two command lines of the chat that say how many are on a war's map (docs/design/guilds/guild-war-maps.md, 7)</summary>
internal static class WarMapCounts
{
    /// <summary>To the one who comes in to watch, so that his client knows it: a member of a side looks no different from a fighter otherwise. No line at
    /// leaving: the way out is a warp</summary>
    public const string Watching = "ObserverMode 1";

    public static string Watchers(int watchers) => $"ObserverCount {watchers}";

    /// <summary>A is the guild with the lower number</summary>
    public static string Sides(uint guildA, int countA, uint guildB, int countB, int watchers) =>
        $"WarUC {guildA} {countA} {guildB} {countB} {watchers}";
}
