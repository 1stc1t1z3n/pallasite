using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Players;
using Pallasite.API.Game.World;

namespace Pallasite.Game.Quest;

/// <summary>
/// QC-02, M2 "Well Equipped" (<c>sino_02</c>, docs/design/quests/chain-01-the-village-bell.md): buy a Red Potion at the general store, get the
/// helmet of the class at the armor seller, wear it, report back. Starts for whoever finished M1 and has level 2.
/// </summary>
/// <remarks>
/// States: none, <c>buy</c> (the store sent him), <c>helmet</c> (the potion was bought: the event comes from the shop after it took the
/// yang), <c>equip</c> (the helmet was given), <c>report</c> (it is worn), <c>done</c>. Every move is a step of the state. A helmet that
/// is sold or thrown away is given once more (flag <c>elmo_reposto</c>). Not done yet: the third time, "buy one and any helmet of the class
/// counts".
/// </remarks>
[Quest(Id, Texts = true, Npcs = [Store, ArmorSeller])]
public sealed class WellEquippedQuest(QuestState state, IPlayerEntity player, IItemManager items) : Quest(state, player)
{
    public const string Id = "sino_02";
    public const uint Store = 9003, ArmorSeller = 9002, Potion = NewcomerQuest.RedPotion;
    private const uint ExperienceReward = 1_800, GoldReward = 1_500;
    private const byte LevelOfTheOldWoman = 5;

    /// <summary>The helmet of each class (all level 0)</summary>
    public static uint HelmetOf(EPlayerClass job) => job switch
    {
        EPlayerClass.WARRIOR => 12200,
        EPlayerClass.NINJA => 12340,
        EPlayerClass.SURA => 12480,
        _ => 12620,
    };

    private uint Helmet => HelmetOf(Player.Player.PlayerClass.GetClass());

    /// <summary>M1 is done and he has the level: only then does the store offer the errand</summary>
    private bool CanStart => Player.Player.Level >= 2 && Player.Quests.Values.OfType<NewcomerQuest>().Any(q => q.State.Name == "done");

    protected override uint? ArrowNpc => State.Name switch
    {
        "" when CanStart => Store,
        "buy" => Store,
        "helmet" or "report" => ArmorSeller,
        "equip" when !HoldsTheHelmet() => ArmorSeller,
        _ => null,
    };

    public override void Init()
    {
        RegisterNpcClickEvent(Say("shop.option"), Store, (_, _) => StoreAsync(), _ => State.Name == "buy" || (string.IsNullOrEmpty(State.Name) && CanStart));
        RegisterNpcClickEvent(Say("armor.option"), ArmorSeller, (_, _) => ArmorAsync(), _ => State.Name is "helmet" or "equip" or "report" or "done");
        RegisterEvent(QuestEventKind.ShopBuy, _ => BoughtAsync(), e => e.Id == Potion);
        RegisterEvent(QuestEventKind.Equip, _ => WornAsync(), e => e.Id == Helmet);
    }

    private Task BoughtAsync()
    {
        if (State.TryTransition("buy", "helmet")) Player.SendChatInfo(Say("shop.bought")); // nothing else tells him where to go next
        return Task.CompletedTask;
    }

    private Task WornAsync()
    {
        State.TryTransition("equip", "report");
        return Task.CompletedTask;
    }

    private Task StoreAsync()
    {
        State.TryTransition("", "buy");
        for (var i = 1; i <= 5; i++) Line($"shop.{i}");
        Done();
        return Task.CompletedTask;
    }

    private bool HoldsTheHelmet() =>
        Player.Inventory.Items.Any(i => i.ItemId == Helmet) || Player.Inventory.EquipmentWindow.Head?.ItemId == Helmet;

    private async Task ArmorAsync()
    {
        switch (State.Name)
        {
            case "helmet":
                var given = await CompleteAsync("helmet", "equip", new QuestReward(Items: [new QuestRewardItem(Helmet)]));
                if (given == QuestRewardResult.Granted) Introduce();
                else Line(given == QuestRewardResult.NoSpace ? "armor.full" : "armor.busy");
                break;
            case "equip" when HoldsTheHelmet():
                Line("armor.wear");
                break;
            case "equip" when State.GetFlag("elmo_reposto") == 0:
                var again = await CompleteAsync("equip", "equip", new QuestReward(Items: [new QuestRewardItem(Helmet)]), () => State.SetFlag("elmo_reposto", 1));
                if (again == QuestRewardResult.Granted) Introduce();
                else Line(again == QuestRewardResult.NoSpace ? "armor.full" : "armor.busy");
                break;
            case "equip":
                Line("armor.buy");
                break;
            case "report":
                var paid = await CompleteAsync("report", "done", new QuestReward(GoldReward, ExperienceReward));
                if (paid != QuestRewardResult.Granted)
                {
                    Line("armor.busy");
                    break;
                }

                for (var i = 1; i <= 3; i++) Line($"armor.rewarded.{i}");
                if (Player.Player.Level < LevelOfTheOldWoman) Line("armor.later");
                break;
            default:
                Line("armor.done");
                break;
        }

        Done();
    }

    private void Introduce()
    {
        Line("armor.1");
        Line("armor.2");
        // the name of the item in the player's alphabet (the table's own name can be in another one: it would show as ???)
        var proto = items.GetItem(Helmet);
        Line("armor.3", proto is null ? "" : proto.TranslatedName.Length > 0 ? proto.TranslatedName : proto.Name);
        for (var i = 4; i <= 6; i++) Line($"armor.{i}");
    }
}
