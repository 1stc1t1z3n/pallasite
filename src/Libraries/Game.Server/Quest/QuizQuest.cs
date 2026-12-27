using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence.Entities;
using Pallasite.Game.Quiz;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>The entry person of the quiz (<c>Game:Quiz:EntryNpc</c>): free, at any level; after entry closes, to watch</summary>
[Quest]
public class QuizQuest : Quest
{
    private readonly QuizOptions _options;

    public QuizQuest(QuestState state, IPlayerEntity player, IOptions<GameOptions> options) : base(state, player)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options.Value.Quiz;
    }

    public override void Init()
    {
        if (_options.Enabled && _options.EntryNpc != 0) RegisterNpcClickEvent("Quiz", _options.EntryNpc, TalkAsync, label: Texts.Quests.QuizButton);
    }

    private async Task TalkAsync(IPlayerEntity player, uint npcVid)
    {
        if (player is not PlayerEntity asker) return;
        var service = asker.Services.GetRequiredService<QuizService>();
        if (service.Current is not { } run)
        {
            Text(Texts.Quiz.NotOpen.Format(Player.Language));
            Done();
            return;
        }

        Text((run.EntryOpen ? Texts.Quiz.Hello : Texts.Quiz.Watch).Format(Player.Language));
        var go = await ChoiceAsync(false, Texts.Quiz.Go.Format(Player.Language), Texts.Quiz.Leave.Format(Player.Language)) == 0;
        Done(true);
        if (go) service.Enter(asker);
    }
}
