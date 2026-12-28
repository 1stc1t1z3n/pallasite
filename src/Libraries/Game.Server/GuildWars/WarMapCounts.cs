namespace Pallasite.Game.GuildWars;

/// <summary>The two command lines of the chat that say how many are on a war's map (docs/design/guild-war-maps.md, 7)</summary>
internal static class WarMapCounts
{
    public static string Watchers(int watchers) => $"ObserverCount {watchers}";

    /// <summary>A is the guild with the lower number</summary>
    public static string Sides(uint guildA, int countA, uint guildB, int countB, int watchers) =>
        $"WarUC {guildA} {countA} {guildB} {countB} {watchers}";
}
