using System.Text.Json;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.PlayerUtils;

#pragma warning disable CA1002 // plain lists: the file is read once, then only read
namespace Pallasite.Game.Brewing;

/// <summary>So many of one item that one brew takes</summary>
internal sealed class BrewIngredient
{
    public uint Item { get; init; }
    public int Count { get; init; } = 1;
}

/// <summary>A dew: the bonus it gives and how strong each step is. The step of the strength and the step of the time are drawn when it is made</summary>
internal sealed class Dew
{
    /// <summary>The apply's number, as in the item table</summary>
    public int Apply { get; init; }

    public List<int> Strengths { get; init; } = [];
}

internal sealed class BrewRecipe
{
    public string Id { get; init; } = "";

    /// <summary>The level of the brewer; 0: none</summary>
    public int Level { get; init; }

    /// <summary>In percent; a brew that fails takes its ingredients and yang, and ends a go of many</summary>
    public int Chance { get; init; } = 100;

    public int Yang { get; init; }
    public List<BrewIngredient> Ingredients { get; init; } = [];

    /// <summary>What one brew gives, and how many of it</summary>
    public uint Item { get; init; }

    public int Count { get; init; } = 1;
    public Dew? Dew { get; init; }
}

internal sealed class Brewer
{
    public uint Npc { get; init; }

    /// <summary>The level this person asks; 0: none</summary>
    public int Level { get; init; }

    /// <summary>The id of a quest that must be done; empty: none</summary>
    public string Quest { get; init; } = "";

    public List<string> Recipes { get; init; } = [];
}

/// <summary><c>brewing.json</c> of the data folder (docs/design/items/potion-brewing.md). Read once at the start and checked there: a mistake stops the start with its reason</summary>
internal sealed class BrewingFile
{
    /// <summary>The most brews of one go</summary>
    public int Ceiling { get; init; } = 200;

    /// <summary>For the dews: how often each step is drawn, of 100 (the same for the strength and for the time)</summary>
    public List<int> Shares { get; init; } = [];

    /// <summary>For the dews: how long each step of the time lasts, in seconds</summary>
    public List<int> Seconds { get; init; } = [];

    public List<Brewer> Persons { get; init; } = [];
    public List<BrewRecipe> Recipes { get; init; } = [];

    /// <summary>Every item that a recipe takes or gives</summary>
    internal IEnumerable<uint> NamedItems => Recipes.SelectMany(r => r.Ingredients.Select(i => i.Item).Append(r.Item));

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The file as it stands, checked for everything that needs only the file; false and the mistake otherwise</summary>
    public static bool TryParse(string text, out BrewingFile file, out string error)
    {
        file = new BrewingFile();
        try
        {
            file = JsonSerializer.Deserialize<BrewingFile>(text, Options) ?? new BrewingFile();
        }
        catch (JsonException e)
        {
            error = e.Message;
            return false;
        }

        error = file.Fault() ?? "";
        return error.Length == 0;
    }

    private string? Fault()
    {
        if (Persons is null || Recipes is null || Shares is null || Seconds is null || Persons.Exists(p => p?.Recipes is null || p.Quest is null) ||
            Recipes.Exists(r => r?.Id is null || r.Ingredients is null || r.Ingredients.Contains(null!) || r.Dew is { Strengths: null }))
        {
            return "a list or a text is null";
        }

        if (Ceiling is < 1 or > 1000) return "ceiling: 1 to 1000";
        foreach (var recipe in Recipes)
        {
            var at = $"the recipe '{recipe.Id}'";
            if (recipe.Id.Length == 0 || Recipes.Count(r => r.Id == recipe.Id) > 1) return $"{at}: an id, none twice";
            if (recipe.Level is < 0 or > 250) return $"{at}: level 0 to 250";
            if (recipe.Chance is < 1 or > 100) return $"{at}: chance 1 to 100";
            if (recipe.Yang is < 0 or > 1_000_000) return $"{at}: yang 0 to 1000000";
            if (recipe.Ingredients.Count == 0 || recipe.Ingredients.Exists(i => i.Item == 0 || i.Count is < 1 or > 2000) ||
                recipe.Ingredients.DistinctBy(i => i.Item).Count() != recipe.Ingredients.Count)
            {
                return $"{at}: at least one ingredient, each item once, 1 to 2000 of it";
            }

            if (recipe.Item == 0 || recipe.Count < 1 || recipe.Count > Inventory.MaxStack) return $"{at}: an item, 1 to one stack of it";
            if (recipe.Dew is not { } dew) continue;
            if (Shares.Count is < 1 or > 10 || Shares.Exists(x => x < 0) || Shares.Sum() != 100 || Seconds.Count != Shares.Count ||
                Seconds.Exists(x => x is < 1 or > 86400))
            {
                return $"{at}: a dew needs 1 to 10 shares that add up to 100, and as many seconds, 1 to 86400";
            }

            if (dew.Apply is < 1 or > 255 || !ItemEffects.DrinkIsBuilt((EApplyType)dew.Apply)) return $"{at}: the dew's apply {dew.Apply} cannot be drunk";
            if (dew.Strengths.Count != Shares.Count || dew.Strengths.Exists(x => x is < 1 or > 10000))
            {
                return $"{at}: a dew needs as many strengths as there are shares";
            }
        }

        foreach (var person in Persons)
        {
            var at = $"the person {person.Npc}";
            if (person.Npc == 0 || Persons.Count(p => p.Npc == person.Npc) > 1) return $"{at}: a number, none twice";
            if (person.Level is < 0 or > 250) return $"{at}: level 0 to 250";
            if (person.Recipes.Count == 0 || person.Recipes.Exists(id => !Recipes.Exists(r => r.Id == id))) return $"{at}: at least one recipe, each of the file";
        }

        return null;
    }
}

/// <summary>What brewing decides, without a world</summary>
internal static class BrewingRules
{
    /// <summary>The step (from 0) of a draw from 0 to 99</summary>
    public static int Step(IReadOnlyList<int> shares, int roll)
    {
        for (var i = 0; i < shares.Count; i++)
        {
            if (roll < shares[i]) return i;
            roll -= shares[i];
        }

        return shares.Count - 1;
    }

    /// <summary>The brews that what he holds and his yang pay, at most <paramref name="want"/></summary>
    /// <param name="held">how many of an item he may spend</param>
    public static int Paid(BrewRecipe recipe, Func<uint, int> held, long yang, int want)
    {
        foreach (var ingredient in recipe.Ingredients) want = Math.Min(want, held(ingredient.Item) / ingredient.Count);
        if (recipe.Yang > 0) want = (int)Math.Min(want, yang / recipe.Yang);
        return Math.Max(0, want);
    }
}
