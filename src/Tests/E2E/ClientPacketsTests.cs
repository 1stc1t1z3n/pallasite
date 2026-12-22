using AwesomeAssertions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Friends;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Packets.Shop;
using Pallasite.API.Packets.Storage;
using Pallasite.HeadlessClient;
using Pallasite.Networking;
using Xunit;

namespace E2E;

/// <summary>
/// S2-18: the client sends packets of features the server does not have yet (friends, storage, private shops,
/// fishing, guild bank...). Each one is read, answered with one line or nothing, and the player stays connected:
/// clicking Friends or Storage no longer logs him out.
/// </summary>
public sealed class ClientPacketsTests(TestServer server) : IClassFixture<TestServer>
{
    private static readonly TimeSpan Wait = HeadlessClient.DefaultTimeout;

    [Fact]
    public async Task FeaturesWeLack_AnswerOneLineEach_AndTheBotStaysConnectedAsync()
    {
        var ct = TestContext.Current.CancellationToken;
        var (bot, _) = await server.EnterGameAsync("amigos", "Amigos", ct);
        await using var _ = bot;

        // friends
        await bot.SendAsync(new MessengerAddByName { Name = "Outro" }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => IsNotAvailable(m, "friends", "amigos"), Wait, ct);
        await bot.SendAsync(new MessengerAddByVid { Vid = 1 }, ct);
        await bot.SendAsync(new MessengerRemove { Name = "Outro" }, ct);

        // storage
        await bot.SendAsync(new SafeboxCheckin { StoragePosition = 1, Window = WindowType.INVENTORY, Position = 2 }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => IsNotAvailable(m, "storage", "armaz"), Wait, ct);
        await bot.SendAsync(new SafeboxCheckout { StoragePosition = 1, Window = WindowType.INVENTORY, Position = 2 }, ct);
        await bot.SendAsync(new SafeboxItemMove { FromWindow = WindowType.INVENTORY, ToWindow = WindowType.INVENTORY, Count = 1 }, ct);
        await bot.SendAsync(new MallCheckout { StoragePosition = 1, Window = WindowType.INVENTORY, Position = 2 }, ct);

        // private shops, the two ends of the search and a shop with items
        await bot.SendAsync(new MyShopBuild
        {
            Sign = "Loja", Days = 1,
            Items = [new MyShopItem { ItemId = TestServer.Sword, Count = 1, Window = WindowType.INVENTORY, Price = 10 }]
        }, ct);
        await bot.WaitForAsync<ChatOutcoming>(m => IsNotAvailable(m, "private shops", "lojas"), Wait, ct);
        await bot.SendAsync(new PrivateShopSearch { ItemName = "Sword", MaxLevel = 99 }, ct);
        await bot.SendAsync(new PrivateShopSearchBuy { Position = 1, ShopPid = 7 }, ct);
        await bot.SendAsync(new PrivateShopSearchClose(), ct);

        // what has no feature and no line: read, nothing answered
        await bot.SendAsync(new ItemDropMoney { Window = WindowType.INVENTORY, Gold = 1 }, ct);
        await bot.SendAsync(new WarpRequest(), ct);
        await bot.SendAsync(new FishingAction { Rotation = 3 }, ct);
        await bot.SendAsync(new ChangeNameRequest { Index = 0, Name = "Novo" }, ct);
        await bot.SendAsync(new DragonSoulRefineRequest { SubType = 1, Slots = Enumerable.Range(0, 15).Select(_ => new DragonSoulSlot()).ToArray() }, ct);
        await bot.SendAsync(new QuestConfirmAnswer { Answer = 1, RequestPid = 5 }, ct);
        await bot.SendAsync(new ScriptSelectItem { Selection = 4 }, ct);
        await bot.SendAsync(new PartySetState { Vid = 1, State = 1, Flag = 1 }, ct);
        await bot.SendAsync(new PartyUseSkill { SkillIndex = 1, TargetVid = 1 }, ct);
        await bot.SendAsync(new GuildCreateAnswer { Name = "Gremio" }, ct);
        await bot.SendAsync(new GuildRemoveMemberRequest { PlayerId = 1 }, ct);
        await bot.SendAsync(new GuildChangeMemberGrade { PlayerId = 1, Grade = 2 }, ct);
        await bot.SendAsync(new GuildUseSkill { SkillId = 1, TargetVid = 1 }, ct);
        await bot.SendAsync(new GuildChargeGsp { Money = 1 }, ct);
        await bot.SendAsync(new GuildDepositMoney { Money = 1 }, ct);
        await bot.SendAsync(new GuildWithdrawMoney { Money = 1 }, ct);
        await bot.SendAsync(new GuildSymbolUpload { Handle = 1, Data = [1, 2, 3] }, ct);
        await bot.SendAsync(new ShopSellOne { Position = 1 }, ct);

        // still connected, and the server read every packet to its end: the next one is understood
        await bot.ChatAsync("/depois", ct);
        await bot.WaitForAsync<ChatOutcoming>(m => m.Message.Contains("depois"), Wait, ct);
        server.Logs.Should().NotContain(l => l.Contains("unknown header") || l.Contains("invalid size"));
    }

    private static bool IsNotAvailable(ChatOutcoming message, string english, string portuguese) =>
        message.Message.Contains("available yet", StringComparison.OrdinalIgnoreCase) &&
        message.Message.Contains(english, StringComparison.OrdinalIgnoreCase) ||
        message.Message.Contains("disponíve", StringComparison.OrdinalIgnoreCase) &&
        message.Message.Contains(portuguese, StringComparison.OrdinalIgnoreCase);
}
