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

[Command("market_collect", "Takes the items of your Market Box into your bag")]
[CommandNoPermission]
internal sealed class MarketCollectCommand(MarketService market) : ICommandHandler
{
    public Task ExecuteAsync(CommandContext context) =>
        market.CollectAsync((Pallasite.Game.World.Entities.PlayerEntity)context.Player);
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
[Command("market_review", "Market review of an account: /market_review <account> [hold|release]")]
internal sealed class MarketReviewCommand(RankedSanctions accounts, IServiceScopeFactory scopes, MarketService market, ILogger<MarketReviewCommand> logger)
    : ICommandHandler<MarketReviewOptions>
{
    public async Task ExecuteAsync(CommandContext<MarketReviewOptions> context)
    {
        var staff = context.Player;
        var account = string.IsNullOrWhiteSpace(context.Arguments.Account) ? null : await accounts.FindAccountAsync(context.Arguments.Account);
        if (account is null)
        {
            staff.SendText(Texts.Market.ReviewUsage);
            return;
        }

        using var scope = scopes.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMarketRepository>();
        var act = context.Arguments.Action?.Trim().ToLowerInvariant();
        if (act is "hold" or "release")
        {
            if (!await repo.FreezeAsync(account.Value, act == "hold"))
            {
                staff.SendText(Texts.Market.ReviewNoBalance);
                return;
            }

            logger.LogWarning("Market: {Staff} did {Action} on the balance of account {Account}", staff.Name, act, account.Value);
        }

        var (yang, frozen) = await repo.BalanceInfoAsync(account.Value);
        staff.SendText(Texts.Market.ReviewBalance, yang, frozen);
        var day = market.DayStartUtc();
        foreach (var (other, count, sum) in await repo.PairsAsync(account.Value, day, 5))
            staff.SendText(Texts.Market.ReviewPair, count, other, sum);
    }
}

public class MarketReviewOptions
{
    [Value(0, Required = true)] public string? Account { get; set; }
    [Value(1)] public string? Action { get; set; }
}
