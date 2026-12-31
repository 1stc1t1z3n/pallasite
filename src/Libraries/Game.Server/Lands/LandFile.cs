using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pallasite.Game.Lands;

/// <summary>A plot of the file. <c>X</c>, <c>Y</c>, <c>Width</c> and <c>Height</c> are metres from the map's corner, as in the other content files</summary>
internal sealed record Plot(uint Id, string? Map, int X, int Y, int Width, int Height, uint Price, int GuildLevel, int? AgentX = null, int? AgentY = null)
{
    public (int X, int Y) Agent => (AgentX ?? X + Width / 2, AgentY ?? Y + Height / 2);

    public bool Holds(int x, int y) => x >= X && x < X + Width && y >= Y && y < Y + Height;
}

/// <summary><c>lands.json</c> (docs/guide/configuration/guild-land.md): the NPC that sells and the plots</summary>
internal sealed record LandFile(uint Agent, IReadOnlyList<Plot?>? Lands)
{
    /// <summary>The list of a map's plots goes in one packet, whose size is 16 bits: 3 bytes and 24 for each plot</summary>
    internal const int MostPlotsOnAMap = (ushort.MaxValue - 3) / 24;

    private const int MostMetres = 100_000; // far past any map, and small enough that the sums below stay in an int

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Reads the text and checks what needs no world</summary>
    public static bool TryParse(string text, out LandFile file, out string error)
    {
        file = new LandFile(0, []);
        try
        {
            if (JsonSerializer.Deserialize<LandFile>(text, Options) is not { } read)
            {
                error = "the file is empty";
                return false;
            }

            file = read;
        }
        catch (JsonException e)
        {
            error = e.Message;
            return false;
        }

        error = Problem(file) ?? "";
        return error.Length == 0;
    }

    private static string? Problem(LandFile file)
    {
        if (file.Agent == 0) return "agent is the number of the NPC that sells";
        if (file.Lands is not { Count: > 0 }) return "lands has no plot";
        var seen = new List<Plot>(file.Lands.Count);
        foreach (var plot in file.Lands)
        {
            if (plot is null || plot.Id == 0) return "a plot needs an id above 0";
            var name = $"plot {plot.Id}";
            if (string.IsNullOrWhiteSpace(plot.Map)) return $"{name} has no map";
            if (plot.X is < 0 or > MostMetres || plot.Y is < 0 or > MostMetres || plot.Width is < 1 or > MostMetres || plot.Height is < 1 or > MostMetres)
                return $"{name}: x and y are 0 or more, width and height 1 or more";
            if (plot.Price is 0 or > int.MaxValue) return $"{name}: price is required, from 1 to {int.MaxValue}";
            if (plot.GuildLevel is < 1 or > 20) return $"{name}: guildLevel goes from 1 to 20";
            if (!plot.Holds(plot.Agent.X, plot.Agent.Y)) return $"{name}: the agent stands outside the plot";
            foreach (var other in seen)
            {
                if (other.Id == plot.Id) return $"{name} is there twice";
                if (string.Equals(other.Map, plot.Map, StringComparison.Ordinal) && plot.X < other.X + other.Width && other.X < plot.X + plot.Width &&
                    plot.Y < other.Y + other.Height && other.Y < plot.Y + plot.Height)
                    return $"{name} lies over plot {other.Id}";
            }

            seen.Add(plot);
        }

        return file.Lands.GroupBy(x => x!.Map, StringComparer.Ordinal).FirstOrDefault(x => x.Count() > MostPlotsOnAMap) is { } crowded
            ? $"map {crowded.Key} has more than {MostPlotsOnAMap} plots"
            : null;
    }
}
