using AwesomeAssertions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.Quest;
using Xunit;

namespace Game.Tests;

public class QuestMenuNameTests
{
    /// <summary>With several talks on one person, each button is a text of the server, not the name the event is registered with</summary>
    [Fact]
    public void TheServersOwnTalks_HaveAButtonText_InBothLanguages()
    {
        var player = Substitute.For<IPlayerEntity>();
        var options = new GameOptions();
        options.Marriage.OldLadyNpcs = [1];
        options.Marriage.GuardianNpcs = [2];
        options.Marriage.PlannerNpc = 3;
        options.Quiz.Enabled = true;
        options.Quiz.EntryNpc = 4;
        options.Guild.ManagerNpcs = [5];
        var wrapped = Options.Create(options);
        var state = new QuestState("menu");
        Pallasite.Game.Quest.Quest[] quests =
            [new MarriageQuest(state, player, wrapped), new QuizQuest(state, player, wrapped), new GuildManagerQuest(state, player, wrapped), new SashQuest(state, player)];
        foreach (var quest in quests) quest.Init();

        var events = quests.SelectMany(q => q.NpcClickEvents).ToList();
        events.Should().HaveCount(6);
        foreach (var e in events) e.Label.Should().NotBeNull(e.Name);
        // "Guild" stays in Portuguese too, so the other names say that the text is read
        events.Select(e => e.Label!.Format(Language.Pt)).Should().Contain(["Casamento", "Concurso", "Guild", "Faixas"]);
    }
}
