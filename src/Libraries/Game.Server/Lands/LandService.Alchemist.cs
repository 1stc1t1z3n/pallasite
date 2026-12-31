using System.Globalization;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Mining;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.Persistence.Entities.Guilds;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Lands;

// The guild's alchemist (docs/design/guilds/guild-land.md): a building of the kind alchemist with its NPC, who stands as the smiths do. His ore is
// the one of mining.json whose smelter is that NPC; the smelting is the town's, at the guild's fee
internal sealed partial class LandService
{
    private MiningService Mining => services.GetRequiredService<MiningService>();

    /// <summary>What an alchemist asks for one smelting</summary>
    internal readonly record struct Smelting(uint Refined, int Chance, uint Fee, bool NeedsStone);

    private void ValidateAlchemists()
    {
        foreach (var building in _catalogue.Values.Where(x => x.Kind == BuildingFile.AlchemistKind))
        {
            if (Mining.File.Ores.All(x => x.Smelter != building.Npc))
                throw new FatalLoadException($"{BuildingsName}: building {building.Number}: the alchemist's npc {building.Npc} is the smelter of no ore of mining.json");
        }
    }

    private (uint Row, Standing Alchemist)? Furnace(Func<Standing, bool> which)
    {
        foreach (var (row, standing) in _smiths)
        {
            if (standing.Kind == BuildingFile.AlchemistKind && which(standing)) return (row, standing);
        }

        return null;
    }

    /// <summary>This NPC is the alchemist of a guild, on its plot</summary>
    internal bool IsAlchemist(IEntity npc) => Furnace(x => ReferenceEquals(x.Npc, npc)) is not null;

    /// <summary>The numbers of the alchemists' NPCs in the file</summary>
    internal IEnumerable<uint> AlchemistNpcs => _catalogue.Values.Where(x => x.Kind == BuildingFile.AlchemistKind).Select(x => x.Npc);

    /// <summary>This vid is the alchemist of this guild</summary>
    internal bool IsAlchemistOf(uint vid, uint guild) => Furnace(x => x.Npc.Vid == vid && x.Guild == guild) is not null;

    /// <summary>The alchemist with this vid, if the player stands by him</summary>
    private (uint Row, Standing Alchemist)? Near(PlayerEntity player, uint vid) =>
        Furnace(x => x.Npc.Vid == vid) is { } found && ReferenceEquals(player.Map, found.Alchemist.Npc.Map) &&
        player.DistanceTo(found.Alchemist.Npc) <= ItemGiveHandler.GIVE_MAX_DISTANCE ? found : null;

    /// <summary>What he asks of this player for this ore; null when he is not there or it is no ore</summary>
    internal Smelting? SmeltOffer(PlayerEntity player, uint vid, ItemInstance ore)
    {
        if (Near(player, vid) is not var (_, alchemist) || Mining.File.OreOf(ore.ItemId) is not { } kind) return null;
        var member = player.Player.GuildId == alchemist.Guild;
        return new Smelting(kind.Refined, Mining.File.SmeltChance(kind.Smelter == alchemist.Npc.EntityClass),
            GuildSmith.Fee(kind.Price, member, Abroad(player, alchemist.Plot)), Mining.NeedsStone(kind));
    }

    /// <summary>It is an ore of mining.json: what an alchemist is given to smelt</summary>
    internal bool IsOre(uint item) => Mining.File.OreOf(item) is not null;

    /// <summary>
    /// The smelting the player said yes to: everything is read again, and at another fee or chance than he was told nothing happens. Returns
    /// as <see cref="MiningService.SmeltAsync"/>. On the tick
    /// </summary>
    /// <param name="cell">where the ore was when it was dragged: moved since, nothing is taken</param>
    internal async Task<bool?> SmeltAtAsync(PlayerEntity player, uint vid, ItemInstance ore, uint cell, ItemInstance? stone, Smelting told)
    {
        if (SmeltOffer(player, vid, ore) is not { } offer || Near(player, vid) is not var (_, alchemist))
        {
            player.SendText(Texts.Lands.AlchemistGone);
            return null;
        }

        if (player.WhyNot(Activity.Sort) is { } why)
        {
            player.SendText(why.Text ?? Texts.Digging.Busy);
            return null;
        }

        if (ore.Position != cell)
        {
            player.SendText(Texts.Lands.AlchemistOreMoved);
            return null;
        }

        if ((offer.Fee, offer.Chance) != (told.Fee, told.Chance))
        {
            player.SendText(Texts.Lands.AlchemistAgain);
            return null;
        }

        // a member's fee leaves the game whole; of a stranger's, the guild gets a tenth
        var share = player.Player.GuildId == alchemist.Guild ? 0 : GuildSmith.ShareOf(offer.Fee);
        var money = share == 0 ? null : new GuildMoney(Guid.NewGuid(), alchemist.Guild, share,
            services.GetRequiredService<IOptions<GameOptions>>().Value.Guild.MaxMoney, UtcNow, Share: true);
        return await Mining.SmeltAsync(player, alchemist.Npc.EntityClass, ore, (offer.Fee, money, stone));
    }

    internal bool IsSpiritStone(PlayerEntity player, ItemInstance item) => Mining.IsStone(player, item);

    /// <summary>The name of an item in a dialogue (and in a choice of it, which cannot have the marks of the script)</summary>
    internal string ItemName(uint item)
    {
        var proto = services.GetRequiredService<IItemManager>().GetItem(item);
        var name = proto is null ? item.ToString(CultureInfo.InvariantCulture) : proto.TranslatedName is { Length: > 0 } translated ? translated : proto.Name;
        return name.Replace(";", "", StringComparison.Ordinal).Replace("|", "", StringComparison.Ordinal).Replace("]", "", StringComparison.Ordinal);
    }

    internal uint OreChangeYang => services.GetRequiredService<IOptions<GameOptions>>().Value.GuildLand.AlchemistChangeYang;

    /// <summary>The player stands by the alchemist of his own guild and owns it: who the change of ore is offered to</summary>
    internal async Task<bool> OwnsAsync(PlayerEntity player, uint vid)
    {
        if (Near(player, vid) is not var (_, alchemist) || player.Player.GuildId != alchemist.Guild) return false;
        var (guild, playerId) = (alchemist.Guild, player.Player.Id);
        using var scope = scopes.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<GameDbContext>().Guilds.AsNoTracking()
            .AnyAsync(x => x.Id == guild && x.OwnerId == playerId);
    }

    /// <summary>Every alchemist of the file with the ore of each, and whether it is this one's</summary>
    internal IReadOnlyList<(uint Number, uint Ore, bool Active)> Ores(uint vid)
    {
        if (Furnace(x => x.Npc.Vid == vid) is not var (_, alchemist)) return [];
        return _catalogue.Values.Where(x => x.Kind == BuildingFile.AlchemistKind).OrderBy(x => x.Number)
            .Select(x => (x.Number, Mining.File.Ores.First(o => o.Smelter == x.Npc).Ore, x.Number == alchemist.Number)).ToList();
    }

    /// <summary>
    /// The owner changes the ore of his alchemist: checked and the yang held on the tick, the number of the row and the charge written as one
    /// unit, which holds only while the row has the number read here, the plot is the guild's and he owns it
    /// </summary>
    internal async Task ChangeOreAsync(PlayerEntity player, uint vid, uint number)
    {
        if (Near(player, vid) is not var (row, alchemist) || !_catalogue.TryGetValue(number, out var other) || other.Kind != BuildingFile.AlchemistKind ||
            alchemist.Number == number)
        {
            player.SendText(Texts.Lands.OreNotChanged);
            return;
        }

        var leads = await OwnsAsync(player, vid);

        // things may have changed during the read; no wait from here to the charge
        var price = (int)OreChangeYang;
        var account = player.Connection.AccountId;
        Pallasite.API.Text? refusal = null;
        if (!leads) refusal = Texts.Lands.NotLeader;
        else if (player.WhyNot(Activity.Sort) is { } why) refusal = why.Text ?? Texts.Lands.OreNotChanged;
        else if (Near(player, vid) is not var (still, _) || still != row || !_rows.TryGetValue(row, out var standing) || standing.Number != alchemist.Number ||
                 player.WriteBehind is null || account is null) refusal = Texts.Lands.OreNotChanged;
        else if (player.Player.Gold < price) refusal = Texts.Lands.NotEnoughYang;
        if (refusal is not null)
        {
            player.SendText(refusal);
            return;
        }

        bool committing = false, unknown = false;
        player.BeginYang(); // no snapshot of the player is written on its own until the outcome is known, and no second change starts
        try
        {
            using var move = MoveScope.Begin(MoveReason.GuildLand);
            using var unit = player.BeginCommitUnit();
            using (player.AssemblingYang()) player.AddPoint(EPoint.GOLD, -price);
            player.WriteBehind!.ChangeGuildBuilding(player.Player.Id, new GuildBuildingChange(alchemist.Guild, alchemist.Plot, row,
                alchemist.Number, number, (uint)RandomNumberGenerator.GetInt32(1, int.MaxValue)), player.Session);
            committing = true;
            await unit.CommitAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // a conflict refuses the whole unit: nothing was charged
            if (e is StorageConflictException || player.KnownNotWritten(e, committing, "change of an alchemist's ore"))
            {
                Market.MarketService.GiveBack(player, account!.Value, price);
                player.SendPoints();
                await RefreshAsync();
                player.SendText(Texts.Lands.OreNotChanged);
                if (e is not StorageConflictException) logger.LogWarning(e, "An ore changed by {Name} was not written", player.Name);
            }
            else
            {
                unknown = true;
                await RefreshAsync();
            }

            return;
        }
        finally
        {
            player.EndYang(unknown);
        }

        player.SendPoints();
        player.SendText(Texts.Lands.OreChanged);
        await RefreshAsync();
        if (sync is not null) await sync.AnnounceChangedAsync(alchemist.Guild, 0); // the process of the map, when it is another
    }
}
