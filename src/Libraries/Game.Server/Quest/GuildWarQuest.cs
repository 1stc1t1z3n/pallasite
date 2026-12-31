using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API.Core.Models;
using Pallasite.Game.Extensions;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The question that stays while a war of the player's guild runs on a map of its own (docs/design/guilds/guild-war-maps.md): a line of the quest page,
/// whose click asks yes or no. It saves nothing
/// </summary>
[Quest(Id)]
internal sealed class GuildWarQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    internal const string Id = "guild_war";

    // the Battle Bailiff of each kingdom: whoever asks him may watch a war that has started
    public override void Init()
    {
        var options = (Player as PlayerEntity)?.Services.GetService<IOptions<GameOptions>>()?.Value.Guild;
        if (options is not { WarMapsEnabled: true }) return;
        foreach (var npc in options.WarWatchNpcs) RegisterNpcClickEvent("GuildWarWatch", npc, BailiffAsync, label: Texts.War.WatchButton);
    }

    private const int PageSize = 8; // as the teleporter's pages: more wars can run than one window lists

    private async Task BailiffAsync(IPlayerEntity player, uint npcVid)
    {
        if (player is not PlayerEntity asker) return;
        var manager = asker.Services.GetRequiredService<GuildWars.GuildWarManager>();
        var wars = manager.Watchable();
        if (wars.Count == 0)
        {
            Text(Texts.War.NoneToWatch.Format(Player.Language));
            Done();
            return;
        }

        var pages = (wars.Count + PageSize - 1) / PageSize;
        var page = 0;
        while (true)
        {
            var shown = wars.Skip(page * PageSize).Take(PageSize).ToList();
            Text(Texts.War.WatchQuestion.Format(Player.Language));
            var options = shown.Select(w => $"{w.NameA} - {w.NameB}").ToList();
            if (pages > 1) options.Add(Say(Texts.Teleporter.More));
            options.Add(Say(Texts.War.JoinNo)); // the no is last: closing the window answers with it
            var chosen = await ChoiceAsync(false, [.. options]);
            if (pages > 1 && chosen == shown.Count)
            {
                page = (page + 1) % pages;
                continue;
            }

            Done(true);
            // asked again after the answer: he may have walked off, or been moved, while the window was open
            if (chosen < shown.Count && asker.Map?.GetEntity(npcVid) is { } bailiff && asker.IsNear(bailiff)) manager.Watch(asker, shown[chosen].Id);
            return;
        }
    }

    private GuildWars.IGuildWarRules? Wars => (Player as PlayerEntity)?.Duels.Wars;

    private protected override string? OwnTitle => Say(Texts.War.LetterTitle);

    protected override bool HasLetter => Wars?.Offered(Player) is not null;

    protected override async Task LetterAsync()
    {
        if (Wars?.Offered(Player) is not { } enemy) return;
        Text(Texts.War.JoinQuestion.Format(Player.Language, enemy));
        // the no is last: closing the window answers with it
        var chosen = await ChoiceAsync(false, Say(Texts.War.JoinYes), Say(Texts.War.JoinNo));
        Done(true);
        if (chosen == 0) Wars.Join(Player);
    }
}
