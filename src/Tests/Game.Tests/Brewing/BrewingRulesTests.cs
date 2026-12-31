using AwesomeAssertions;
using Pallasite.Game.Brewing;
using Xunit;

namespace Game.Tests;

/// <summary>What brewing decides without a world, and what its file refuses (docs/design/items/potion-brewing.md)</summary>
public sealed class BrewingRulesTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(9, 0)]
    [InlineData(10, 1)]
    [InlineData(29, 1)]
    [InlineData(30, 2)]
    [InlineData(69, 2)]
    [InlineData(70, 3)]
    [InlineData(89, 3)]
    [InlineData(90, 4)]
    [InlineData(99, 4)]
    public void TheStepOfADraw(int roll, int step) => BrewingRules.Step([10, 20, 40, 20, 10], roll).Should().Be(step);

    [Theory]
    [InlineData(25, 29, 1000, 200, 2)] // the second ingredient pays two brews of ten
    [InlineData(25, 200, 250, 200, 2)] // the yang pays two
    [InlineData(25, 200, 1000, 1, 1)]
    [InlineData(0, 200, 1000, 200, 0)]
    public void TheBrewsThatArePaid(int water, int bottles, long yang, int want, int brews)
    {
        var recipe = new BrewRecipe { Yang = 100, Ingredients = [new() { Item = 1, Count = 2 }, new() { Item = 2, Count = 10 }] };

        BrewingRules.Paid(recipe, id => id == 1 ? water : bottles, yang, want).Should().Be(brews);
    }

    private const string Recipe = """ "id": "a", "item": 2, "ingredients": [ { "item": 1 } ] """;

    [Theory]
    [InlineData("{ }", true)]
    [InlineData($$"""{ "recipes": [ { {{Recipe}} } ], "persons": [ { "npc": 5, "recipes": [ "a" ] } ] }""", true)]
    [InlineData($$"""{ "recipes": [ { {{Recipe}} } ], "persons": [ { "npc": 5, "recipes": [ "b" ] } ] }""", false)] // no such recipe
    [InlineData($$"""{ "recipes": [ { {{Recipe}} }, { {{Recipe}} } ] }""", false)] // an id twice
    [InlineData($$"""{ "recipes": [ { {{Recipe}}, "chance": 0 } ] }""", false)]
    [InlineData($$"""{ "recipes": [ { {{Recipe}}, "count": 201 } ] }""", false)]
    [InlineData("""{ "recipes": [ { "id": "a", "item": 2, "ingredients": [ ] } ] }""", false)]
    [InlineData($$"""{ "recipes": [ { {{Recipe}}, "dew": { "apply": 16, "strengths": [ 8 ] } } ] }""", false)] // no shares and seconds
    [InlineData($$"""{ "shares": [ 100 ], "seconds": [ 60 ], "recipes": [ { {{Recipe}}, "dew": { "apply": 16, "strengths": [ 8 ] } } ] }""", true)]
    [InlineData($$"""{ "shares": [ 90 ], "seconds": [ 60 ], "recipes": [ { {{Recipe}}, "dew": { "apply": 16, "strengths": [ 8 ] } } ] }""", false)]
    [InlineData($$"""{ "shares": [ 100 ], "seconds": [ 60 ], "recipes": [ { {{Recipe}}, "dew": { "apply": 1, "strengths": [ 8 ] } } ] }""", false)] // a bonus that cannot be drunk
    [InlineData($$"""{ "recipes": [ { {{Recipe}}, "chanse": 50 } ] }""", false)] // a name that is not known
    [InlineData("""{ "recipes": null }""", false)]
    public void TheFileIsCheckedAtTheStart(string json, bool right)
    {
        BrewingFile.TryParse(json, out _, out var error).Should().Be(right, error);
    }
}
