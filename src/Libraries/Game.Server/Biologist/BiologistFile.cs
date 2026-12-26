using System.Text.Json;
using Pallasite.API.Game.Types.Items;

#pragma warning disable CA1002 // plain lists: the file is read once, then only read
namespace Pallasite.Game.Biologist;

/// <summary>One lasting bonus: an apply type of the game and its value</summary>
internal sealed class BonusDef
{
    public string Apply { get; init; } = "";
    public int Value { get; init; }

    /// <summary>The apply type <see cref="Apply"/> names (set by <see cref="BiologistFile.TryParse"/>)</summary>
    internal EApplyType Type { get; set; }
}

/// <summary>One option of a step that lets the player choose: what it gives and a short text for the question (null: the apply names)</summary>
internal sealed class BonusChoice
{
    public string? Label { get; init; }
    public List<BonusDef> Bonuses { get; init; } = [];
}

/// <summary>One step of the Biologist (docs/design/biologist.md): what is asked, from whom, the second part, the prize</summary>
internal sealed class BiologistStep
{
    /// <summary>The level from which the step can be handed in; the steps are done in order</summary>
    public int Level { get; init; }

    public uint Piece { get; init; }
    public int Count { get; init; }

    /// <summary>The monsters whose kills drop the piece for the player of the open step</summary>
    public List<uint> From { get; init; } = [];

    /// <summary>The chance of a drop of the piece, in percent (our choice when the file does not say: 5)</summary>
    public double DropPercent { get; init; } = 5;

    /// <summary>The second part: one item, a drop of <see cref="StoneFrom"/> (0: none, the step ends with the last piece)</summary>
    public uint Stone { get; init; }

    public List<uint> StoneFrom { get; init; } = [];

    /// <summary>Our choice when the file does not say: 1 %</summary>
    public double StonePercent { get; init; } = 1;

    /// <summary>The box given with the lasting bonus (0: none)</summary>
    public uint Box { get; init; }

    /// <summary>The lasting bonuses of the step; or <see cref="Choices"/>, one of which the player picks</summary>
    public List<BonusDef> Bonus { get; init; } = [];

    public List<BonusChoice> Choices { get; init; } = [];

    /// <summary>Hours of the wait of this step; null: the file's</summary>
    public double? WaitHours { get; init; }
}

/// <summary>The operator's file <c>biologist.json</c>: none by default (the game table of the classic is not in this repository)</summary>
internal sealed class BiologistFile
{
    /// <summary>The NPC that asks, takes the pieces and gives the prizes (a monster of the type NPC)</summary>
    public uint Npc { get; init; }

    /// <summary>The item that raises the chance of the next piece (0: none)</summary>
    public uint Elixir { get; init; }

    /// <summary>Our choice when the file does not say: 60 % accepted, 90 % with the elixir, 22 hours of wait</summary>
    public int AcceptedPercent { get; init; } = 60;

    public int AcceptedWithElixirPercent { get; init; } = 90;
    public double WaitHours { get; init; } = 22;
    public List<BiologistStep> Steps { get; init; } = [];

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static bool TryParse(string text, out BiologistFile file, out string error)
    {
        file = new BiologistFile();
        try
        {
            file = JsonSerializer.Deserialize<BiologistFile>(text, Options) ?? new BiologistFile();
        }
        catch (JsonException e)
        {
            error = e.Message;
            return false;
        }

        return file.Check(out error);
    }

    /// <summary>The hours of the wait after a piece of <paramref name="step"/></summary>
    internal double WaitOf(BiologistStep step) => step.WaitHours ?? WaitHours;

    /// <summary>Every item number the file names</summary>
    internal IEnumerable<uint> Items() =>
        Steps.SelectMany(s => new[] { s.Piece, s.Stone, s.Box }).Append(Elixir).Where(x => x != 0);

    private bool Check(out string error)
    {
        error = "";
        if (Steps.Count == 0) return Fail(out error, "steps: at least one");
        if (Steps.Count > 30) return Fail(out error, "steps: at most 30");
        if (Npc == 0) return Fail(out error, "npc: the NPC of the Biologist");
        if (AcceptedPercent is < 0 or > 100 || AcceptedWithElixirPercent is < 0 or > 100 || AcceptedWithElixirPercent < AcceptedPercent)
            return Fail(out error, "acceptedPercent and acceptedWithElixirPercent: 0 to 100, the second not below the first");
        if (WaitHours is < 0 or > 720) return Fail(out error, "waitHours: 0 to 720");
        var last = 0;
        foreach (var (step, i) in Steps.Select((s, i) => (s, i + 1)))
        {
            if (step.Level is < 1 or > 255 || step.Level < last) return Fail(out error, $"step {i}: a level from 1 to 255, never below the step before");
            last = step.Level;
            if (step.Piece == 0 || step.Count is < 1 or > 200) return Fail(out error, $"step {i}: a piece and a count from 1 to 200");
            if (step.WaitHours is < 0 or > 720) return Fail(out error, $"step {i}: waitHours 0 to 720");
            if (step.DropPercent is < 0 or > 100 || step.StonePercent is < 0 or > 100) return Fail(out error, $"step {i}: drop percents 0 to 100");
            if (step.From.Contains(0) || step.StoneFrom.Contains(0)) return Fail(out error, $"step {i}: monsters are numbers, none 0");
            if (step.Stone == 0 && step.StoneFrom.Count != 0) return Fail(out error, $"step {i}: stoneFrom without a stone");
            if (step.Bonus.Count != 0 && step.Choices.Count != 0) return Fail(out error, $"step {i}: a bonus or choices, not both");
            if (step.Choices.Count == 1 || step.Choices.Count > 8 || step.Choices.Any(c => c.Bonuses.Count == 0))
                return Fail(out error, $"step {i}: choices are two to eight options, each with at least one bonus");
            if (step.Choices.Count != 0 && step.Stone == 0) return Fail(out error, $"step {i}: choices are asked when the stone is handed in, so the step needs a stone");
            if (step.Choices.Any(c => c.Label is { } l && (l.Length > 30 || l.AsSpan().IndexOfAny(";|]") >= 0)))
                return Fail(out error, $"step {i}: a label is at most 30 characters and has none of ; | ]");
            foreach (var bonus in step.Bonus.Concat(step.Choices.SelectMany(c => c.Bonuses)))
            {
                if (!Enum.TryParse<EApplyType>(bonus.Apply, ignoreCase: false, out var type) || !Enum.IsDefined(type) || type is EApplyType.NONE or EApplyType.SKILL ||
                    (byte)type >= ApplyTypes.FirstOwn || bonus.Value is 0 or < -100_000 or > 100_000)
                    return Fail(out error, $"step {i}: '{bonus.Apply}' is not an apply type of the game, or its value is 0 or beyond 100000");
                bonus.Type = type;
            }
        }

        var items = Items().ToList();
        if (items.Count != items.Distinct().Count()) return Fail(out error, "an item number is used twice (a piece, a stone, a box, the elixir)");
        return true;
    }

    private static bool Fail(out string error, string text)
    {
        error = text;
        return false;
    }
}
