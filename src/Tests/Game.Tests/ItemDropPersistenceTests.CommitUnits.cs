using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Pallasite.Game.World.Entities;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Core.Models;
using Pallasite.API.PluginTypes;
using Xunit;

namespace Game.Tests;

/// <summary>
/// The flows that put their memory back on an exception leave the unit without writing (BeginCommitUnit): the database
/// keeps what the memory has. An item whose sockets are not the right length is refused when its row is queued, which
/// is the in-memory failure these tests use.
/// </summary>
public partial class ItemDropPersistenceTests
{
    private static void Corrupt(ItemInstance item) => item.Sockets = new int[1];

    [Fact]
    public async Task UseAsync_FailingBetweenTwoRows_WritesNoneOfThem()
    {
        var first = await GiveStackAsync(1);
        var second = await GiveStackAsync(3);
        await Queue.FlushAsync();
        Corrupt(second); // the second row cannot be queued: the first one's delete already was

        var use = () => _player.UseAsync([(first, 1), (second, 1)]);

        await use.Should().ThrowAsync<ArgumentException>();
        (first.Count, second.Count).Should().Be(((byte)1, (byte)3));
        (await RowsAsync()).Select(r => r.Count).Should().BeEquivalentTo([1, 3], "nothing of the failed use was written");
    }

    [Fact]
    public async Task UseAsync_WhenTheEffectThrows_WritesNothing_AndPutsTheCountBack()
    {
        var potion = await GiveStackAsync(5);
        await Queue.FlushAsync();
        var undone = false;

        var use = () => _player.UseAsync([(potion, 1)], effect: () => throw new InvalidOperationException("the effect"),
            undo: () => undone = true);

        await use.Should().ThrowAsync<InvalidOperationException>();
        potion.Count.Should().Be(5);
        undone.Should().BeTrue();
        (await RowsAsync()).Should().ContainSingle().Which.Count.Should().Be(5);
    }

    [Fact]
    public async Task UseOneOn_FailingAfterTheTargetRow_WritesNothing()
    {
        var target = await GiveAsync(WEAPON_A);
        var stone = await GiveStackAsync(3);
        await Queue.FlushAsync();
        Corrupt(stone);
        var oldSockets = target.Sockets;
        var changed = new int[ItemInstance.SOCKET_COUNT];
        changed[0] = 77;

        var use = () => _player.UseOneOnAsync(stone, target, changed, target.Attributes);

        await use.Should().ThrowAsync<ArgumentException>();
        (target.Sockets, stone.Count).Should().Be((oldSockets, (byte)3));
        (await RowAsync(target)).Socket0.Should().Be(0, "the target's new sockets were not written");
        (await RowAsync(stone)).Count.Should().Be(3);
    }

    [Fact]
    public async Task Refine_FailingAfterTheTargetRow_WritesNothing()
    {
        var target = await GiveAsync(WEAPON_A);
        var material = await GiveStackAsync(3);
        await Queue.FlushAsync();
        Corrupt(material);

        var refine = () => _player.RefineAsync([(material, 1)], target, WEAPON_B, destroy: false, gold: 0);

        await refine.Should().ThrowAsync<ArgumentException>();
        (target.ItemId, material.Count).Should().Be((WEAPON_A, (byte)3));
        (await RowAsync(target)).ItemId.Should().Be(WEAPON_A, "the new vnum was not written");
    }
}

// ---- an unknown outcome: the commit was lost and the row may be stored

public partial class ItemDropPersistenceTests
{
    /// <summary>A commit that lands and is then lost while another core takes the character: the queue ends the session and the caller hears it is not known</summary>
    private void LoseTheNextCommit()
    {
        _commits.After = async () =>
        {
            await using var other = _services.CreateAsyncScope();
            await other.ServiceProvider.GetRequiredService<Pallasite.Game.Persistence.GameDbContext>().Players
                .Where(x => x.Id == PLAYER_ID).ExecuteUpdateAsync(x => x.SetProperty(p => p.SessionNumber, p => p.SessionNumber + 1));
            throw new IOException("connection lost");
        };
    }

    [Fact]
    public async Task UseAsync_UnknownOutcome_PutsNothingBack_AndTheSessionEnds()
    {
        using var entity = EntityOfSelection(await SelectAsync());
        var potion = new ItemInstance { ItemId = VNUM, Count = 5 };
        (await entity.Inventory.PlaceItemAsync(potion)).Should().BeTrue();
        await Queue.FlushAsync();
        LoseTheNextCommit();

        var use = () => entity.UseAsync([(potion, 1)]);

        await use.Should().ThrowExactlyAsync<Pallasite.Game.Persistence.WriteOutcomeUnknownException>();
        potion.Count.Should().Be(4, "the row may be stored: nothing is put back");
        _connection.Received().Close(Arg.Any<bool>());
    }

    [Fact]
    public async Task UseOneOn_UnknownOutcome_PutsNothingBack_AndTheSessionEnds()
    {
        using var entity = EntityOfSelection(await SelectAsync());
        var target = new ItemInstance { ItemId = WEAPON_A, Count = 1 };
        var stone = new ItemInstance { ItemId = VNUM, Count = 3 };
        (await entity.Inventory.PlaceItemAsync(target)).Should().BeTrue();
        (await entity.Inventory.PlaceItemAsync(stone)).Should().BeTrue();
        await Queue.FlushAsync();
        LoseTheNextCommit();
        var changed = new int[ItemInstance.SOCKET_COUNT];
        changed[0] = 77;

        var use = () => entity.UseOneOnAsync(stone, target, changed, target.Attributes);

        await use.Should().ThrowExactlyAsync<Pallasite.Game.Persistence.WriteOutcomeUnknownException>();
        (target.Sockets[0], stone.Count).Should().Be((77, (byte)2));
        _connection.Received().Close(Arg.Any<bool>());
    }

    [Fact]
    public async Task Refine_UnknownOutcome_PutsNothingBack_AndTheSessionEnds()
    {
        using var entity = EntityOfSelection(await SelectAsync());
        var target = new ItemInstance { ItemId = WEAPON_A, Count = 1 };
        var material = new ItemInstance { ItemId = VNUM, Count = 3 };
        (await entity.Inventory.PlaceItemAsync(target)).Should().BeTrue();
        (await entity.Inventory.PlaceItemAsync(material)).Should().BeTrue();
        await Queue.FlushAsync();
        LoseTheNextCommit();

        var refine = () => entity.RefineAsync([(material, 1)], target, WEAPON_B, destroy: false, gold: 0);

        await refine.Should().ThrowExactlyAsync<Pallasite.Game.Persistence.WriteOutcomeUnknownException>();
        (target.ItemId, material.Count).Should().Be((WEAPON_B, (byte)2));
        _connection.Received().Close(Arg.Any<bool>());
    }
}
