namespace Pallasite.Game.GuildWars;

/// <summary>The numbers of a guild war that are plain arithmetic (docs/design/guild-wars.md); no state, so a case table tests them</summary>
public static class LadderRules
{
    /// <summary>1 when the first side wins, -1 when the second wins, 0 for a draw</summary>
    public static int Result(int scoreFirst, int scoreSecond) => scoreFirst.CompareTo(scoreSecond);

    /// <summary>
    /// What the winner gains and the loser loses: 5 % and 7 % of the loser's ladder points, rounded down; the gain is
    /// halved when the same two guilds ended a war between them a short while ago. Neither goes below zero.
    /// </summary>
    public static (int Gain, int Loss) Points(int loserPoints, bool repeated)
    {
        var points = Math.Max(0, loserPoints);
        var gain = (int)(points * 5L / 100);
        if (repeated) gain /= 2;
        return (gain, (int)(points * 7L / 100));
    }

    /// <summary>The new ladder points of the loser</summary>
    public static int Lose(int points, int loss) => Math.Max(0, points - loss);
}
