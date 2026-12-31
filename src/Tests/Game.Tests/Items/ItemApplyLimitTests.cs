using AwesomeAssertions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pallasite.API.Core.Models;
using Pallasite.API.Game.Types.Items;
using Pallasite.Game;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;

namespace Game.Tests;

/// <summary>The apply types from <see cref="ApplyTypes.FirstOwn"/> up are the server's own: item data cannot switch them on</summary>
public class ItemApplyLimitTests
{
    private static ItemApplyData Apply(byte type, uint value) => new() { Type = type, Value = value };

    [Fact]
    public void AnApplyTheItemTableDoesNotDefine_IsLeftOut_AndTheRestOfTheItemLoads()
    {
        var logger = new ListLogger<ItemManager>();

        var kept = ItemManager.TableApplies(logger, 4242, [Apply((byte)EApplyType.MAX_HP, 50), Apply((byte)EApplyType.MANASHIELD, 90), Apply(101, 5), Apply((byte)EApplyType.ATTACK_SPEED, 10)]);

        kept.Select(a => (a.Type, a.Value)).Should().Equal(((byte)EApplyType.MAX_HP, 50u), ((byte)EApplyType.ATTACK_SPEED, 10u));
        logger.Messages.Should().ContainSingle().Which.Should().Contain("4242").And.Contain("100, 101");
    }

    [Fact]
    public void AnItemWithOnlyTableApplies_LoadsAsItWas_WithNoLogLine()
    {
        var logger = new ListLogger<ItemManager>();

        var kept = ItemManager.TableApplies(logger, 1, [Apply((byte)EApplyType.MAX_HP, 50), Apply(99, 1), Apply(0, 0)]);

        kept.Should().HaveCount(3);
        logger.Messages.Should().BeEmpty();
    }

    [Fact]
    public void ABonusRowOfAServerApply_IsSkippedLikeAnyBadLine()
    {
        var skipped = new List<int>();

        var rows = ItemAttributeTables.Parse(
            "MAX_HP 60 100 200 300 400 500 0 5 5 5 5 5 5 5\n" +
            "MANASHIELD 60 10 20 30 40 50 0 5 5 5 5 5 5 5\n" +
            "101 60 10 20 30 40 50 0 5 5 5 5 5 5 5\n", (line, _) => skipped.Add(line));

        rows.Select(r => r.Apply).Should().Equal((byte)EApplyType.MAX_HP);
        skipped.Should().Equal(2, 3);
    }

    [Fact]
    public async Task TheItemDataOfTheTests_HasNoSuchNumberAsync()
    {
        var files = Substitute.For<IFileProvider>();
        files.GetFileInfo(Arg.Any<string>()).ReturnsForAnyArgs(call => new PhysicalFileInfo(new FileInfo(Path.Combine("Fixtures", call.Arg<string>()!))));
        var logger = new ListLogger<ItemManager>();

        await new ItemManager(logger, files, Options.Create(new GameOptions())).LoadAsync(TestContext.Current.CancellationToken);

        logger.Messages.Should().NotContain(m => m.Contains("does not define", StringComparison.Ordinal));
    }
}
