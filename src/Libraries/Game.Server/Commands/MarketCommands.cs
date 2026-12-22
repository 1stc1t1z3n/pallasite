using CommandLine;
using Pallasite.API.Game;
using Pallasite.Game.Market;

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
