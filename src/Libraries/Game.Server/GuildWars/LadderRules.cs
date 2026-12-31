namespace Pallasite.Game.GuildWars;

/// <summary>The numbers of a guild war that are plain arithmetic (docs/design/guilds/guild-wars.md); no state, so a case table tests them</summary>
public static class LadderRules
{
    /// <summary>1 when the first side wins, -1 when the second wins, 0 for a draw</summary>
    public static int Outcome(int scoreFirst, int scoreSecond) => scoreFirst.CompareTo(scoreSecond);

    /// <summary>
    /// How a war on a map ends when a side had nobody there for too long: a draw before 5 minutes; after that the side
    /// with people wins, and with both empty the higher score (<see cref="Outcome"/>)
    /// </summary>
    public static int EmptySideOutcome(TimeSpan sinceStart, int thereFirst, int thereSecond, int scoreFirst, int scoreSecond) =>
        sinceStart < TimeSpan.FromMinutes(5) ? 0
        : thereFirst > 0 && thereSecond == 0 ? 1
        : thereSecond > 0 && thereFirst == 0 ? -1
        : Outcome(scoreFirst, scoreSecond);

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

    /// <summary>
    /// Whether a won war moves the ladder: the winner made at least <paramref name="minKills"/> kills of different
    /// victims. A war below that is still won, and the ladder stays as it was.
    /// </summary>
    public static bool Moves(int winnerKills, int minKills) => winnerKills >= minKills;

    /// <summary>
    /// What a kill scores: the victim's level the first time a guild kills that player in a while, half of it the second
    /// time within <c>RepeatKillMinutes</c> of the last, and nothing from the third on. <paramref name="recentKills"/>
    /// is how many times the guild killed this player inside that window already.
    /// </summary>
    public static int KillPoints(int level, int recentKills) => recentKills switch { <= 0 => level, 1 => level / 2, _ => 0 };

    /// <summary>The new ladder points of the loser</summary>
    public static int Lose(int points, int loss) => Math.Max(0, points - loss);
}
