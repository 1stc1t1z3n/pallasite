using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Lands;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>The Land Agent of a free plot offers it (docs/design/guilds/guild-land.md). The work is in <see cref="LandService"/></summary>
[Quest]
public class LandAgentQuest : Quest
{
    private readonly LandService? _lands;

    public LandAgentQuest(QuestState state, IPlayerEntity player, IServiceProvider services) : base(state, player)
    {
        ArgumentNullException.ThrowIfNull(services);
        _lands = services.GetService(typeof(LandService)) as LandService; // none in a quest manager built without the game
    }

    public override void Init()
    {
        if (_lands is { AgentNpc: not 0 }) RegisterNpcClickEvent("Land", _lands.AgentNpc, TalkAsync, label: Texts.Lands.AgentButton);
    }

    private async Task TalkAsync(IPlayerEntity player, uint npcVid)
    {
        if (player is not PlayerEntity p || _lands?.PlotOfAgent(npcVid) is not { } plot) return;
        foreach (var line in Texts.Lands.Offer.Format(p.Language, plot.Price, plot.GuildLevel).Split('\n')) Text(line);
        var choice = await ChoiceAsync(false, Texts.Lands.Buy.Format(p.Language), Texts.Lands.Cancel.Format(p.Language));
        Done(true); // before the purchase: an open dialogue counts as busy
        if (choice == 0) await _lands!.BuyAsync(p, plot.Id);
    }
}
