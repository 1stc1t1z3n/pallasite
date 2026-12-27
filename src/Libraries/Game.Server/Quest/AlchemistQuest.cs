using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Quest;
using Pallasite.API.Game.World;
using Pallasite.Game.Alchemist;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The Alchemist's question (docs/design/alchemist.md): a piece dragged onto him, one page, take it apart or not now. The last option is the one Esc answers, so
/// it changes nothing. The work is in <see cref="AlchemistService"/>. A click on him is not heard here: his shop, if the realm gives him one, opens as before.
/// </summary>
[Quest]
public class AlchemistQuest : Quest
{
    private readonly AlchemistService _alchemist;
    private readonly IItemManager _items;

    public AlchemistQuest(QuestState state, IPlayerEntity player, AlchemistService alchemist, IItemManager items) : base(state, player)
    {
        _alchemist = alchemist;
        _items = items;
    }

    public override void Init()
    {
        ArgumentNullException.ThrowIfNull(_alchemist);
        foreach (var npc in _alchemist.File.Npcs) RegisterNpcGiveEvent("Alchemist", npc, (_, piece, _) => GivenAsync(npc, piece));
    }

    private async Task GivenAsync(uint npc, ItemInstance piece)
    {
        if (Player is not PlayerEntity { Map: { } map } p || !_alchemist.MayTake(p, piece)) return;
        var proto = _items.GetItem(piece.ItemId)!;
        var asked = AskedPiece.Of(piece);
        Text(Say(Texts.Dismantle.Ask, proto.TranslatedName.Length > 0 ? proto.TranslatedName : proto.Name));
        Text(Texts.Dismantle.Ask2);
        if (MetinStones.TakesStones(proto) && piece.Sockets.Any(s => s > 2 && s != MetinStones.BROKEN_STONE)) Text(Texts.Dismantle.Stones); // 1 and 2 are open sockets
        var choice = await ChoiceAsync(false, Say(Texts.Dismantle.Yes), Say(Texts.Dismantle.No));
        Done(true);
        if (choice == 0) await _alchemist.DismantleAsync(p, npc, map, asked);
    }
}
