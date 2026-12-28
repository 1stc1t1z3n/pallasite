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
using Pallasite.Game.World.Entities;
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

    private const string GivesHunts = """
        // Two hunts of one book.
        quest reward_test "Livro" | "Book"

        item book = 1
        monster wolf = 102
        monster boar = 108

        start {
            on use book
            repeats
        }

        hunts book {
            kill 1 wolf
            kill 1 boar
            finish {
                pick 1 {
                    yang 100 or 200 or 300
                    experience 10 or 20
                }
            }
        }
        """;

    /// <summary>The quest of <see cref="GivesHunts"/> as a login makes it, and what is drawn next: the hunt, and the number of the prize</summary>
    private static (ScriptQuest Quest, QuestState State) BookOf(PlayerEntity player, QuestStateData saved, params int[] draws)
    {
        var left = new Queue<int>(draws);
        player.RollInclusive = (_, _) => left.Dequeue(); // a draw that nobody expects throws
        var (_, state) = NewScriptQuest(player, saved, text: GivesHunts.ReplaceLineEndings("\n").Replace("book = 1", $"book = {VNUM}", StringComparison.Ordinal));
        return ((ScriptQuest)player.Quests[REWARD_ID], state);
    }

    private static readonly QuestStateData NoBook = new(REWARD_ID, "", []);

    private static async Task GiveUpAsync(ScriptQuest quest)
    {
        var talk = quest.OpenLetterAsync();
        foreach (var asked in new[] { "the first question", "the second question" })
        {
            await UntilAsync(() => quest.WaitsAtQuestion, asked);
            quest.Answer(0).Should().BeTrue();
        }

        await talk;
    }

    /// <summary>The database refuses the use: he has the book, no hunt and no number of a prize, here and after the next login</summary>
    [Fact]
    public async Task ABookWhoseUseIsRefused_IsKept_AndNothingIsDrawnAsync()
    {
        var (quest, state) = BookOf(_player, NoBook, 2, 777);
        var book = await BagAsync(VNUM);
        await FailOnAsync(FAIL_DELETE);

        await quest.Awaiting(q => q.UseAsync(book)).Should().ThrowAsync<DeadLetterException>();

        (state.Name, state.Flags.Count).Should().Be(("", 0));
        _player.Inventory.Items.Should().Contain(book);
        (await RowsAsync()).Should().ContainSingle(r => r.ItemId == VNUM);
        (await SavedQuestsAsync()).Should().NotContain(q => q.State != "" || q.Flags.Count > 0);
    }

    /// <summary>He gives the hunt up and uses the next book: the hunt and the prize are drawn again, and nothing of the first is saved</summary>
    [Fact]
    public async Task ABookAfterGivingUp_IsDrawnAnewAsync()
    {
        var (quest, state) = BookOf(_player, NoBook, 1, 111, 2, 222);
        await quest.UseAsync(await BagAsync(VNUM));
        (state.Name, state.GetFlag(ScriptPick.Roll)).Should().Be(("hunt_book_wolf", 111));

        await GiveUpAsync(quest);

        (await SavedQuestsAsync()).Should().BeEmpty("the hunt and its number are one row, and it is gone");

        await quest.UseAsync(await BagAsync(VNUM));

        (state.Name, state.GetFlag(ScriptPick.Roll)).Should().Be(("hunt_book_boar", 222));
        var saved = (await SavedQuestsAsync()).Should().ContainSingle().Subject;
        (saved.State, saved.Flags.Single(f => f.Key == ScriptPick.Roll).Value).Should().Be(("hunt_book_boar", 222));
    }

    /// <summary>
    /// The write of the giving up never reaches the database, as when the server stops before it. The session ends and a book used behind it is kept. The next login
    /// finds the first hunt with its own number, and it pays that one prize, once
    /// </summary>
    [Fact]
    public async Task AGivingUpThatIsRefused_LeavesTheFirstHunt_WithItsOnePrizeAsync()
    {
        using var first = EntityOfSelection(await SelectAsync());
        var pick = ScriptCompiler.Read(REWARD_ID + ".quest", Encoding.UTF8.GetBytes(GivesHunts.ReplaceLineEndings("\n")), new ContentReport())!.Script!.Books[0].Pay.Pick!;
        var drawn = Enumerable.Range(1, ScriptPick.MaxRoll).First(r => pick.Of(r).Yang == 300);
        var (quest, state) = BookOf(first, NoBook, 1, drawn, 2, 222);
        var used = new ItemInstance { ItemId = VNUM, Count = 1 };
        var second = new ItemInstance { ItemId = VNUM, Count = 1 };
        (await first.Inventory.PlaceItemAsync(used)).Should().BeTrue();
        (await first.Inventory.PlaceItemAsync(second)).Should().BeTrue();
        await quest.UseAsync(used);
        await Queue.FlushAsync();
        var books = (await RowsAsync()).Length;
        var hold = HoldWrites("DELETE", "PlayerQuests", fail: true); // held, so that the next use is not written together with it

        await GiveUpAsync(quest);
        state.Name.Should().BeEmpty();
        await ReachedAsync(hold);
        var use = quest.UseAsync(second); // at once, before he is out
        hold.Gate.Set();
#pragma warning disable VSTHRD003 // it was begun above
        await use.Awaiting(u => u).Should().ThrowAsync<DeadLetterException>();
#pragma warning restore VSTHRD003
        first.Inventory.Items.Should().Contain(second);

        await Queue.FlushAsync();
        Queue.DeadLettered.Should().Be(1);
        await StopFailingAsync();
        (await RowsAsync()).Should().HaveCount(books, "the second book was not spent");
        var saved = (await SavedQuestsAsync()).Should().ContainSingle().Subject;
        (saved.State, saved.Flags.Single(f => f.Key == ScriptPick.Roll).Value).Should().Be(("hunt_book_wolf", drawn));

        using var next = EntityOfSelection(await SelectAsync());
        (quest, state) = BookOf(next, saved);
        var gold = next.Player.Gold;
        state.SetFlag(ScriptHunt.Killed, 1);
        await quest.OpenLetterAsync();
        await quest.OpenLetterAsync();

        (state.Name, state.GetFlag(ScriptPick.Roll)).Should().Be(("", 0));
        next.Player.Gold.Should().Be(gold + 300, "one prize, the one drawn at the use");
        (await SavedQuestsAsync()).Should().BeEmpty();
    }
}
