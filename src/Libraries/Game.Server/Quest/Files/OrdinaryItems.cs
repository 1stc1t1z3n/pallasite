using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.Game.Alchemist;
using Pallasite.Game.Brewing;
using Pallasite.Game.Drops;
using Pallasite.Game.Extensions;
using Pallasite.Game.Jewellery;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Services;

namespace Pallasite.Game.Quest.Files;

/// <summary>The items of a realm that are plainly ordinary: a drop table, a chest, a refine recipe, a brewing recipe, the jewellery ores or the Alchemist names them, or a smith raises them. A quest may not drop one of these (the server binds what a quest drops)</summary>
internal static class OrdinaryItems
{
    /// <summary>From the services of a running server: what is loaded by the time the quests are checked</summary>
    public static HashSet<uint> Of(IServiceProvider services)
    {
        T? Get<T>() where T : class => services.GetService(typeof(T)) as T;
        return Named(Get<IItemManager>(), Get<IDropProvider>() as DropProvider, Get<SpecialItemGroups>(), Get<RefineTables>(), Get<BrewingService>(), Get<JewelleryOres>(), Get<AlchemistService>());
    }

    /// <summary>What the crafts of a running server make, as often as the players like: brewing, the smiths and the Alchemist</summary>
    public static HashSet<uint> MadeIn(IServiceProvider services)
    {
        T? Get<T>() where T : class => services.GetService(typeof(T)) as T;
        return Made(Get<IItemManager>(), Get<RefineTables>(), Get<BrewingService>(), Get<AlchemistService>());
    }

    private static HashSet<uint> Made(IItemManager? items, RefineTables? refine, BrewingService? brewing, AlchemistService? alchemist)
    {
        var made = new HashSet<uint>(brewing?.File.Recipes.Select(r => r.Item) ?? []);
        if (alchemist is not null) made.UnionWith(alchemist.File.NamedItems);
        if (refine is not null && items is ItemManager { Items: { IsDefault: false } table }) made.UnionWith(table.Where(i => Refine.Row(i, refine) is not null).Select(i => i.UpgradeId));
        return made;
    }

    /// <summary>From a data folder, for the check tool that has no server; what the crafts make; the Alchemist's file, whose rule by kind and level is no list; and what the chests give</summary>
    public static async Task<(HashSet<uint> Items, HashSet<uint> Made, AlchemistFile Alchemist, HashSet<uint> InChests)> LoadAsync(IFileProvider files, IItemManager items, CancellationToken token)
    {
        var factory = NullLoggerFactory.Instance;
        var drops = new DropProvider(NullLogger<DropProvider>.Instance, Options.Create(new GameOptions()), items, new ParserService(factory, files), files, new Random());
        await drops.LoadAsync(token);
        var chests = new SpecialItemGroups(NullLogger<SpecialItemGroups>.Instance, files, new ParserService(factory, files), items);
        await chests.LoadAsync(token);
        var refine = new RefineTables(NullLogger<RefineTables>.Instance, files);
        await refine.LoadAsync(token);
        var brewing = new BrewingService(NullLogger<BrewingService>.Instance, files, items);
        await brewing.LoadAsync(token);
        var ores = new JewelleryOres(NullLogger<JewelleryOres>.Instance, files);
        await ores.LoadAsync(token);
        var alchemist = new AlchemistService(NullLogger<AlchemistService>.Instance, files, items);
        await alchemist.LoadAsync(token);
        return (Named(items, drops, chests, refine, brewing, ores, alchemist), Made(items, refine, brewing, alchemist), alchemist.File, [.. chests.NamedItems]);
    }

    /// <summary>The one list of what names an ordinary item: a new craft adds its own here</summary>
    private static HashSet<uint> Named(IItemManager? items, DropProvider? drops, SpecialItemGroups? chests, RefineTables? refine, BrewingService? brewing, JewelleryOres? ores, AlchemistService? alchemist)
    {
        var all = new HashSet<uint>();
        if (drops is not null) all.UnionWith(drops.NamedItems);
        if (chests is not null) all.UnionWith(chests.NamedItems);
        if (refine is not null)
        {
            all.UnionWith(refine.NamedItems);
            // what a smith raises, the blacksmith or the one of a dungeon (who takes the materials of the same recipes). A server and the
            // check tool always have the game's own ItemManager: a feature cannot replace it. Only a test has another, and then no piece is named
            if (items is ItemManager { Items: { IsDefault: false } table }) all.UnionWith(table.Where(i => Refine.Row(i, refine) is not null).Select(i => i.Id));
        }

        if (brewing is not null) all.UnionWith(brewing.File.NamedItems);
        if (ores is not null) all.UnionWith(ores.NamedItems);
        if (alchemist is not null) all.UnionWith(alchemist.File.NamedItems);
        return all;
    }
}
