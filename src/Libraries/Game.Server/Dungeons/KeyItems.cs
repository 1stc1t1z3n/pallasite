using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest.Files;

namespace Pallasite.Game.Dungeons;

/// <summary>
/// The item numbers the realm already gives, asks for or uses up: none of them may be a key of a dungeon (docs/design/dungeon-pieces.md, P2), or a
/// key would count as that item and the item would pass for a key
/// </summary>
internal static class KeyItems
{
    public static HashSet<uint> Taken(IServiceProvider services)
    {
        T? Get<T>() where T : class => services.GetService(typeof(T)) as T;

        var all = OrdinaryItems.Of(services); // drop tables, chests, refine materials
        if (Get<INpcShopProvider>() is { } shops) all.UnionWith(shops.Shops.SelectMany(s => s.Items).Select(i => i.Item));
        if (Get<DungeonManager>() is { } dungeons) all.UnionWith(dungeons.PrizeItems);
        if (Get<IQuestManager>() is Quest.QuestManager quests) all.UnionWith(quests.FileItems);
        if (Get<Biologist.BiologistService>() is { } biologist) all.UnionWith(biologist.File.Items());
        if (Get<Fishing.FishingService>() is { } fishing) all.UnionWith(fishing.File.Items());
        if (Get<Mining.MiningService>() is { } mining) all.UnionWith(mining.File.Items());
        if (Get<IOptions<GameOptions>>()?.Value is { } options)
        {
            all.UnionWith(options.Special.InUse.SelectMany(k => k.Items));
            all.UnionWith(options.NewCharacter.Items.Values.SelectMany(l => l).Select(i => i.Vnum));
            all.Add(ChatTags.Prism);
            all.UnionWith([options.PrivateShops.RequiredItem, options.Horse.NameItem, options.Horse.MedalItem, options.Horse.ManualItem]);
            foreach (byte level in (byte[])[1, 11, 21]) all.UnionWith([HorseRules.FoodOf(level), HorseRules.HerbOf(level), HorseRules.SealOf(level)]);
        }

        return all;
    }
}
