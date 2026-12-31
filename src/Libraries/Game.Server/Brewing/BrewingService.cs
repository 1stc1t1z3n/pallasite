using System.Security.Cryptography;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game.Alchemist;
using Pallasite.API.Extensions;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Brewing;

/// <summary>
/// Herbs into drinks (docs/design/items/potion-brewing.md): the file, the checks and the write. The talk is in <see cref="Quest.BrewingQuest"/>. All on
/// the tick; the client only names a choice of a menu.
/// </summary>
public sealed class BrewingService(ILogger<BrewingService> logger, IFileProvider files, IItemManager items) : ILoadable
{
    internal BrewingFile File { get; private set; } = new();

    private HashSet<uint> _drinks = [];

    /// <summary>For tests: the file that was read, instead of the data folder</summary>
    internal void Set(BrewingFile file)
    {
        File = file;
        _drinks = [.. file.Recipes.Select(r => r.Item)];
    }

    /// <summary>For tests: the draw (min, max exclusive), instead of the secure one</summary>
    internal Func<int, int, int>? Roller { get; set; }

    public async Task LoadAsync(CancellationToken token = default)
    {
        var info = files.GetFileInfo("brewing.json");
        if (!info.Exists) return;
        string text;
        try
        {
            await using var stream = info.CreateReadStream();
            using var reader = new StreamReader(stream);
            text = await reader.ReadToEndAsync(token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FatalLoadException($"brewing.json: the file cannot be read: {e.Message}");
        }

        if (!BrewingFile.TryParse(text, out var file, out var error)) throw new FatalLoadException($"brewing.json: {error}");
        Set(file);
        logger.LogInformation("Brewing: {Persons} persons, {Recipes} recipes", file.Persons.Count, file.Recipes.Count);
    }

    /// <summary>What only the loaded server can say: the persons and the items are in the tables</summary>
    internal void Validate(IMonsterManager monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        foreach (var person in File.Persons)
        {
            if (monsters.GetMonster(person.Npc) is null) throw new FatalLoadException($"brewing.json: the NPC {person.Npc} is not a monster of the table");
        }

        foreach (var recipe in File.Recipes)
        {
            if (recipe.Dew is not null && items.GetItem(recipe.Item) is { } dew &&
                (!dew.IsType(EItemType.BLEND) || (dew.Flags & Inventory.StackableFlag) == 0))
            {
                throw new FatalLoadException($"brewing.json: the recipe '{recipe.Id}': {recipe.Item} is not an item of the type BLEND that stacks");
            }

            // what is drunk has a bonus that can be drunk: a juice's or water's is in the item table, a dew's in its recipe
            if (items.GetItem(recipe.Item) is { } drink &&
                ((drink.IsType(EItemType.BLEND) && recipe.Dew is null) ||
                 (drink.IsType(EItemType.USE) && drink.Subtype == ItemUseHandler.USE_ABILITY_UP &&
                  (!ItemEffects.DrinkIsBuilt((EApplyType)drink.Values[0]) || drink.Values[1] <= 0 || drink.Values[2] <= 0))))
            {
                throw new FatalLoadException($"brewing.json: the recipe '{recipe.Id}': {recipe.Item} has no bonus that can be drunk (a BLEND item needs a dew)");
            }

            foreach (var id in recipe.Ingredients.Select(i => i.Item).Append(recipe.Item))
            {
                if (items.GetItem(id) is null) throw new FatalLoadException($"brewing.json: the recipe '{recipe.Id}': {id} is not an item of the table");
            }
        }
    }

    /// <summary>His hands free and what the person and the recipe ask; false and a line to him otherwise</summary>
    internal static bool MayBrew(PlayerEntity p, Brewer person, BrewRecipe? recipe = null)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(person);
        // Activity.Sort: "his own bag, nobody else in it", as the Alchemist
        if (p.WhyNot(Activity.Sort) is { } why)
        {
            if (why.Text is { } text) p.SendText(text);
            return false;
        }

        var level = Math.Max(person.Level, recipe?.Level ?? 0);
        if (p.GetPoint(EPoint.LEVEL) < level)
        {
            p.SendText(Texts.Brewing.TooLow, level);
            return false;
        }

        if (person.Quest.Length > 0 && !p.Quests.Values.OfType<Quest.Quest>().Any(q => q.State.QuestId == person.Quest && q.State.Name == "done"))
        {
            p.SendText(Texts.Brewing.NotYet);
            return false;
        }

        return true;
    }

    /// <summary>
    /// He asked for <paramref name="want"/> brews: everything is looked at again, the number comes down to what the ingredients, the yang and the
    /// room allow, then one draw for each, and in one write unit the ingredients and the yang go and what was made comes. A refusal costs nothing
    /// and draws nothing
    /// </summary>
    internal async Task BrewAsync(PlayerEntity p, Brewer person, IMap map, BrewRecipe recipe, int want)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(person);
        ArgumentNullException.ThrowIfNull(recipe);
        var near = ReferenceEquals(p.Map, map) && p.NearbyEntities.Any(e => e is MonsterEntity && e.EntityClass == person.Npc &&
                                                                           ReferenceEquals(e.Map, map) && p.DistanceTo(e) <= ItemGiveHandler.GIVE_MAX_DISTANCE);
        if (!near)
        {
            p.SendText(Texts.Digging.Busy);
            return;
        }

        if (!MayBrew(p, person, recipe)) return;

        var brews = BrewingRules.Paid(recipe, id => p.Spendable(id).Sum(i => (int)i.Count), p.Player.Gold, Math.Min(want, File.Ceiling));
        if (brews == 0)
        {
            p.SendText(Texts.Brewing.NotEnough);
            return;
        }

        // room for the most that may come, asked before the draws: a full bag costs nothing and draws nothing again
        // a bound drink does not join an unbound pile: with a bound ingredient at hand, both kinds must fit
        var mayBeBound = recipe.Ingredients.Any(i => p.Spendable(i.Item).Any(s => s.Bound));
        // by halves: what fits for so many fits for fewer
        var fit = 0;
        while (fit < brews)
        {
            var half = (fit + brews + 1) / 2;
            if (p.HasRoomFor(Most(recipe, half, false)) && (!mayBeBound || p.HasRoomFor(Most(recipe, half, true)))) fit = half;
            else brews = half - 1;
        }

        if (brews == 0)
        {
            p.SendText(Texts.Brewing.NoRoom);
            return;
        }

        // the draws, one brew after the other; a failure ends the go, and only what was tried is paid
        var right = 0;
        var tried = 0;
        var made = new Dictionary<(int Strength, int Seconds), int>();
        while (tried < brews)
        {
            tried++;
            if (recipe.Chance < 100 && Roll() >= recipe.Chance) break;
            right++;
            var drawn = recipe.Dew is { } dew
                ? (dew.Strengths[BrewingRules.Step(File.Shares, Roll())], File.Seconds[BrewingRules.Step(File.Shares, Roll())]) // one pair for all of this brew
                : default;
            made[drawn] = made.GetValueOrDefault(drawn) + recipe.Count;
        }

        // a bound ingredient makes what comes of it bound
        var bound = false;
        var spend = new List<(ItemInstance Stack, byte Count)>();
        foreach (var ingredient in recipe.Ingredients)
        {
            var left = ingredient.Count * tried;
            foreach (var stack in p.Spendable(ingredient.Item))
            {
                if (left == 0) break;
                var take = (byte)Math.Min(left, stack.Count);
                spend.Add((stack, take));
                bound |= stack.Bound;
                left -= take;
            }
        }

        var stacks = new List<ItemInstance>();
        foreach (var (drawn, count) in made)
        {
            foreach (var stack in Stacks(recipe.Item, count, bound))
            {
                if (recipe.Dew is { } dew) (stack.Sockets[0], stack.Sockets[1], stack.Sockets[2]) = (dew.Apply, drawn.Strength, drawn.Seconds);
                stacks.Add(stack);
            }
        }

        PlayerEntity.Granted granted;
        using (var move = MoveScope.BeginWithLines(MoveReason.Brewed))
        {
            try
            {
                granted = await p.ExchangeStacksAsync(spend, (uint)(recipe.Yang * (long)tried), stacks);
            }
            catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
            {
                p.SendText(Texts.Digging.NotSaved);
                throw;
            }
        }

        if (p.LeftTheGame) return;

        if (!granted.Done) p.SendText(Texts.Digging.Busy);
        else if (right == 0) p.SendText(Texts.Brewing.Failed);
        else p.SendText(Texts.Brewing.Made, right, tried);
    }

    private int Roll() => Roller?.Invoke(0, 100) ?? RandomNumberGenerator.GetInt32(0, 100);

    /// <summary>The most room a go of so many brews can take. Each brew of a dew may differ from the others, so each counts as a place of its own</summary>
    // ponytail: more places asked than the dews may need (equal ones stack); "all" comes down to the free cells
    private List<ItemInstance> Most(BrewRecipe recipe, int brews, bool bound)
    {
        if (recipe.Dew is null) return Stacks(recipe.Item, recipe.Count * brews, bound);
        var places = new List<ItemInstance>();
        for (var i = 0; i < brews; i++)
        {
            foreach (var stack in Stacks(recipe.Item, recipe.Count, bound))
            {
                stack.Sockets[1] = i + 1; // never written: it only keeps the places apart
                places.Add(stack);
            }
        }

        return places;
    }

    /// <summary>So many of an item as stacks of the bag: full ones and the rest, or one by one for what does not stack</summary>
    private List<ItemInstance> Stacks(uint id, int count, bool bound)
    {
        var proto = items.GetItem(id)!;
        var most = Inventory.MostInOnePlace(proto.Flags);
        var stacks = new List<ItemInstance>();
        for (var left = count; left > 0; left -= most)
        {
            var stack = items.CreateItem(proto, (byte)Math.Min(left, most));
            stack.Bound = bound;
            stacks.Add(stack);
        }

        return stacks;
    }

    /// <summary>A juice, a water or a dew: what a recipe of the realm makes</summary>
    internal bool IsDrink(ItemData proto) => _drinks.Contains(proto.Id) && (proto.IsType(EItemType.BLEND) || (proto.IsType(EItemType.USE) &&
        proto.Subtype is ItemUseHandler.USE_ABILITY_UP or Potions.USE_POTION or Potions.USE_POTION_NODELAY));

    /// <summary>Whether he has the level the item table asks for this drink; a line to him otherwise</summary>
    internal static bool OldEnough(PlayerEntity p, ItemData proto)
    {
        var level = AlchemistRules.LevelOf(proto);
        if (p.GetPoint(EPoint.LEVEL) >= level) return true;
        p.SendText(Texts.Brewing.TooLowToDrink, level);
        return false;
    }

    /// <summary>
    /// The rule of the drinks that last, all of it here: one per bonus at a time, and the same bonus while it works is refused and not used up
    /// (so a dew and its water exclude each other). The affect is the client's blend affect, kept at a death and stopped while away; the
    /// ordinary potions have affects of their own and work beside it. A dew carries bonus, strength and seconds in its three fields, a juice or a
    /// water takes them from the item table
    /// </summary>
    internal async Task DrinkLastingAsync(PlayerEntity p, ItemInstance item, ItemData proto)
    {
        if (p.Dead) return;
        var (apply, value, seconds) = proto.IsType(EItemType.BLEND)
            ? ((EApplyType)item.Sockets[0], item.Sockets[1], item.Sockets[2])
            : ((EApplyType)proto.Values[0], proto.Values[2], proto.Values[1]);
        // a dew carries only what a recipe of its number can draw; its fields are not taken on trust
        var drawable = !proto.IsType(EItemType.BLEND) || (File.Seconds.Contains(seconds) && File.Recipes.Exists(r =>
            r.Item == proto.Id && r.Dew is { } dew && dew.Apply == (int)apply && dew.Strengths.Contains(value)));
        if (!drawable || !ItemEffects.DrinkIsBuilt(apply) || value <= 0 || seconds <= 0)
        {
            p.SendText(Texts.Items.NoEffectYet);
            return;
        }

        const uint affect = AlchemistService.CrystalAffect;
        if (p.HasAffect(affect, apply))
        {
            p.SendText(Texts.Items.EffectAlreadyActive);
            return;
        }

        await p.UseForAffectAsync(item, [.. p.AffectsToSave(), new AffectData(affect, (byte)apply, value, 0, seconds, 0)],
            () => p.AddAffect(affect, apply, value, 0, seconds, 0));
    }
}
