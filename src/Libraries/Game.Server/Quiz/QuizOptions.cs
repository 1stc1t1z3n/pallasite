using Pallasite.Game.Marriages;

namespace Pallasite.Game.Quiz;

/// <summary>The quiz event (docs/design/quiz-event.md): <c>Game:Quiz</c>. The ground is the operator's: nothing of it has a default</summary>
public class QuizOptions
{
    /// <summary>False: the server has no quiz</summary>
    public bool Enabled { get; set; }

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
        (!string.IsNullOrWhiteSpace(Map) && Entry is { IsValid: true } && AreaO is { IsValid: true } && AreaX is { IsValid: true } &&
         Stands.Count > 0 && Stands.All(x => x.IsValid && !x.Overlaps(AreaO) && !x.Overlaps(AreaX)) && !AreaO.Overlaps(AreaX));

    internal const string Error = "Game:Quiz: with Enabled, set Map, Entry, AreaO, AreaX and at least one of Stands; every area has a Width and a Height " +
        "above 0, and O, X and the stands do not overlap";
}

/// <summary>A rectangle of a map, in meters from its corner: from X up to X + Width, the far edge out</summary>
public class MapArea
{
    public int X { get; set; }

    public int Y { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    internal bool IsValid => X >= 0 && Y >= 0 && Width is > 0 and <= 100_000 && Height is > 0 and <= 100_000 && X <= 100_000 && Y <= 100_000;

    internal bool Overlaps(MapArea other) => X < other.X + other.Width && other.X < X + Width && Y < other.Y + other.Height && other.Y < Y + Height;
}
