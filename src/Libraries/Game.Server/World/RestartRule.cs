namespace Pallasite.Game.World;

/// <summary>
/// How a dead player may restart. The server's own rule comes from the options (<c>Game:Restart</c>). A place that
/// decides its own replaces it at the death: the copy the player is in (<see cref="Place.Restart"/>, for a dungeon or
/// an arena) or the guild war that killed it (<c>Game:Guild:WarRestart*</c>).
/// </summary>
/// <param name="HereWait">Time after the death before "restart here"</param>
/// <param name="TownWait">Time after the death before "restart in town"</param>
/// <param name="HereAllowed">False: "restart here" is refused, only the town is left</param>
/// <param name="Here">Where "restart here" puts the player; null: where it died</param>
/// <param name="Town">Where "restart in town" puts the player; null: the exit of its copy, else its empire's town on the map</param>
/// <param name="HereFull">"Restart here" gives the whole life and SP (the maximum after the affects the death took), not the usual 50</param>
/// <param name="TownFull">"Restart in town" gives the whole life and SP too, and so does a logout while dead</param>
/// <param name="Protect">The seconds of protection after either restart; null: the server's own, after "restart here" alone</param>
public readonly record struct RestartRule(
    TimeSpan HereWait, TimeSpan TownWait, bool HereAllowed = true, (int X, int Y)? Here = null, (int X, int Y)? Town = null,
    bool HereFull = false, bool TownFull = false, int? Protect = null);
