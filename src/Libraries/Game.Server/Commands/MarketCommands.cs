using CommandLine;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pallasite.API.Game;
using Pallasite.Game.Market;
using Pallasite.Game.Persistence;
using Pallasite.Game.Services;

namespace Pallasite.Game.Commands;

[Command("market_sell", "Puts an item on the market: /market_sell <cell> <price> <days: 1 or 3>")]
[CommandNoPermission]
internal sealed class MarketSellCommand(MarketService market) : ICommandHandler<MarketSellOptions>
{
    public Task ExecuteAsync(CommandContext<MarketSellOptions> context) => market.SellAsync(
        (Pallasite.Game.World.Entities.PlayerEntity)context.Player, context.Arguments.Cell, context.Arguments.Price,
        context.Arguments.Days);
}

public class MarketSellOptions
{
    [Value(0, Required = true)] public int Cell { get; set; }
    [Value(1, Required = true)] public long Price { get; set; }
    [Value(2, Required = true)] public int Days { get; set; }
}

[Command("market_sales", "Lists what you have on the market")]
[CommandNoPermission]
internal sealed class MarketSalesCommand(MarketService market) : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context) =>
        market.SalesAsync((Pallasite.Game.World.Entities.PlayerEntity)context.Player);
}

[Command("market_withdraw", "Takes a listing off the market: /market_withdraw <number>")]
[CommandNoPermission]
internal sealed class MarketWithdrawCommand(MarketService market) : ICommandHandler<MarketWithdrawOptions>
{
    public Task ExecuteAsync(CommandContext<MarketWithdrawOptions> context) => market.WithdrawAsync(
        (Pallasite.Game.World.Entities.PlayerEntity)context.Player, context.Arguments.Number);
}

public class MarketWithdrawOptions
{
    [Value(0, Required = true)] public uint Number { get; set; }
}

[Command("market_box", "Lists what waits in your Market Box")]
[CommandNoPermission]
internal sealed class MarketBoxCommand(MarketService market) : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context) =>
        market.BoxAsync((Pallasite.Game.World.Entities.PlayerEntity)context.Player);
}

[Command("market_collect", "Takes what waits in your Market Box: /market_collect [items|yang|<number>] (no word: all of it)")]
[CommandNoPermission]
internal sealed class MarketCollectCommand(MarketService market) : ICommandHandler<MarketCollectOptions>
{
    public Task ExecuteAsync(CommandContext<MarketCollectOptions> context)
    {
        var player = (Pallasite.Game.World.Entities.PlayerEntity)context.Player;
        var what = context.Arguments.What?.Trim() ?? "";
        if (what.Length == 0) return market.CollectAsync(player);
        if (what.Equals("items", StringComparison.OrdinalIgnoreCase)) return market.CollectAsync(player, MarketService.Collecting.Items, 0);
        if (what.Equals("yang", StringComparison.OrdinalIgnoreCase)) return market.CollectAsync(player, MarketService.Collecting.Yang, 0);
        return uint.TryParse(what, out var number) && number != 0
            ? market.CollectAsync(player, MarketService.Collecting.Items, number)
            : market.CollectAsync(player);
    }
}

public class MarketCollectOptions
{
    [Value(0, Required = false)] public string? What { get; set; }
}

[Command("market_buy", "Buys a listing: /market_buy <number> <price>")]
[CommandNoPermission]
internal sealed class MarketBuyCommand(MarketService market) : ICommandHandler<MarketBuyOptions>
{
    public Task ExecuteAsync(CommandContext<MarketBuyOptions> context) => market.BuyAsync(
        (Pallasite.Game.World.Entities.PlayerEntity)context.Player, context.Arguments.Number, context.Arguments.Price);
}

public class MarketBuyOptions
{
    [Value(0, Required = true)] public uint Number { get; set; }
    [Value(1, Required = true)] public long Price { get; set; }
}

/// <summary>
/// For the staff (it has a permission: the command log records who ran it and on whom). No word: the balance of the account and who it traded
/// most with today; <c>hold</c> keeps anything from being taken from the balance (and from erasing the account); <c>release</c> lets it go.
/// </summary>
[Command("market_review", "Market review of an account: /market_review <account> [days] or hold|release \"reason\"")]
internal sealed class MarketReviewCommand(RankedSanctions accounts, IServiceScopeFactory scopes, MarketService market, ILogger<MarketReviewCommand> logger)
    : ICommandHandler<MarketReviewOptions>
{
    internal const int DefaultDays = 7, MaxDays = 30, TopPairs = 10, MaxReason = 255;

    public async Task ExecuteAsync(CommandContext<MarketReviewOptions> context)
    {
        var staff = context.Player;
        var account = string.IsNullOrWhiteSpace(context.Arguments.Account) ? null : await accounts.FindAccountAsync(context.Arguments.Account);
        if (account is null)
        {
            staff.SendText(Texts.Market.ReviewUsage);
            return;
        }

        var act = context.Arguments.Action?.Trim().ToLowerInvariant();
        var days = DefaultDays;
        if (act is not null and not ("hold" or "release"))
        {
            if (!int.TryParse(act, out days) || days is < 1 or > MaxDays)
            {
                staff.SendText(Texts.Market.ReviewUsage);
                return;
            }

            act = null;
        }

        using var scope = scopes.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        if (act is "hold" or "release")
        {
            if (string.IsNullOrWhiteSpace(context.Arguments.Reason))
            {
                staff.SendText(Texts.Market.ReviewReason); // the reason is typed in the line, which is what the command log keeps
                return;
            }

            if (context.Arguments.Reason.Trim().Length > MaxReason)
            {
                staff.SendText(Texts.Market.ReviewReason); // refused here: a longer text would fail the write in a strict database
                return;
            }

            var before = await repo.HoldOfAsync(account.Value);
            if (act == "hold" && before is { } already)
            {
                // to change the reason: release, then hold again
                staff.SendText(Texts.Market.ReviewHold, already.By, already.At, already.Reason);
                return;
            }

            if (!await repo.FreezeAsync(account.Value, act == "hold", staff.Connection.AccountId ?? Guid.Empty, context.Arguments.Reason.Trim()))
            {
                if (act == "hold" && await repo.HoldOfAsync(account.Value) is { } held) staff.SendText(Texts.Market.ReviewHold, held.By, held.At, held.Reason);
                else staff.SendText(Texts.Market.ReviewNoBalance);
                return;
            }

            // no reason in it: a free text, already in the arguments of the command
            GmCommandChange.Note($"account {account.Value}: hold {(before is { } old ? $"by {old.By} at {old.At:u}" : "none")} -> {(act == "hold" ? "held" : "none")}");
            // release is not for a higher rank: the log says who let it go, and who had put the hold
            logger.LogWarning("Market: {Staff} did {Action} on account {Account}: {Reason} (hold before: {Before})", staff.Name, act, account.Value,
                context.Arguments.Reason, before is { } h ? $"{h.By} {h.At:u} {h.Reason}" : "none");
            if (act == "release" && before is { } was) staff.SendText(Texts.Market.ReviewHold, was.By, was.At, was.Reason);
        }

        var (yang, frozen) = await repo.BalanceInfoAsync(account.Value);
        staff.SendText(Texts.Market.ReviewBalance, yang, frozen);
        if (frozen && await repo.HoldOfAsync(account.Value) is { } hold) staff.SendText(Texts.Market.ReviewHold, hold.By, hold.At, hold.Reason);
        var since = market.DayStartUtc().AddDays(1 - days);
        foreach (var (other, count, sum) in await repo.PairsAsync(account.Value, since, TopPairs))
            staff.SendText(Texts.Market.ReviewPair, count, other, sum);
    }
}

public class MarketReviewOptions
{
    [Value(0, Required = true)] public string? Account { get; set; }
    [Value(1)] public string? Action { get; set; }
    [Value(2)] public string? Reason { get; set; }
}
