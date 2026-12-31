using System.Text.RegularExpressions;
using AwesomeAssertions;
using Pallasite.API.Core.Models;

namespace Game.Tests;

/// <summary>
/// A way of paying yang that opens no <see cref="MoveScope"/> writes a line of the ledger with no reason ("movements with no reason"). A file that
/// takes yang from a player must open a scope; the ones that do not are listed here with where their scope is
/// </summary>
public sealed partial class YangLedgerReasonTests
{
    // the scope of these is opened by the caller: a quest's reward by the quest, the commands by the command manager, the drop by its own flow
    private static readonly string[] ScopeOfTheCaller =
    [
        "PlayerEntity.Reward.cs", // the quest (MoveReason.Quest)
        "PlayerEntity.Mining.cs", // the smelting's price: MiningService.SmeltAsync opens the scope (MoveReason.Smelted) around the call
        "PlayerEntity.Alchemist.cs", // a price from several stacks: AlchemistService and BrewingService open the scope (Crystal, Brewed) around the call
        "PlayerEntity.Market.cs", // the market flows (their own MoveScope in MarketService)
        "Trade.cs", "PrivateShop.cs", // the trade and the private shop write the whole exchange in one operation
        "GoldCommand.cs", "SetCommand.cs", // the command manager (GmCommand or PlayerCommand)
    ];

    // yang that goes down: AddPoint with a minus, -=, or SetPoint(GOLD, x - y)
    [GeneratedRegex(@"AddPoint\(EPoint\.GOLD,\s*-|Gold\s*-=|SetPoint\(EPoint\.GOLD,[^;]*-")]
    private static partial Regex TakesYang();

    [Fact]
    public void EveryFileThatTakesYang_OpensAScopeOrIsAnsweredByItsCaller()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Libraries", "Game.Server"))) dir = dir.Parent;
        dir.Should().NotBeNull("the sources are found from the test folder");

        var offenders = Directory.EnumerateFiles(Path.Combine(dir!.FullName, "Libraries", "Game.Server"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Select(f => (File: f, Text: File.ReadAllText(f)))
            .Where(x => TakesYang().IsMatch(x.Text) && !x.Text.Contains("MoveScope", StringComparison.Ordinal) &&
                        !ScopeOfTheCaller.Contains(Path.GetFileName(x.File)))
            .Select(x => Path.GetFileName(x.File))
            .ToList();

        offenders.Should().BeEmpty("a way of paying opens MoveScope.Begin(reason) around what it takes (and gives back)");
    }

    [Fact]
    public void TheNewReasons_HaveTheirNumbers()
    {
        ((short)MoveReason.TeleporterPrice).Should().Be(33);
        ((short)MoveReason.GuildFounded).Should().Be(34);
        ((short)MoveReason.StorageFee).Should().Be(35);
        ((short)MoveReason.GuildSpirit).Should().Be(38);
        ((short)MoveReason.Marriage).Should().Be(42);
    }
}
