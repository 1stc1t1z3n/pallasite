using Pallasite.API;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Friends;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Packets.Shop;
using Pallasite.API.Packets.Storage;
using Pallasite.API.PluginTypes;

namespace Pallasite.Game.PacketHandlers.Game;

// S2-18: the client sends these packets for features the server does not have yet. Each is read (the connection
// stays) and answered with one text, or with nothing. A feature that arrives removes its packets from here and gets
// its own handler: the packet manager takes the last handler it finds, so two handlers for one packet would be a
// silent choice, and docs/design/client-packets.md says where each feature goes.

/// <summary>The friends list (S2-61): one line to the player</summary>
public class FriendsNotAvailableHandler :
    IGamePacketHandler<MessengerAddByVid>,
    IGamePacketHandler<MessengerAddByName>,
    IGamePacketHandler<MessengerRemove>
{
    public Task ExecuteAsync(GamePacketContext<MessengerAddByVid> ctx, CancellationToken token = default) =>
        SayAsync(ctx.Connection);

    public Task ExecuteAsync(GamePacketContext<MessengerAddByName> ctx, CancellationToken token = default) =>
        SayAsync(ctx.Connection);

    public Task ExecuteAsync(GamePacketContext<MessengerRemove> ctx, CancellationToken token = default) =>
        SayAsync(ctx.Connection);

    private static Task SayAsync(IGameConnection connection)
    {
        connection.Player?.SendText(Texts.FriendsNotAvailable);
        return Task.CompletedTask;
    }
}

/// <summary>The safebox and the item shop storage (S2-60): one line to the player</summary>
public class StorageNotAvailableHandler :
    IGamePacketHandler<SafeboxCheckin>,
    IGamePacketHandler<SafeboxCheckout>,
    IGamePacketHandler<SafeboxItemMove>,
    IGamePacketHandler<MallCheckout>
{
    public Task ExecuteAsync(GamePacketContext<SafeboxCheckin> ctx, CancellationToken token = default) =>
        SayAsync(ctx.Connection);

    public Task ExecuteAsync(GamePacketContext<SafeboxCheckout> ctx, CancellationToken token = default) =>
        SayAsync(ctx.Connection);

    public Task ExecuteAsync(GamePacketContext<SafeboxItemMove> ctx, CancellationToken token = default) =>
        SayAsync(ctx.Connection);

    public Task ExecuteAsync(GamePacketContext<MallCheckout> ctx, CancellationToken token = default) =>
        SayAsync(ctx.Connection);

    private static Task SayAsync(IGameConnection connection)
    {
        connection.Player?.SendText(Texts.StorageNotAvailable);
        return Task.CompletedTask;
    }
}

/// <summary>Private shops and their search (S2-62): one line to the player, nothing for closing the search</summary>
public class PrivateShopNotAvailableHandler :
    IGamePacketHandler<MyShopBuild>,
    IGamePacketHandler<PrivateShopSearch>,
    IGamePacketHandler<PrivateShopSearchBuy>,
    IGamePacketHandler<PrivateShopSearchClose>
{
    public Task ExecuteAsync(GamePacketContext<MyShopBuild> ctx, CancellationToken token = default) =>
        SayAsync(ctx.Connection);

    public Task ExecuteAsync(GamePacketContext<PrivateShopSearch> ctx, CancellationToken token = default) =>
        SayAsync(ctx.Connection);

    public Task ExecuteAsync(GamePacketContext<PrivateShopSearchBuy> ctx, CancellationToken token = default) =>
        SayAsync(ctx.Connection);

    public Task ExecuteAsync(GamePacketContext<PrivateShopSearchClose> ctx, CancellationToken token = default) =>
        Task.CompletedTask;

    private static Task SayAsync(IGameConnection connection)
    {
        connection.Player?.SendText(Texts.PrivateShopNotAvailable);
        return Task.CompletedTask;
    }
}

/// <summary>Packets of features the server has not got (fishing, guild bank, name change...): read, nothing answered</summary>
public class IgnoredClientPacketsHandler :
    IGamePacketHandler<ItemDropMoney>,
    IGamePacketHandler<WarpRequest>,
    IGamePacketHandler<FishingAction>,
    IGamePacketHandler<ChangeNameRequest>,
    IGamePacketHandler<DragonSoulRefineRequest>,
    IGamePacketHandler<QuestConfirmAnswer>,
    IGamePacketHandler<ScriptSelectItem>,
    IGamePacketHandler<PartySetState>,
    IGamePacketHandler<PartyUseSkill>,
    IGamePacketHandler<GuildCreateAnswer>,
    IGamePacketHandler<GuildRemoveMemberRequest>,
    IGamePacketHandler<GuildChangeMemberGrade>,
    IGamePacketHandler<GuildUseSkill>,
    IGamePacketHandler<GuildChargeGsp>,
    IGamePacketHandler<GuildDepositMoney>,
    IGamePacketHandler<GuildWithdrawMoney>,
    IGamePacketHandler<GuildSymbolUpload>,
    IGamePacketHandler<ShopSellOne>
{
    public Task ExecuteAsync(GamePacketContext<ItemDropMoney> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<WarpRequest> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<FishingAction> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<ChangeNameRequest> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<DragonSoulRefineRequest> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<QuestConfirmAnswer> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<ScriptSelectItem> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<PartySetState> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<PartyUseSkill> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<GuildCreateAnswer> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<GuildRemoveMemberRequest> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<GuildChangeMemberGrade> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<GuildUseSkill> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<GuildChargeGsp> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<GuildDepositMoney> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<GuildWithdrawMoney> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<GuildSymbolUpload> ctx, CancellationToken token = default) => Task.CompletedTask;
    public Task ExecuteAsync(GamePacketContext<ShopSellOne> ctx, CancellationToken token = default) => Task.CompletedTask;
}
