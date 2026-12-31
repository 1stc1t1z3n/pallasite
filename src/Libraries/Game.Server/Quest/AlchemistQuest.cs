using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Quest;
using Pallasite.API.Game.World;
using Pallasite.Game.Alchemist;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The Alchemist's questions (docs/design/items/alchemist.md): a crystal on a click, and (docs/design/items/alchemist.md): a piece dragged onto him, one page, take it apart or not now. The last option is the one Esc answers, so
/// it changes nothing. The work is in <see cref="AlchemistService"/>. A click is heard only when the file has a crystal; his shop, if the realm gives him
/// one, is then a line of the same menu.
/// </summary>
[Quest("alchemist")]
public class AlchemistQuest : Quest
{
    private readonly AlchemistService _alchemist;
    private readonly IItemManager _items;

    public AlchemistQuest(QuestState state, IPlayerEntity player, AlchemistService alchemist, IItemManager items) : base(state, player)
    {
        _alchemist = alchemist;
        _items = items;
    }

    /// <summary>Set at the first crystal a character tries to make, and kept: that one always works</summary>
    internal const string TriedFlag = "tried";

    public override void Init()
    {
        ArgumentNullException.ThrowIfNull(_alchemist);
        foreach (var npc in _alchemist.File.Npcs)
        {
            RegisterNpcGiveEvent("Alchemist", npc, (_, piece, _) => GivenAsync(npc, piece));
            if (_alchemist.File.Crystal is not null) RegisterNpcClickEvent("Alchemist", npc, (_, _) => TalkAsync(npc), label: Texts.Crystal.Label);
        }
    }

    private async Task TalkAsync(uint npc)
    {
        if (Player is not PlayerEntity { Map: { } map } p || _alchemist.File.Crystal is not { } crystal) return;
        Text(Texts.Crystal.Offer.Format(Player.Language, crystal.Fragments, crystal.Yang));
        var tried = State.GetFlag(TriedFlag) != 0;
        Text(Say(tried ? Texts.Crystal.MayFail : Texts.Crystal.FirstSure));
        var choice = await ChoiceAsync(false, Say(Texts.Crystal.Yes), Say(Texts.Dismantle.No));
        Done(true);
        if (choice != 0) return;
        tried = State.GetFlag(TriedFlag) != 0;
        await _alchemist.MakeCrystalAsync(p, npc, map, tried, () => State.SetFlag(TriedFlag, 1), () => State.SetFlag(TriedFlag, tried ? 1 : 0));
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
