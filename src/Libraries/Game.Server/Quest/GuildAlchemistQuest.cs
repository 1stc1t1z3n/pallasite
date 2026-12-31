using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Lands;
using Pallasite.Game.Mining;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>The dialogues of a guild's alchemist (docs/design/guilds/guild-land.md). The work is in <see cref="LandService"/></summary>
[Quest]
public class GuildAlchemistQuest : Quest
{
    private readonly LandService? _lands;

    public GuildAlchemistQuest(QuestState state, IPlayerEntity player, IServiceProvider services) : base(state, player)
    {
        ArgumentNullException.ThrowIfNull(services);
        _lands = services.GetService(typeof(LandService)) as LandService; // none in a quest manager built without the game
    }

    public override void Init()
    {
        foreach (var npc in _lands?.AlchemistNpcs ?? [])
        {
            RegisterNpcGiveEvent("Alchemist", npc, SmeltAsync,
                (player, item, _) => player is PlayerEntity { Map: { } map } p && map.GetEntity(p.GivingTo) is { } to && _lands!.IsAlchemist(to) &&
                                     _lands.IsOre(item.ItemId));
            RegisterNpcClickEvent("Ore", npc, ChangeAsync,
                player => player is PlayerEntity { Player.GuildId: { } guild } p && _lands!.IsAlchemistOf(p.ClickedVid, guild), label: Texts.Lands.OreButton);
        }
    }

    // the drag smelts nothing: what it is and costs, yes or no, the stone, the result
    private async Task SmeltAsync(IPlayerEntity player, ItemInstance ore, byte count)
    {
        var p = (PlayerEntity)player;
        var (vid, cell) = (p.GivingTo, ore.Position);
        if (ore.Count < MiningRules.OrePerSmelt)
        {
            Text(Texts.Digging.SmeltFew.Format(p.Language, MiningRules.OrePerSmelt));
            Done();
            return;
        }

        if (_lands!.SmeltOffer(p, vid, ore) is not { } offer)
        {
            Done(true);
            return;
        }

        Text(Texts.Lands.AlchemistOffer.Format(p.Language, MiningRules.OrePerSmelt, _lands.ItemName(ore.ItemId),
            _lands.ItemName(offer.Refined)));
        Text(Texts.Lands.AlchemistTerms.Format(p.Language, offer.Chance, offer.Fee));
        if (offer.NeedsStone) Text(Texts.Lands.AlchemistNeedsStone);
        if (await ChoiceAsync(false, Say(Texts.Lands.AlchemistYes), Say(Texts.Lands.AlchemistNo)) != 0)
        {
            Done(true);
            return;
        }

        ItemInstance? stone = null;
        if (offer.NeedsStone)
        {
            Text(Texts.Lands.AlchemistPickStone);
            var place = await SelectItemAsync();
            stone = place is > 0 and <= ushort.MaxValue ? p.Inventory.GetItem((ushort)place) : null;
            if (stone is null || !_lands.IsSpiritStone(p, stone))
            {
                Text(Texts.Lands.AlchemistNoStonePicked);
                Done();
                return;
            }
        }

        Done(true); // before the smelting: an open dialogue counts as busy
        if (await _lands.SmeltAtAsync(p, vid, ore, cell, stone, offer) is not { } worked) return;
        Text(worked ? Say(Texts.Lands.AlchemistSucceeded, _lands.ItemName(offer.Refined)) : Say(Texts.Lands.AlchemistFailed));
        Done();
    }

    // to the owner only: anybody else's click gets no answer
    private async Task ChangeAsync(IPlayerEntity player, uint npcVid)
    {
        if (player is not PlayerEntity p || !await _lands!.OwnsAsync(p, npcVid)) return;
        var ores = _lands.Ores(npcVid);
        if (ores.Count == 0) return;
        Text(Texts.Lands.OreOffer.Format(p.Language, _lands.OreChangeYang));
        var names = ores.Select(x => x.Active ? Say(Texts.Lands.OreActive, _lands.ItemName(x.Ore)) : _lands.ItemName(x.Ore))
            .Append(Say(Texts.Lands.Cancel)).ToArray();
        var choice = await ChoiceAsync(false, names);
        if (choice >= ores.Count)
        {
            Done(true);
            return;
        }

        if (ores[choice].Active)
        {
            Text(Texts.Lands.OreAlready);
            Done();
            return;
        }

        // the yang is much: asked once more
        Text(Texts.Lands.OreAsk.Format(p.Language, _lands.OreChangeYang, _lands.ItemName(ores[choice].Ore)));
        var sure = await ChoiceAsync(false, Say(Texts.Lands.AlchemistYes), Say(Texts.Lands.AlchemistNo));
        Done(true);
        if (sure == 0) await _lands.ChangeOreAsync(p, npcVid, ores[choice].Number);
    }
}
