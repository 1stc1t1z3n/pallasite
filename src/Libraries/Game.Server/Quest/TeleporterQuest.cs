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
        !d.Closed && (d.OnlyFor == EEmpire.NEUTRAL || d.OnlyFor == player.Empire) &&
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
        if (file.OnlyFor != EEmpire.NEUTRAL && file.OnlyFor != p.Empire)
        {
            Text(Texts.Teleporter.OtherKingdom);
            Done();
            return;
        }

        var offered = file.Destinations.Where(d => Offered(p, d)).ToList();
        if (offered.Count == 0)
        {
            Text(Texts.Teleporter.Nothing);
            Done();
            return;
        }

        // a long list is shown in pages: the client's menu is not known to carry more
        var page = 0;
        byte choice;
        while (true)
        {
            var shown = offered.Skip(page * PageSize).Take(PageSize).ToList();
            var more = offered.Count > PageSize;
            Text(Texts.Teleporter.Hello);
            var options = shown.Select(d => Label(p, d)).ToList();
            if (more) options.Add(Say(Texts.Teleporter.More));
            options.Add(Say(Texts.Teleporter.Close));
            choice = await ChoiceAsync(false, [.. options]);
            if (more && choice == shown.Count)
            {
                page = (page + 1) % ((offered.Count + PageSize - 1) / PageSize);
                continue;
            }

            if (choice < shown.Count) choice = (byte)(page * PageSize + choice);
            else choice = byte.MaxValue; // Close
            break;
        }

        Done(true); // the dialogue ends here: an open one counts as a window and refuses the journey
        if (choice != byte.MaxValue) Go(p, vid, file, offered[choice]);
    }

    /// <summary>Everything is asked again, for the answer took time and comes from the client. On the tick, with no await</summary>
    private static void Go(PlayerEntity p, uint vid, TeleporterFile file, TeleporterDestination d)
    {
        if (p.Map?.GetEntity(vid) is not { } npc || npc.EntityClass != file.Npc || !Near(p, npc))
        {
            p.SendText(Texts.Teleporter.TooFar);
            return;
        }

        if ((file.OnlyFor != EEmpire.NEUTRAL && file.OnlyFor != p.Empire) || !Offered(p, d))
        {
            p.SendText(Texts.Teleporter.OtherKingdom);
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

        var point = d.PointFor(p.Empire);
        if (p.Map.World.GetMapByName(point.Map) is not { } map) return; // checked at the start
        var (x, y) = TeleporterManager.Point(map, point);
        if (p.WhyNotTravel(d.OnlyFor, (byte)d.Lowest, afterFight: true) is { } why)
        {
            if (why.Text is { } text) p.SendText(text, why.Argument);
            return;
        }

        if (price > 0)
        {
            using (p.BeginPaying()) // no portal or other NPC takes him while the price is written; TryTravel is called after it
            {
                p.AddPoint(EPoint.GOLD, -(int)price);
                p.SavePlayerSnapshot(); // queued; the warp waits for the queue
            }
        }

        if (p.TryTravel(x, y, d.OnlyFor, (byte)d.Lowest, afterFight: true) || price == 0) return;
        p.AddPoint(EPoint.GOLD, (int)price); // nothing began: what was taken goes back
        p.SavePlayerSnapshot();
    }
}
