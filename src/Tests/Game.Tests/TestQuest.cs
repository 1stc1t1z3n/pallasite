using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.World;

namespace Game.Tests;

/// <summary>
/// A quest class with a click on NPC 20354 and a give on NPC 20016, for the tests that register it themselves.
/// </summary>
public class TestQuest : Pallasite.Game.Quest.Quest
{
    private readonly IItemManager _itemManager;

    public TestQuest(QuestState state, IPlayerEntity player, IItemManager itemManager) : base(state, player)
    {
        _itemManager = itemManager;
    }

    public override void Init()
    {
        RegisterNpcClickEvent("Test Quest", 20354, (player, _) => TestAsync(player));
        RegisterNpcGiveEvent("Test Quest", 20016, (player, item, count) => TestGiveAsync(player, item, count));
    }

    private async Task TestAsync(IPlayerEntity player)
    {
        Text("Hello World from Pallasite!");
        Text("This is using the current work in progress");
        Text("Quest API.");
        await NextAsync();

        Text("This is the second page showing how to easily");
        Text("using await to wait for user response");
        var choice = await ChoiceAsync(false, "1st option", "2nd option");

        Text($"You've chosen: {choice}");
        Done();
    }

    private async Task TestGiveAsync(IPlayerEntity player, ItemInstance item, byte count)
    {
        var proto = _itemManager.GetItem(item.ItemId);

        if (proto is null)
        {
            Text("Failure: Could not find item.");
        }
        else if (await player.TakeItemAsync(item, count))
        {
            Text($"Thanks for giving me the item {proto.TranslatedName}.");
        }
        else
        {
            Text("You no longer have that item.");
        }

        Done();
    }
}