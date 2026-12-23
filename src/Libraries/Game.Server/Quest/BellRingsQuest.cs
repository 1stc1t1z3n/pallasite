using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// QC-07, M7 "The Bell Rings Again" (<c>sino_07</c>, docs/design/quests/chain-01-the-village-bell.md): the Blacksmith gives the new clapper (it
/// is a flag, not an item) and warns of the Alpha Grey Wolves; fifteen of them must fall; the Captain rings the bell, the players of the map read it, the
/// flag of the player's kingdom goes up by one, and he is paid.
/// </summary>
/// <remarks>
/// States: none, <c>hunt</c> (flags <c>new_clapper</c> and <c>wolves</c>), <c>done</c>. The Smith answers as soon as M6 is done (under the level,
/// with a line that says so and nothing starts) and says nothing once the clapper is given; the Captain answers while the hunt runs. The bell is
/// rung only when the reward was given, so a full bag rings nothing; the notice to the map goes out at most once a minute for a map, the
/// ones that finish within it are merged into it. The flag <c>sino_tocado_&lt;kingdom&gt;</c> (1 Shinsoo, 2 Chunjo, 3 Jinno) counts every bell.
/// </remarks>
[Quest(Id, Texts = true, Npcs = [Smith, Captain])]
public sealed class BellRingsQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    public const string Id = "sino_07";
    public const uint Smith = 20016, Captain = 20355, AlphaGreyWolf = 107, RedPotion = 27002, BluePotion = 27005;
    public const int Wolves = 15, MinimumLevel = 16;
    private const uint ExperienceReward = 70_000, GoldReward = 25_000;
    private static readonly TimeSpan NoticePace = TimeSpan.FromMinutes(1);

    public static string BellFlag(EEmpire empire) => $"sino_tocado_{(byte)empire}";

    protected override IReadOnlyList<QuestStep>? Steps => State.Name == "hunt" ? [new(QuestStepKind.Monster, "wolves.step", Math.Min(Wolves, State.GetFlag("wolves")), Wolves)] : null;

    private bool CanStart => Player.Quests.Values.OfType<CaptainsTrialQuest>().Any(q => q.State.Name == "done");

    protected override uint? ArrowNpc => State.Name switch
    {
        "" when CanStart && Player.Player.Level >= MinimumLevel => Smith,
        "hunt" when State.GetFlag("wolves") >= Wolves => Captain,
        _ => null,
    };

    public override void Init()
    {
        RegisterNpcClickEvent("Smith", Smith, (_, _) => SmithAsync(), _ => string.IsNullOrEmpty(State.Name) && CanStart);
        RegisterNpcClickEvent("Captain", Captain, (_, _) => CaptainAsync(), _ => State.Name == "hunt");
        RegisterEvent(QuestEventKind.Kill, _ => CountAsync(), e => e is { Id: AlphaGreyWolf, Called: false });
    }

    private Task CountAsync()
    {
        if (State.Name == "hunt" && State.GetFlag("wolves") < Wolves) State.AddFlag("wolves", 1);
        return Task.CompletedTask;
    }

    private Task SmithAsync()
    {
        if (Player.Player.Level < MinimumLevel)
        {
            Line("smith.green");
        }
        else if (State.TryTransition("", "hunt"))
        {
            State.SetFlag("new_clapper", 1);
            for (var i = 1; i <= 5; i++) Line($"smith.{i}");
        }

        Done();
        return Task.CompletedTask;
    }

    private async Task CaptainAsync()
    {
        var left = Wolves - State.GetFlag("wolves");
        if (left > 0)
        {
            Line("captain.left", left);
            Done();
            return;
        }

        // the bell counts in the unit of the reward: both are written, or neither (a stop between the two cannot leave a reward with no bell)
        var paid = await CompleteAsync("hunt", "done", new QuestReward(GoldReward, ExperienceReward, [new(RedPotion, 20), new(BluePotion, 10)]),
            () => (Player as PlayerEntity)?.ServerFlags?.Add(BellFlag(Player.Player.Empire)));
        if (paid == QuestRewardResult.Granted)
        {
            Line("captain.1");
            Line("captain.2");
            Ring();
            await NextAsync();
            for (var i = 3; i <= 6; i++) Line($"captain.{i}");
        }
        else
        {
            Line(paid == QuestRewardResult.NoSpace ? "captain.full" : "captain.busy");
        }

        Done();
    }

    /// <summary>The players of the map read that the bell rang (each in his language); the bells of the same minute after the first are counted, not announced</summary>
    private void Ring()
    {
        if (Player is not PlayerEntity p || p.ServerFlags is not { } flags || Files is not { } files) return;
        if (p.Map is not { } map || !flags.Allow("bell:" + map.Name, NoticePace, p.Time)) return;
        foreach (var entity in map.Entities)
        {
            if (entity is not PlayerEntity reader) continue;
            var village = files.Say(Id, $"village.{(byte)p.Empire}", reader.Language, []);
            reader.SendChatNotice(files.Say(Id, "notice", reader.Language, [village]));
        }
    }
}
