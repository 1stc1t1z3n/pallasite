using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.Party;
using Pallasite.API.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Quest;

/// <summary>
/// QC-05, M5 "The Fallen Stone" (<c>sino_05</c>, docs/design/quests/chain-01-the-village-bell.md): the Captain asks for a group to destroy
/// the Combat Metin stone, and gives the armor of the class when it falls.
/// </summary>
/// <remarks>
/// States: none, <c>stone</c> (the stone is the aim), <c>fell</c> (it fell with the player in a group of two or more, near it), <c>done</c>.
/// A stone tells its kill to every group that hit it (see <c>MonsterEntity.RaiseKillToDamagers</c>), so groups do not queue for one of the
/// few stones of a map; a player alone, or whose group has one member when it falls, is not counted.
/// </remarks>
[Quest(Id, Texts = true, Npcs = [Captain])]
public sealed class FallenStoneQuest(QuestState state, IPlayerEntity player) : Quest(state, player)
{
    public const string Id = "sino_05";
    public const uint Captain = 20355, Stone = 8002;
    public const int MinimumLevel = 10;
    private const uint ExperienceReward = 15_000, GoldReward = 8_000;
    public const uint Iron = 11210, Ivory = 11410, Storm = 11610, Turquoise = 11810;

    private static QuestRewardItem[] ArmourOf(EPlayerClass job) => job switch
    {
        EPlayerClass.WARRIOR => [new(Iron)],
        EPlayerClass.NINJA => [new(Ivory)],
        EPlayerClass.SURA => [new(Storm)],
        _ => [new(Turquoise)],
    };

    private bool CanStart => Player.Quests.Values.OfType<CrackedClapperQuest>().Any(q => q.State.Name == "done");

    protected override uint? ArrowNpc => State.Name switch
    {
        "" when CanStart && Player.Player.Level >= MinimumLevel => Captain,
        "fell" => Captain,
        _ => null,
    };

    public override void Init()
    {
        RegisterNpcClickEvent("Captain", Captain, (_, _) => TalkAsync(), _ => State.Name is "stone" or "fell" || string.IsNullOrEmpty(State.Name) && CanStart); // done: the Captain has the next quest to offer
        RegisterEvent(QuestEventKind.Kill, FellAsync, e => e is { Id: Stone, Called: false });
    }

    private Task FellAsync(QuestEventArgs e)
    {
        // a group: at least one other member, online, alive, near the stone and taking part (not the ones who are away or idle)
        if (State.Name == "stone" && Player is PlayerEntity p && e.Victim is not null &&
            p.NearPartyMembers(e.Victim, new PlayerEntity?[PartyData.MaxMembers]) >= 2) State.TryTransition("stone", "fell");
        return Task.CompletedTask;
    }

    private async Task TalkAsync()
    {
        switch (State.Name)
        {
            case "":
                if (Player.Player.Level < MinimumLevel)
                {
                    Line("captain.green");
                    break;
                }

                if (!State.TryTransition("", "stone")) break;
                for (var i = 1; i <= 6; i++) Line($"captain.{i}");
                break;
            case "stone":
                for (var i = 4; i <= 6; i++) Line($"captain.{i}");
                break;
            case "fell":
                var paid = await CompleteAsync("fell", "done", new QuestReward(GoldReward, ExperienceReward, ArmourOf(Player.Player.PlayerClass.GetClass())));
                if (paid == QuestRewardResult.Granted) for (var i = 1; i <= 4; i++) Line($"captain.rewarded.{i}");
                else Line(paid == QuestRewardResult.NoSpace ? "captain.full" : "captain.busy");
                break;
        }

        Done();
    }
}
