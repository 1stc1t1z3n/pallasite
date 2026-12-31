using System.Reflection;
using AwesomeAssertions;
using Pallasite.Game;
using Pallasite.Networking;
using Xunit;

namespace Game.Tests;

/// <summary>
/// What a staff member who watches may send (docs/design/world/visibility.md). Every packet the game server takes is named here, on the list or off it:
/// a new one fails this test until somebody has decided. Refused is what it is until then.
/// </summary>
public class WatchingPacketsTests
{
    private static readonly string[] Passes =
    [
        "GcHandshake", "Pong", "Version", "HackCheck", "CharacterMove", "CharacterPosition", "TargetChange", "TargetInfoLoad", "WhisperIncoming",
        "ItemMove", "QuickBarAdd", "QuickBarRemove", "QuickBarSwap", "SafeboxCheckin", "SafeboxCheckout", "SafeboxItemMove", "MallCheckout",
        "ChatIncoming" // only a command line
    ];

    private static readonly string[] Refused =
    [
        "AddFlyTargeting", "Attack", "ChangeNameRequest", "ClickNpc", "CreateCharacter", "DeleteCharacter", "DragonSoulRefineRequest", "Empire",
        "EnterGame", "ExchangeRequest", "FishingAction", "FlyTargeting", "GuildChangeMemberGrade", "GuildChargeGsp", "GuildCreateAnswer",
        "GuildDepositMoney", "GuildExperienceInvestPacket", "GuildInviteIncoming", "GuildInviteResponse", "GuildMemberMakeLeaderPacket",
        "GuildNewsAddPacket", "GuildNewsDelete", "GuildRankChangePacket", "GuildRefreshComments", "GuildRemoveMemberRequest", "GuildRenameRank",
        "GuildSymbolRequest", "GuildSymbolUpload", "GuildUseSkill", "GuildWithdrawMoney", "ItemDestroy", "ItemDrop", "ItemDropMoney", "ItemGive",
        "ItemPickup", "ItemUse", "ItemUseToItem", "MarkIndexRequest", "MarkLogin", "MarkSheetRequest", "MarkUpload", "MarketAct", "MarketOpen",
        "MarketOwn", "MarketQuote", "MarketSearch", "MessengerAddByName", "MessengerAddByVid", "MessengerRemove", "MyShopBuild", "PartyFinderAct",
        "PartyFinderGet", "PartyInviteAnswer", "PartyInviteRequest", "PartyLeave", "PartyParameterIn", "PartySetState", "PartyUseSkill",
        "PlayerUseSkill", "PrivateShopSearch", "PrivateShopSearchBuy", "PrivateShopSearchClose", "QuestAnswer", "QuestConfirmAnswer",
        "QuestInputString", "QuestStepsAsk", "RefineRequest", "SashRequest", "ScriptButton", "ScriptSelectItem", "SelectCharacter", "Shoot",
        "ShopBuy", "ShopClose", "ShopSell", "ShopSellOne", "StateCheckPacket", "SyncPosition", "TokenLogin", "WarpRequest",
    ];

    private static List<Type> Incoming() => typeof(GameConnection).Assembly.GetTypes()
        .Where(x => x is { IsAbstract: false, IsInterface: false })
        .SelectMany(x => x.GetInterfaces())
        .Where(x => x.IsGenericType && x.GetGenericTypeDefinition().Name.EndsWith("PacketHandler`1", StringComparison.Ordinal))
        .Select(x => x.GetGenericArguments()[0])
        .Where(x => typeof(IPacketSerializable).IsAssignableFrom(x))
        .Distinct().ToList();

    [Fact]
    public void EveryPacketTheServerTakes_IsOnTheListOrRefused()
    {
        var incoming = Incoming();

        incoming.Select(x => x.Name).Should().BeEquivalentTo(Passes.Concat(Refused), "a new packet is decided here and in PassesWhileWatching");
        foreach (var type in incoming.Where(x => x.Name != "ChatIncoming"))
        {
            var packet = (IPacketSerializable)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(type);
            GameConnection.PassesWhileWatching(packet).Should().Be(Passes.Contains(type.Name), type.Name);
        }
    }
}
