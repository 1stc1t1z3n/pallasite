using AwesomeAssertions;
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
