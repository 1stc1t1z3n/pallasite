using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.Game.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;
using Pallasite.Game.Teleporters;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The NPCs of <c>teleporters/*.json</c>: a click opens the menu of the destinations of this player (a lowest level that is not reached yet is
/// shown with the level it needs), and the answer is checked again before anything is taken: near the NPC, level, kingdom, yang, and every refusal
/// of a journey, a recent fight included. The yang and the warp are one step with no await: the yang is taken and queued, the warp begins,
/// and if it does not the yang is given back. The warp waits for the queue, so a refused write ends the session without the warp, as everywhere
/// else that takes yang.
/// </summary>
[Quest]
internal sealed class TeleporterQuest : Quest
{
    private const int PageSize = 8;

    private readonly TeleporterManager _teleporters;

    public TeleporterQuest(QuestState state, IPlayerEntity player, TeleporterManager teleporters) : base(state, player)
    {
        ArgumentNullException.ThrowIfNull(teleporters);
        _teleporters = teleporters;
    }

    public override void Init()
    {
        foreach (var teleporter in _teleporters.All)
        {
            var file = teleporter;
            RegisterNpcClickEvent(Say(Texts.Teleporter.EventName), file.Npc, (p, vid) => TalkAsync(p, vid, file));
        }
    }

    private static bool Near(PlayerEntity player, IEntity npc) =>
        npc.Map == player.Map && player.DistanceTo(npc) <= PlayerUtils.SashWindow.MAX_DISTANCE;

    /// <summary>What this player is offered here: his kingdom, this map, below the highest level. A level not reached yet is still shown</summary>
    private static bool Offered(PlayerEntity player, TeleporterDestination d) =>
        !d.Closed && player.MayEnter(d.Map) && (d.OnlyFor == EEmpire.NEUTRAL || d.OnlyFor == player.Empire) &&
        player.Map is { } map && d.OfferedOn(map.Name) &&
        (d.MaxLevel is not { } max || player.GetPoint(EPoint.LEVEL) <= max);

    private string Label(PlayerEntity player, TeleporterDestination d)
    {
        var level = (int)player.GetPoint(EPoint.LEVEL);
        var name = d.NameIn(Player.Language);
        if (level < d.Lowest) return Texts.Teleporter.ChoiceLevel.Format(Player.Language, name, d.Lowest);
        var price = d.PriceFor(level);
        return price == 0 ? Say(Texts.Teleporter.ChoiceFree, name) : Texts.Teleporter.Choice.Format(Player.Language, name, price);
    }

    private async Task TalkAsync(IPlayerEntity player, uint vid, TeleporterFile file)
    {
        if (player is not PlayerEntity p || p.Map?.GetEntity(vid) is not { } npc || !Near(p, npc)) return;
        if (p.RefuseInQuiz()) // nobody is taken out of a quiz hall by a person who stands in it
        {
            Done(true);
            return;
        }

        if (file.OnlyFor != EEmpire.NEUTRAL && file.OnlyFor != p.Empire)
        {
            Text(Texts.Teleporter.OtherKingdom);
            Done();
            return;
        }

        // a long list is shown in pages: the client's menu is not known to carry more
        var page = 0;
        var priceChanged = false;
        while (true)
        {
            // built again at each round: a level gained with the menu open changes what is offered and what it costs
            var level = (int)p.GetPoint(EPoint.LEVEL);
            var offered = file.Destinations.Where(d => Offered(p, d)).ToList();
            if (offered.Count == 0)
            {
                Text(Texts.Teleporter.Nothing);
                Done();
                return;
            }

            var pages = (offered.Count + PageSize - 1) / PageSize;
            page = Math.Min(page, pages - 1);
            var shown = offered.Skip(page * PageSize).Take(PageSize).ToList();
            var prices = shown.Select(d => d.PriceFor(level)).ToList(); // as the menu shows them
            if (priceChanged) Text(Texts.Teleporter.PriceChanged);
            priceChanged = false;
            Text(Texts.Teleporter.Hello);
            var options = shown.Select(d => Label(p, d)).ToList();
            if (pages > 1) options.Add(Say(Texts.Teleporter.More));
            options.Add(Say(Texts.Teleporter.Close));
            var choice = await ChoiceAsync(false, [.. options]);
            if (pages > 1 && choice == shown.Count)
            {
                page = (page + 1) % pages;
                continue;
            }

            if (choice >= shown.Count)
            {
                Done(true); // Close
                return;
            }

            // the answer took time: when the price is no longer the one that was shown, nothing is charged and the menu comes again with the new one
            var now = (int)p.GetPoint(EPoint.LEVEL);
            var chosen = shown[choice];
            if (Offered(p, chosen) && now >= chosen.Lowest && chosen.PriceFor(now) != prices[choice])
            {
                priceChanged = true;
                continue;
            }

            Done(true); // the dialogue ends here
            Go(p, vid, file, chosen);
            return;
        }
    }

    /// <summary>Everything is asked again, for the answer took time and comes from the client. On the tick, with no await</summary>
    private static void Go(PlayerEntity p, uint vid, TeleporterFile file, TeleporterDestination d)
    {
        if (p.Map?.GetEntity(vid) is not MonsterEntity npc || npc.EntityClass != file.Npc || !Near(p, npc)) // a player's number is his class
        {
            p.SendText(Texts.Teleporter.TooFar);
            return;
        }

        if ((file.OnlyFor != EEmpire.NEUTRAL && file.OnlyFor != p.Empire) || (d.OnlyFor != EEmpire.NEUTRAL && d.OnlyFor != p.Empire))
        {
            p.SendText(Texts.Teleporter.OtherKingdom);
            return;
        }

        var point = d.PointFor(p.Empire);
        if (p.WhyNotEnter(point.Map) is { } closed) // before the price: the map's own limits
        {
            p.SendText(closed.Text, closed.Argument);
            return;
        }

        if (!Offered(p, d)) // closed at the start, not offered on this map, or above its highest level
        {
            p.SendText(Texts.Teleporter.NotNow);
            return;
        }

        var level = (int)p.GetPoint(EPoint.LEVEL);
        if (level < d.Lowest)
        {
            p.SendText(Texts.Teleporter.NoLevel, d.Lowest);
            return;
        }

        var price = d.PriceFor(level);
        if (p.Player.Gold < price)
        {
            p.SendText(Texts.Teleporter.NoYang, price);
            return;
        }

        if (p.Map.World.GetMapByName(point.Map) is not { } map) return; // checked at the start
        var (x, y) = TeleporterManager.Point(map, point);
        if (p.WhyNotTravel(d.OnlyFor, (byte)d.Lowest, afterFight: true) is { } why)
        {
            if (why.Text is { } text) p.SendText(text, why.Argument);
            return;
        }

        if (price > 0)
        {
            using (MoveScope.Begin(MoveReason.TeleporterPrice)) // the price has its reason in the ledger
            using (p.BeginPaying()) // no portal or other NPC takes him while the price is written; TryTravel is called after it
            {
                p.ChangeYang(-(int)price);
                p.SavePlayerSnapshot(); // queued; the warp waits for the queue
            }
        }

        if (p.TryTravel(x, y, d.OnlyFor, (byte)d.Lowest, afterFight: true) || price == 0) return;
        using var back = MoveScope.Begin(MoveReason.TeleporterPrice); // the refund, with the same reason
        p.ChangeYang((int)price); // nothing began: what was taken goes back
        p.SavePlayerSnapshot();
    }
}
