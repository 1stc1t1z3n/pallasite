using Pallasite.API;
using Pallasite.API.Game.Types.Quest;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Brewing;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The brewer's talk (docs/design/items/potion-brewing.md): a list of his recipes, what one asks, and one, ten or all. The last option of every
/// page is the one Esc answers and changes nothing. The work is in <see cref="BrewingService"/>.
/// </summary>
[Quest("brewing")]
public class BrewingQuest : Quest
{
    private const int PageSize = 6; // ponytail: as the teleporter's pages: the client's menu is not known to carry more
    private readonly BrewingService _brewing;
    private readonly IItemManager _items;

    public BrewingQuest(QuestState state, IPlayerEntity player, BrewingService brewing, IItemManager items) : base(state, player)
    {
        _brewing = brewing;
        _items = items;
    }

    public override void Init()
    {
        ArgumentNullException.ThrowIfNull(_brewing);
        foreach (var person in _brewing.File.Persons)
        {
            RegisterNpcGiveEvent("Brewing", person.Npc, (_, _, _) => TalkAsync(person)); // any item dragged onto the person opens the talk; it stays his
            RegisterNpcClickEvent("Brewing", person.Npc, (_, _) => TalkAsync(person), label: Texts.Brewing.Label);
        }
    }

    private string Name(uint item)
    {
        var proto = _items.GetItem(item)!;
        return proto.TranslatedName.Length > 0 ? proto.TranslatedName : proto.Name;
    }

    private async Task TalkAsync(Brewer person)
    {
        if (Player is not PlayerEntity { Map: { } map } p || !BrewingService.MayBrew(p, person)) return;
        var recipes = person.Recipes.Select(id => _brewing.File.Recipes.Find(r => r.Id == id)!).ToList();
        var pages = (recipes.Count + PageSize - 1) / PageSize;
        var page = 0;
        BrewRecipe recipe;
        while (true)
        {
            var shown = recipes.Skip(page * PageSize).Take(PageSize).ToList();
            Text(Say(Texts.Brewing.Hello));
            var options = shown.Select(r => Name(r.Item)).ToList();
            if (pages > 1) options.Add(Say(Texts.Brewing.More));
            options.Add(Say(Texts.Dismantle.No));
            var choice = await ChoiceAsync(false, [.. options]);
            if (pages > 1 && choice == shown.Count)
            {
                page = (page + 1) % pages;
                continue;
            }

            if (choice >= shown.Count)
            {
                Done(true);
                return;
            }

            recipe = shown[choice];
            break;
        }

        foreach (var ingredient in recipe.Ingredients) Text(Texts.Brewing.Needs.Format(Player.Language, ingredient.Count, Name(ingredient.Item)));
        if (recipe.Yang > 0) Text(Texts.Brewing.NeedsYang.Format(Player.Language, recipe.Yang));
        if (recipe.Chance < 100) Text(Say(Texts.Brewing.MayFail));
        var how = await ChoiceAsync(false, Say(Texts.Brewing.One), Say(Texts.Brewing.Ten), Say(Texts.Brewing.All), Say(Texts.Dismantle.No));
        Done(true);
        if (how is >= 0 and <= 2) await _brewing.BrewAsync(p, person, map, recipe, how == 0 ? 1 : how == 1 ? 10 : int.MaxValue);
    }
}
