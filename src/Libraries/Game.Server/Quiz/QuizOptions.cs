using Pallasite.Game.Marriages;

namespace Pallasite.Game.Quiz;

/// <summary>The quiz event (docs/design/events/quiz-event.md): <c>Game:Quiz</c>. The ground is the operator's: nothing of it has a default</summary>
public class QuizOptions
{
    /// <summary>False: the server has no quiz</summary>
    public bool Enabled { get; set; }

    /// <summary>The number of the entry person, in the first villages (0: none, and nobody can enter)</summary>
    public uint EntryNpc { get; set; }

    /// <summary>Our choice: the most people in the hall, players and watchers</summary>
    public int Places { get; set; } = 200;

    /// <summary>The highest count of a prize; 0: one stack, as far as the item goes</summary>
    public int MaxPrizeCount { get; set; }

    /// <summary>The name of the quiz map</summary>
    public string Map { get; set; } = "";

    /// <summary>Where a player arrives, in meters from the corner of the map</summary>
    public MapSpot Entry { get; set; } = new() { X = -1, Y = -1 };

    /// <summary>The ground of the answer "yes"</summary>
    public MapArea AreaO { get; set; } = new();

    /// <summary>The ground of the answer "no"</summary>
    public MapArea AreaX { get; set; } = new();

    /// <summary>Where those who are out stand and watch</summary>
    public IList<MapArea> Stands { get; } = [];

    internal bool IsValid => !Enabled ||
        (Places is >= 1 and <= 1000 && !string.IsNullOrWhiteSpace(Map) && Entry is { IsValid: true } && AreaO is { IsValid: true } && AreaX is { IsValid: true } &&
         Stands.Count > 0 && Stands.All(x => x.IsValid && !x.Overlaps(AreaO) && !x.Overlaps(AreaX)) && !AreaO.Overlaps(AreaX) &&
         !AreaO.Holds(Entry.X * 100, Entry.Y * 100) && !AreaX.Holds(Entry.X * 100, Entry.Y * 100));

    internal const string Error = "Game:Quiz: with Enabled, set Map, Entry, AreaO, AreaX and at least one of Stands; every area has a Width and a Height " +
        "above 0, O, X and the stands do not overlap, and Entry is in neither O nor X; Places goes from 1 to 1000";
}

/// <summary>A rectangle of a map, in meters from its corner. It holds its near edges and not its far ones</summary>
public class MapArea
{
    public int X { get; set; }

    public int Y { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    internal bool IsValid => X >= 0 && Y >= 0 && Width is > 0 and <= 100_000 && Height is > 0 and <= 100_000 && X <= 100_000 && Y <= 100_000;

    /// <summary>Whether a position, in the map's own units (100 a meter) from its corner, is in: from X up to the last unit before X + Width</summary>
    internal bool Holds(int x, int y) => x >= X * 100 && x < (X + Width) * 100 && y >= Y * 100 && y < (Y + Height) * 100;

    internal bool Overlaps(MapArea other) => X < other.X + other.Width && other.X < X + Width && Y < other.Y + other.Height && other.Y < Y + Height;
}
