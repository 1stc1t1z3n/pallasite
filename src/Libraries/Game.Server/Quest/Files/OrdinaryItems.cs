using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.Game.Drops;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Services;

namespace Pallasite.Game.Quest.Files;

/// <summary>The items of a realm that are plainly ordinary: a drop table, a chest or a refine recipe names them. A quest may not drop one of these (the server binds what a quest drops)</summary>
internal static class OrdinaryItems
{
    /// <summary>From the services of a running server: what is loaded by the time the quests are checked</summary>
    public static HashSet<uint> Of(IServiceProvider services)
    {
        var all = new HashSet<uint>();
        if (services.GetService(typeof(IDropProvider)) is DropProvider drops) all.UnionWith(drops.NamedItems);
        if (services.GetService(typeof(SpecialItemGroups)) is SpecialItemGroups chests) all.UnionWith(chests.NamedItems);
        if (services.GetService(typeof(RefineTables)) is RefineTables refine) all.UnionWith(refine.NamedItems);
        return all;
    }

    /// <summary>From a data folder, for the check tool that has no server</summary>
    public static async Task<HashSet<uint>> LoadAsync(IFileProvider files, IItemManager items, CancellationToken token)
    {
        var all = new HashSet<uint>();
        var factory = NullLoggerFactory.Instance;
        var drops = new DropProvider(NullLogger<DropProvider>.Instance, Options.Create(new GameOptions()), items, new ParserService(factory, files), files, new Random());
        await drops.LoadAsync(token);
        all.UnionWith(drops.NamedItems);
        var chests = new SpecialItemGroups(NullLogger<SpecialItemGroups>.Instance, files, new ParserService(factory, files), items);
        await chests.LoadAsync(token);
        all.UnionWith(chests.NamedItems);
        var refine = new RefineTables(NullLogger<RefineTables>.Instance, files);
        await refine.LoadAsync(token);
        all.UnionWith(refine.NamedItems);
        return all;
    }
}
