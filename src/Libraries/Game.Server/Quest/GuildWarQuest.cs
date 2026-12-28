using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// The question that stays while a war of the player's guild runs on a map of its own (docs/design/guild-war-maps.md): a line of the quest page,
/// whose click asks yes or no. It saves nothing
/// </summary>
[Quest(Id)]
internal sealed class GuildWarQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    internal const string Id = "guild_war";

    public override void Init()
    {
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
