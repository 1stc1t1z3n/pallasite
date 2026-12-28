using System.Text;
using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Content;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.Quest;
using Pallasite.Game.Quest.Scripts;
using Xunit;

namespace Game.Tests;

/// <summary>The item that begins a quest, while the write that takes it and begins the quest is on its way</summary>
public partial class ItemDropPersistenceTests
{
    private const string BeginsWithAnItem = """
        // A letter begins it.
        quest reward_test "Carta" | "Letter"

        item letter_of_old = 1
        monster wolf = 102

        start {
            on use letter_of_old
            repeats
        }

        step hunt {
            goal wolves: kill 1 wolf "Lobo" | "Wolf"

            on done {
                finish {
                    yang 5
                }
            }
        }
        """;

    /// <summary>
    /// The step changes inside the write unit, and the item leaves the bag when the database has it. Until then it is in its cell and held: he cannot use, move,
    /// wear, drop or destroy it. A write that is refused leaves the item and takes the quest back
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnItemThatBeginsAQuest_IsHeldUntilTheWriteIsConfirmedAsync(bool refused)
    {
        var script = BeginsWithAnItem.ReplaceLineEndings("\n").Replace("letter_of_old = 1", $"letter_of_old = {VNUM}", StringComparison.Ordinal);
        var (_, state) = NewScriptQuest(_player, new QuestStateData(REWARD_ID, "", []), text: script);
        var quest = (ScriptQuest)_player.Quests[REWARD_ID];
        quest.Files = new QuestTexts(NullLogger<QuestTexts>.Instance, new NullFileProvider(), Options.Create(new GameOptions()));
        quest.Files.AddScript(REWARD_ID, ScriptCompiler.Read(REWARD_ID + ".quest", Encoding.UTF8.GetBytes(script), new ContentReport())!.Script!.Texts);
        state.Changed += changed => _player.SendQuestLetters(changed.QuestId); // as the quest manager wires it
        var letter = await BagAsync(VNUM);
        var cell = (ushort)letter.Position;
        _connection.ClearReceivedCalls();
        List<QuestInfo> Lines() => [.. _connection.ReceivedCalls().SelectMany(c => c.GetArguments()).OfType<QuestInfo>()];
        var hold = HoldWrites("DELETE", "Items", refused);

        var use = quest.UseAsync(letter);
        await ReachedAsync(hold);

        state.Name.Should().Be("hunt");
        await UseAsync(letter);
        await quest.UseAsync(letter);
        Queue.DeadLettered.Should().Be(0);
        await AssertItStaysAsync(letter, (ushort)(_player.Inventory.Size + (ushort)EquipmentSlot.WEAPON));
        use.IsCompleted.Should().BeFalse();

        hold.Gate.Set();
        if (refused)
        {
#pragma warning disable VSTHRD003 // it was begun above
            await use.Awaiting(u => u).Should().ThrowAsync<DeadLetterException>();
#pragma warning restore VSTHRD003
            (state.Name, _player.IsHeld(letter)).Should().Be(("", false));
            _player.Inventory.GetItem(cell).Should().BeSameAs(letter);
            Lines().Select(l => l.Begin).Should().Equal([true, false], "the line of the quest is taken away again");
            return;
        }

        await use;
        state.Name.Should().Be("hunt");
        _player.Inventory.Items.Should().BeEmpty();
        Lines().Should().ContainSingle().Which.Begin.Should().BeTrue();
        (await RowsAsync()).Should().BeEmpty();
        (await SavedQuestsAsync()).Should().ContainSingle().Which.State.Should().Be("hunt");
    }

    /// <summary>The item lies on the table of a trade: it begins nothing, and it is still what he offered</summary>
    [Fact]
    public async Task AnItemOnTheTableOfATrade_BeginsNoQuestAsync()
    {
        await GetReadyToTradeAsync();
        var (_, state) = NewScriptQuest(_player, new QuestStateData(REWARD_ID, "", []), text: BeginsWithAnItem.ReplaceLineEndings("\n").Replace("letter_of_old = 1", $"letter_of_old = {WEAPON_A}", StringComparison.Ordinal));
        var letter = await HoldAsync(_player, WEAPON_A);
        await StartTradeAsync();
        await OfferAsync(_player, letter, 0);

        await ((ScriptQuest)_player.Quests[REWARD_ID]).UseAsync(letter);

        state.Name.Should().BeEmpty();
        _player.Trade!.Holds(_player, letter).Should().BeTrue();
        _player.Inventory.Items.Should().Contain(letter);
    }
}
