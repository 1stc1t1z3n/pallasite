using AwesomeAssertions;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets;
using Pallasite.API.Packets.Finder;
using Pallasite.API.Packets.Friends;
using Pallasite.API.Packets.Guild;
using Pallasite.API.Packets.Party;
using Pallasite.API.Packets.Market;
using Pallasite.API.Packets.PrivateShop;
using Pallasite.API.Packets.Quest;
using Pallasite.API.Packets.Shop;
using Pallasite.API.Packets.Storage;
using Pallasite.Game.Packets.General;
using Pallasite.Networking;
using Xunit;

namespace Core.Tests;

/// <summary>
/// S2-18 (rule 4 of CLAUDE.md): every packet the original client sends or reads for the features we do not have
/// yet, byte by byte. The expected bytes are written out from the layout of the client's packets, not
/// produced by the code under test: header, sub header, fields, then the sequence byte the client appends.
/// Each client packet is also read back through the server's reader followed by another packet, so a wrong size
/// shows as a lost next packet. "z22" in the bytes is 22 zero bytes.
/// </summary>
public class ClientPacketTests
{
    private sealed record Wire(IPacketSerializable Packet, string Bytes, bool FromClient = true);

    private static byte[] Hex(string text)
    {
        var bytes = new List<byte>();
        foreach (var token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (token[0] == 'z') bytes.AddRange(new byte[int.Parse(token[1..])]);
            else bytes.Add(Convert.ToByte(token, 16));
        }

        return [.. bytes];
    }

    private const WindowType Inv = WindowType.INVENTORY;

    private const string ShopItemBytes = "64 00 00 00 E8 03 00 00 01 00 00 00 02 03 z12 z21"; // 47 bytes

    private static byte[] PlacesOf(uint id, int x, int y)
    {
        var payload = Notice.PartyPlacesBuffer(1);
        Notice.SetPartyPlace(payload, 0, id, x, y);
        return payload;
    }

    private static ShopItem AShopItem() => new()
    {
        ItemId = 100, Price = 1000, Cheque = 1, Count = 2, Position = 3,
        Bonuses = [new(), new(), new(), new(), new(), new(), new()]
    };

    private static MyShopItem[] TwoItems() =>
    [
        new() { ItemId = 100, Count = 5, Window = Inv, Position = 3, Price = 1000, Cheque = 1, DisplayPosition = 0 },
        new() { ItemId = 200, Count = 1, Window = Inv, Position = 0x0102, Price = 16, Cheque = 0, DisplayPosition = 1 }
    ];

    private static SafeboxSetItem ASafeboxItem() => new()
    {
        Window = 3, Position = 5, ItemId = 100, Count = 2, Sockets = [1, 0, 0],
        Bonuses = [new ItemBonus { BonusId = 1, Value = 2 }, new(), new(), new(), new(), new(), new()]
    };

    private const string SetItemBytes =
        "03 05 00 64 00 00 00 02 00 00 00 00 00 00 00 00 00 01 00 00 00 00 00 00 00 00 00 00 00 01 02 00 z18"; // 50 bytes

    private static readonly Dictionary<string, Wire> Cases = new()
    {
        // ---- client to server, no feature behind them yet (docs/design/client/client-packets.md)
        ["ItemDropMoney"] = new(new ItemDropMoney { Window = Inv, Position = 0x0203, Gold = 100, Cheque = 2 },
            "0C 01 03 02 64 00 00 00 02 00 00 00 00"),
        ["WarpRequest"] = new(new WarpRequest(), "41 00"),
        ["FishingAction"] = new(new FishingAction { Rotation = 7 }, "52 07 00"),
        ["ChangeNameRequest"] = new(new ChangeNameRequest { Index = 2, Name = "Ana" }, "6A 02 41 6E 61 z22 00"),
        ["DragonSoulRefineRequest"] = new(new DragonSoulRefineRequest
        {
            SubType = 1,
            Slots = [new DragonSoulSlot { Window = Inv, Position = 0x0102 }, ..Enumerable.Range(0, 14).Select(_ => new DragonSoulSlot())]
        }, "CD 01 01 02 01 z42"), // no sequence byte
        ["QuestConfirmAnswer"] = new(new QuestConfirmAnswer { Answer = 1, RequestPid = 0x01020304 }, "1F 01 04 03 02 01 00"),
        ["ScriptSelectItem"] = new(new ScriptSelectItem { Selection = 0x0A0B0C0D }, "72 0D 0C 0B 0A 00"),
        ["PartySetState"] = new(new PartySetState { Vid = 0x01020304, State = 2, Flag = 1 }, "4B 04 03 02 01 02 01 00"),
        ["PartyUseSkill"] = new(new PartyUseSkill { SkillIndex = 3, TargetVid = 0x01020304 }, "4C 03 04 03 02 01 00"),
        ["GuildCreateAnswer"] = new(new GuildCreateAnswer { Name = "Lua" }, "51 4C 75 61 z10 00"),
        // TPacketCGGuild sub 5: the length of the text (not of the packet), the text, its terminator, the sequence byte
        ["GuildNewsAdd"] = new(new GuildNewsAddPacket { Message = "AB" }, "50 05 02 41 42 00 00"),
        ["GuildNewsAdd (empty)"] = new(new GuildNewsAddPacket(), "50 05 00 00 00"),
        ["GuildNewsAdd (accent)"] = new(new GuildNewsAddPacket { Message = "Ol\u00e1" }, "50 05 03 4F 6C E1 00 00"),
        ["GuildNewsAdd (50 characters)"] = new(new GuildNewsAddPacket { Message = new string('x', 50) }, "50 05 32 " + string.Join(' ', Enumerable.Repeat("78", 50)) + " 00 00"),
        ["GuildNewsAdd (255 characters)"] = new(new GuildNewsAddPacket { Message = new string('x', 255) }, "50 05 FF " + string.Join(' ', Enumerable.Repeat("78", 255)) + " 00 00"),
        // the party finder (PF-02): packets of this server, with no struct in the original client. Sizes of docs/design/social/party-finder.md, section 6
        ["PartyFinderGet"] = new(new PartyFinderGet { Request = 0x01020304, Kind = FinderGetKind.Parties, Target = 0x0506, Page = 7 }, "E8 04 03 02 01 01 06 05 07 00"),
        ["PartyFinderAct"] = new(new PartyFinderAct { Request = 0x01020304, Kind = FinderActKind.Accept, Number = 0x05060708, Target = 10 }, "E9 04 03 02 01 04 08 07 06 05 0A 00 00"),
        ["GuildRemoveMemberRequest"] = new(new GuildRemoveMemberRequest { PlayerId = 0x01020304 }, "50 01 04 03 02 01 00"),
        ["GuildChangeMemberGrade"] = new(new GuildChangeMemberGrade { PlayerId = 0x01020304, Grade = 5 }, "50 08 04 03 02 01 05 00"),
        ["GuildUseSkill"] = new(new GuildUseSkill { SkillId = 0x0A0B0C0D, TargetVid = 0x01020304 }, "50 09 0D 0C 0B 0A 04 03 02 01 00"),
        ["GuildChargeGsp"] = new(new GuildChargeGsp { Points = 1000 }, "50 0C E8 03 00 00 00"),
        ["GuildDepositMoney"] = new(new GuildDepositMoney { Money = 1000 }, "50 0D E8 03 00 00 00"),
        ["GuildWithdrawMoney"] = new(new GuildWithdrawMoney { Money = 1000 }, "50 0E E8 03 00 00 00"),
        ["GuildSymbolUpload"] = new(new GuildSymbolUpload { Handle = 0x01020304, Data = [0xAA, 0xBB, 0xCC] },
            "70 0A 00 04 03 02 01 AA BB CC"), // size = the whole packet, no sequence byte
        ["ShopSellOne"] = new(new ShopSellOne { Position = 9 }, "32 02 09 00"),

        // ---- storage (S2-60)
        ["SafeboxCheckin"] = new(new SafeboxCheckin { StoragePosition = 4, Window = Inv, Position = 0x0102 }, "46 04 01 02 01 00"),
        ["SafeboxCheckout"] = new(new SafeboxCheckout { StoragePosition = 4, Window = Inv, Position = 0x0102 }, "47 04 01 02 01 00"),
        ["MallCheckout"] = new(new MallCheckout { StoragePosition = 4, Window = Inv, Position = 0x0102 }, "45 04 01 02 01 00"),
        ["SafeboxItemMove"] = new(new SafeboxItemMove
            { FromWindow = Inv, FromPosition = 0x0102, ToWindow = Inv, ToPosition = 0x0304, Count = 2 },
            "4D 01 02 01 01 04 03 02 00"),
        ["SafeboxMoneyChange"] = new(new SafeboxMoneyChange { Money = 1000 }, "54 E8 03 00 00", false),
        ["SafeboxSetItem"] = new(ASafeboxItem(), "55 " + SetItemBytes, false),
        ["MallSetItem"] = new(new MallSetItem
        {
            Window = 4, Position = 5, ItemId = 100, Count = 2, Sockets = [1, 0, 0],
            Bonuses = [new ItemBonus { BonusId = 1, Value = 2 }, new(), new(), new(), new(), new(), new()]
        }, "80 04" + SetItemBytes[2..], false),
        ["SafeboxDelItem"] = new(new SafeboxDelItem { Position = 5 }, "56 05", false),
        ["SafeboxWrongPassword"] = new(new SafeboxWrongPassword(), "57", false),
        ["SafeboxSize"] = new(new SafeboxSize { WindowSize = 3 }, "58 03", false),
        ["MallOpen"] = new(new MallOpen { WindowSize = 3 }, "7A 03", false),
        ["MallDelItem"] = new(new MallDelItem { Position = 5 }, "81 05", false),

        // ---- friends (S2-61)
        ["MessengerAddByVid"] = new(new MessengerAddByVid { Vid = 0x01020304 }, "43 00 04 03 02 01 00"),
        ["MessengerAddByName"] = new(new MessengerAddByName { Name = "Ana" }, "43 01 41 6E 61 z21 00"),
        ["MessengerRemove"] = new(new MessengerRemove { Name = "Ana" }, "43 02 41 6E 61 z21 00"),
        ["MessengerLogin"] = new(new MessengerLogin { Name = "Ana" }, "4A 08 00 01 03 41 6E 61", false),
        ["MessengerLogout"] = new(new MessengerLogout { Name = "Ana" }, "4A 08 00 02 03 41 6E 61", false),
        ["MessengerList"] = new(new MessengerList
        {
            Friends =
            [
                new MessengerFriend { State = MessengerState.Online, Name = "Ana" },
                new MessengerFriend { State = MessengerState.None, Name = "Bob" }
            ]
        }, "4A 0E 00 00 01 03 41 6E 61 00 03 42 6F 62", false),
        ["MessengerList (empty)"] = new(new MessengerList(), "4A 04 00 00", false),

        // ---- the line of a quest in the quest page (flag bits: begin 1, title 2, clock name 4, clock value 8, counter name 16, counter value 32)
        ["QuestInfo (begin)"] = new(new QuestInfo { Index = 0x0102, Begin = true, Title = "Ana", CounterName = "Lobos", CounterValue = 7 },
            "51 3B 00 02 01 33 01 41 6E 61 z28 4C 6F 62 6F 73 z12 07 00 00 00", false),
        ["QuestInfo (counter only)"] = new(new QuestInfo { Index = 5, CounterValue = 3 }, "51 0A 00 05 00 20 03 00 00 00", false),
        ["QuestInfo (clock)"] = new(new QuestInfo { Index = 5, ClockName = "T", ClockValue = 90 },
            "51 1B 00 05 00 0C 54 z16 5A 00 00 00", false),
        ["QuestSteps"] = new(new QuestSteps
        {
            Index = 0x0102,
            Steps = [new QuestStepEntry(QuestSteps.Monster, 13, 20, "Lobos"), new QuestStepEntry(QuestSteps.Duel, 0, 1, "A")],
        }, "ED 52 00 02 01 02 01 0D 00 14 00 4C 6F 62 6F 73 z28 04 00 00 01 00 41 z32", false),
        ["QuestSteps (none)"] = new(new QuestSteps { Index = 5 }, "ED 06 00 05 00 00", false),
        ["QuestStepsAsk"] = new(new QuestStepsAsk(), "ED 00"),

        // ---- the page of the quest window (0xEE, UTF-8): head, body with the tokens of the marks, a step, the prizes
        ["QuestPage"] = new(new QuestPage
        {
            Index = 5, State = QuestPage.Running, Page = 1, Pages = 2, QuestId = "ab", Level = 20, Title = "Cão", Speaker = "S",
            Body = [0x41, 0x03, 0x42, 0x03], Steps = [new QuestPageStep(1, 3, 20, "Wolves", "")], Experience = 100, Yang = 200, Choose = true,
            Items = [new QuestPageItem(70038, 1, true, 1, 0)],
        }, "EE CE 00 05 00 01 01 02 61 62 z31 14 00 43 C3 A3 6F z29 53 z32 04 00 41 03 42 03 01 01 03 00 14 00 57 6F 6C 76 65 73 z27 z33 64 00 00 00 C8 00 00 00 01 01 96 11 01 00 01 00 01 01 00", false),
        ["QuestPage (nothing asked, no prize)"] = new(new QuestPage { Index = 1, State = QuestPage.Offered, Page = 1, Pages = 1, QuestId = "q" },
            "EE 7A 00 01 00 00 01 01 71 z32 00 00 z33 z33 z13", false),
        // ---- the frame of the notices (kind 1: a duel, 35 bytes of payload)
        ["Notice (duel asked you)"] = new(Notice.Duel(Notice.AskedYou, 5, "Ana", 20, 2, 30, 0),
            "EF 27 00 01 01 05 00 00 00 41 6E 61 z22 14 00 02 1E 00", false),
        ["Notice (duel ended, started)"] = new(Notice.Duel(Notice.Ended, 5, "Ana", 20, 2, 0, 6),
            "EF 27 00 01 03 05 00 00 00 41 6E 61 z22 14 00 02 00 06", false),
        ["Notice (arena called, 2 against 2)"] = new(Notice.Arena(2, 2, 30, (2, 55), (6, 60), 0, 0, 0, 3),
            "EF 12 00 03 02 02 1E 00 02 37 00 06 3C 00 00 00 00 03", false),
        ["Notice (arena in the match)"] = new(Notice.Arena(3, 1, 0, (0, 0), (0, 0), 2, 1, 0, 3),
            "EF 12 00 03 03 01 00 00 00 00 00 00 00 00 02 01 00 03", false),
        ["Notice (dungeon in)"] = new(Notice.Dungeon(true, "cave", 2), "EF 27 00 04 01 63 61 76 65 z29 02", false),
        ["Notice (dungeon out)"] = new(Notice.Dungeon(false, "", 0), "EF 27 00 04 00 z33 00", false),
        ["Notice (party places, one member)"] = new(Notice.PartyPlaces(PlacesOf(5, 100, 200)), "EF 12 00 05 01 0C 05 00 00 00 64 00 00 00 C8 00 00 00", false),
        ["Notice (arena info)"] = new(Notice.ArenaInfo(1, 0, 0, 65535, 2, 1210, 7, 90, 3, 12, 8, 3, 1, 0, 0, 0, 2, (1260, 1410), (840, 1140)),
            "EF 2A 00 06 01 00 00 00 FF FF 02 BA 04 00 00 07 00 5A 00 03 0C 00 08 00 03 00 01 00 00 00 00 02 EC 04 82 05 48 03 74 04 00 00", false),
        ["Notice (arena info, season closed, no last match)"] = new(Notice.ArenaInfo(1, 0, 0, 65535, 0, 1000, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, (1260, 1410), (840, 1140), null, 2),
            "EF 2A 00 06 01 00 00 00 FF FF 00 E8 03 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 EC 04 82 05 48 03 74 04 00 02", false),
        ["Notice (arena info, a streak and one last match)"] = new(
            Notice.ArenaInfo(1, 0, 0, 65535, 2, 1210, 7, 90, 3, 12, 8, 3, 1, 3, 5, 0, 2, (1260, 1410), (840, 1140), [("Bruno", 70, 1, -16, 1000)], 1),
            "EF 4C 00 06 01 00 00 00 FF FF 02 BA 04 00 00 07 00 5A 00 03 0C 00 08 00 03 00 01 00 03 05 00 02 EC 04 82 05 48 03 74 04 01 21 42 72 75 6E 6F z20 46 01 F0 FF E8 03 00 00 01", false),
        ["Notice (arena ranking, one row)"] = new(Notice.ArenaRanking(2, 1, 0, 1, 1, 0, 1000, [(1, "Ana", 80, 1500, 3, "Guild")]),
            "EF 3D 00 07 02 01 00 01 01 2D 00 00 E8 03 00 00 01 00 41 6E 61 z22 50 DC 05 00 00 03 47 75 69 6C 64 z7", false),
        ["Notice (a kind of no payload)"] = new(new Notice { Kind = Notice.KindSkillPathOpen }, "EF 04 00 02", false),
        ["QuestInfo (end)"] = new(new QuestInfo { Index = 5, Begin = false }, "51 07 00 05 00 01 00", false),

        // ---- the arrow and the places of a quest (QM-07; TargetUpdate is 14 bytes, the last one reserved)
        ["TargetCreate (place)"] = new(new TargetCreate { Id = 0x01020304, Name = "Ana", Type = TargetCreate.Place },
            "7D 04 03 02 01 41 6E 61 z30 00 00 00 00 01", false),
        ["TargetCreate (character)"] = new(new TargetCreate { Id = 5, Name = "Guard", Vid = 0x0A0B0C0D, Type = TargetCreate.Character },
            "7D 05 00 00 00 47 75 61 72 64 z28 0D 0C 0B 0A 02", false),
        ["TargetUpdate"] = new(new TargetUpdate { Id = 5, X = 0x01020304, Y = 0x0A0B0C0D },
            "7B 05 00 00 00 04 03 02 01 0D 0C 0B 0A 00", false),
        ["TargetDelete"] = new(new TargetDelete { Id = 0x01020304 }, "7C 04 03 02 01", false),

        // ---- private shops (S2-62)
        ["MyShopBuild"] = new(new MyShopBuild { Sign = "Shop", Days = 1, Items = TwoItems() },
            "37 53 68 6F 70 z29 02 01 " +
            "64 00 00 00 05 01 03 00 E8 03 00 00 01 00 00 00 00 " +
            "C8 00 00 00 01 01 02 01 10 00 00 00 00 00 00 00 01 00"),
        ["MyShopBuild (no items)"] = new(new MyShopBuild { Sign = "Shop" }, "37 53 68 6F 70 z29 00 00 00"),
        ["PrivateShopSearch"] = new(new PrivateShopSearch
        {
            Job = 1, MaskType = 2, MaskSub = 3, MinRefine = 4, MaxRefine = 5, MinLevel = 6, MaxLevel = 7,
            MinGold = 8, MaxGold = 9, ItemName = "Sword", MinCheque = 10, MaxCheque = 11
        }, "D8 01 02 03 00 00 00 04 00 00 00 05 00 00 00 06 00 00 00 07 00 00 00 08 00 00 00 09 00 00 00 " +
           "53 77 6F 72 64 z20 0A 00 00 00 0B 00 00 00 00"),
        ["PrivateShopSearchClose"] = new(new PrivateShopSearchClose(), "D9 00"),
        ["PrivateShopSearchBuy"] = new(new PrivateShopSearchBuy { Position = 3, ShopPid = 0x01020304 }, "DA 03 04 03 02 01 00"),
        // ---- the market window (ours: headers 0xE0 to 0xE4, not used by the original client)
        ["MarketAct"] = new(new MarketAct { Request = 1, Kind = 2, Number = 0x01020304, Price = 1000, Cell = 5, Days = 1 },
            "E0 01 00 00 00 02 04 03 02 01 E8 03 00 00 05 00 01 00"),
        ["MarketQuote"] = new(new MarketQuote { Request = 7, Number = 0x01020304 }, "E1 07 00 00 00 04 03 02 01 00"),
        ["MarketSearch"] = new(new MarketSearch
        {
            Request = 1, Page = 2, Job = 1, ItemType = 3, ItemSubtype = 4, MinLevel = 5, MaxLevel = 6, MinPrice = 7, MaxPrice = 8, ItemName = "Sw"
        }, "E2 01 00 00 00 02 00 01 03 04 05 06 07 00 00 00 08 00 00 00 53 77 z23 00"),
        ["MarketSearch (defaults)"] = new(new MarketSearch(),
            "E2 00 00 00 00 00 00 FF FF FF 00 FF 00 00 00 00 FF FF FF FF z25 00"),
        ["MarketOwn"] = new(new MarketOwn { Request = 5, Kind = 2 }, "E3 05 00 00 00 02 00"),
        ["MarketOpen"] = new(new MarketOpen { Request = 9 }, "E4 09 00 00 00 00"),
        ["MarketReply"] = new(new MarketReply { Request = 1, Code = 4, Ok = 1, Number = 0x01020304 }, "E0 01 00 00 00 04 00 01 04 03 02 01", false),
        ["MarketQuoteResult"] = new(new MarketQuoteResult
        {
            Request = 1, Number = 2, Price = 1000, Fee = 40, Open = 1, ToBox = 0, Usual = 900, Count = 1
        }, "E1 01 00 00 00 02 00 00 00 E8 03 00 00 28 00 00 00 01 00 84 03 00 00 01", false),
        ["MarketStatus"] = new(new MarketStatus
        {
            Request = 1, Listings = 3, MaxListings = 20, Things = 9, MaxThings = 40, ListedToday = 5, MaxListedToday = 40,
            PurchasesLeftToday = 25, YangLeftToday = 4_000_000_000, BoxYang = 500, WaitSeconds = 2, Enabled = 1
        }, "E3 01 00 00 00 03 14 09 28 05 00 28 00 19 00 00 28 6B EE 00 00 00 00 F4 01 00 00 00 00 00 00 02 01", false),
        ["MarketPage (empty)"] = new(new MarketPage { Request = 1, Kind = 1, Page = 0, Pages = 1 }, "E2 0C 00 01 00 00 00 01 00 00 01 00", false),
        ["MarketPage"] = new(new MarketPage
        {
            Request = 1, Kind = 1, Page = 0, Pages = 1,
            Entries =
            [
                new MarketEntry { Number = 1, ItemId = 100, Count = 2, Price = 1000, Unit = 500, Usual = 400, Seconds = 60, Flags = 1, Seller = "Ana" }
            ]
        }, "E2 60 00 01 00 00 00 01 00 00 01 00 " +
           "01 00 00 00 64 00 00 00 02 E8 03 00 00 F4 01 00 00 90 01 00 00 3C 00 00 00 01 41 6E 61 z22 z12 z21", false),
        ["ShopSign"] = new(new ShopSign { Vid = 0x01020304, Sign = "Shop" }, "27 04 03 02 01 53 68 6F 70 z29", false),
        ["PrivateShopSearchOpen"] = new(new PrivateShopSearchOpen(), "D9", false),
        ["PrivateShopSearchResult"] = new(new PrivateShopSearchResult
        {
            Entries =
            [
                new PrivateShopSearchEntry
                {
                    ItemId = 100, Price = 1000, Cheque = 1, Count = 2, DisplayPosition = 3, Seller = "Ana", ShopPid = 0x01020304
                }
            ]
        }, "D8 4F 00 " + ShopItemBytes + " 41 6E 61 z22 04 03 02 01", false),
        ["PrivateShopSearchResult (empty)"] = new(new PrivateShopSearchResult(), "D8 03 00", false),
        ["ShopEnd"] = new(new ShopEnd(), "26 04 00 01", false),
        ["ShopUpdateItem"] = new(new ShopUpdateItem { Position = 4, Item = AShopItem() }, "26 34 00 02 04 " + ShopItemBytes, false),
        ["ShopUpdatePrice"] = new(new ShopUpdatePrice { Gold = 1000 }, "26 08 00 03 E8 03 00 00", false),
        ["ShopOk"] = new(new ShopOk(), "26 04 00 04", false),
        ["GuildWarState"] = new(new GuildWarState { Guild = 0x01020304, Enemy = 0x05060708, Type = 0, Phase = GuildWarPhase.OnWar },
            "4B 0E 00 0F 04 03 02 01 08 07 06 05 00 06", false),
        ["GuildMemberGrade"] = new(new GuildMemberGradePacket { PlayerId = 0x01020304, Grade = 5 }, "4B 09 00 0B 04 03 02 01 05", false),
        ["GuildWarPoint"] = new(new GuildWarPoint { Gaining = 0x01020304, Other = 0x05060708, Points = -2 },
            "4B 10 00 13 04 03 02 01 08 07 06 05 FE FF FF FF", false),
        // TPacketGCGuild sub 12: points free, 12 levels (place = id - 151), spirit now, spirit most; 21 bytes
        ["GuildSkillList"] = new(new GuildSkillList { Points = 3, Levels = [0, 1, 2, 3, 4, 5, 7, 0, 0, 0, 0, 0], Spirit = 0x012C, SpiritMax = 0x08FC },
            "4B 15 00 0C 03 00 01 02 03 04 05 07 00 00 00 00 00 2C 01 FC 08", false),
        ["GuildWarList"] = new(new GuildWarList { Pairs = [new GuildWarPair { First = 1, Second = 2 }, new GuildWarPair { First = 3, Second = 4 }] },
            "4B 14 00 11 01 00 00 00 02 00 00 00 03 00 00 00 04 00 00 00", false),
        ["GuildWarEndList"] = new(new GuildWarEndList { Pairs = [new GuildWarPair { First = 1, Second = 2 }] },
            "4B 0C 00 12 01 00 00 00 02 00 00 00", false),
        ["PartyFinderReply"] = new(new PartyFinderReply { Request = 0x01020304, Code = 102, Ok = 0, Number = 0 }, "E8 04 03 02 01 66 00 00 00 00 00 00", false),
        ["PartyFinderTargets"] = new(new PartyFinderTargets
        {
            Request = 0x01020304, Part = 1, Parts = 1,
            Entries = [new FinderTargetEntry
            {
                Number = 1, Kind = 2, Id = "Map", Monster = 0x0A0B0C0D, Difficulty = 0, MinLevel = 5, MaxLevel = 6, MinPlayers = 1, MaxPlayers = 8,
                ComesBackMin = 300, ComesBackMax = 600, Parties = 3, DropsVersion = 0, State = 1, MayEnterIn = 0x0102
            }]
        }, "E9 46 00 04 03 02 01 01 01  01 00 02 4D 61 70 z30 0D 0C 0B 0A 00 05 06 01 08 2C 01 00 00 58 02 00 00 03 00 00 00 00 01 02 01", false),
        // a kind a client does not know (a new category): read like the others
        ["PartyFinderTargets (unknown kind)"] = new(new PartyFinderTargets { Request = 1, Part = 0, Parts = 1, Entries = [new FinderTargetEntry { Number = 7, Kind = 9, Id = "x" }] },
            "E9 46 00 01 00 00 00 00 01  07 00 09 78 z32 z4 00 z2 z2 z8 00 z4 00 z2", false),
        ["PartyFinderParties"] = new(new PartyFinderParties
        {
            Request = 0x01020304, Target = 10, Page = 1, Pages = 2,
            Entries = [new FinderPartyEntry
            {
                Number = 0x01020304, Offline = 2,
                Members = [new() { Name = "Ana", Class = 3, Level = 40 }, new() { Class = 1, Level = 20 }, new(), new(), new(), new(), new(), new()]
            }]
        }, "EA E8 00 04 03 02 01 0A 00 01 02  04 03 02 01 02 41 6E 61 z22 03 28 z25 01 14 z162", false),
        ["PartyFinderDrops"] = new(new PartyFinderDrops
        {
            Request = 0x01020304, Target = 10, Version = 0, Level = 40, Part = 1, Parts = 1,
            Rows = [new FinderDropEntry { Monster = 0x0A0B0C0D, Item = 100, Count = 2, Chance = 10000, Rule = 2, FromLevel = 15 }]
        }, "EB 22 00 04 03 02 01 0A 00 00 00 00 00 28 01 01  0D 0C 0B 0A 64 00 00 00 02 00 00 00 10 27 00 00 02 0F", false),
        ["PartyFinderMine"] = new(new PartyFinderMine
        {
            Request = 0x01020304, Listing = 0x05060708, Target = 10, OwnAsk = 0,
            Entries = [new FinderMineEntry { Kind = 0, Number = 0, Name = "Ana", Class = 3, Level = 40 }, new FinderMineEntry { Kind = 2, Number = 0x0A0B0C0D, Name = "Rui", Class = 1, Level = 20 }]
        }, "EC 51 00 04 03 02 01 08 07 06 05 0A 00 00 00 00 00  00 00 00 00 00 41 6E 61 z22 03 28  02 0D 0C 0B 0A 52 75 69 z22 01 14", false),
        ["ShopSoldOut"] = new(new ShopSoldOut(), "26 04 00 06", false),
        ["ShopInvalidPos"] = new(new ShopInvalidPos(), "26 04 00 08", false),
        ["ShopNotEnoughCheque"] = new(new ShopNotEnoughCheque(), "26 04 00 0C", false),
        ["ShopNotEnoughMoneyCheque"] = new(new ShopNotEnoughMoneyCheque(), "26 04 00 0D", false),
    };

    public static TheoryData<string> Names() => [.. Cases.Keys];

    [Theory]
    [MemberData(nameof(Names))]
    public void WireBytes_AreThoseOfTheClientStruct(string name)
    {
        var wire = Cases[name];
        var expected = Hex(wire.Bytes);
        // a client packet carries the sequence byte after the packet body: the server writes the slot, the client fills it
        wire.Packet.GetSize().Should().Be((ushort)expected.Length);

        var bytes = new byte[expected.Length];
        wire.Packet.Serialize(bytes);

        bytes.Should().Equal(expected);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task ReaderReadsThePacketAndTheNextOneAsync(string name)
    {
        var wire = Cases[name];
        var direction = wire.FromClient ? EDirection.INCOMING : EDirection.OUTGOING;
        // what follows: a packet each side defines, so a size that is off loses it
        var next = wire.FromClient ? Hex("1C 01 00") : Hex("57");
        using var stream = new MemoryStream([.. Hex(wire.Bytes), .. next]);

        var results = await NetworkingTests.GetReader(4096, ProtocolPackets.Game(direction))
            .EnumerateAsync(stream, TestContext.Current.CancellationToken)
            .ToArrayAsync(cancellationToken: TestContext.Current.CancellationToken);

        results.Should().HaveCount(2);
        results[0].Should().BeOfType(wire.Packet.GetType());
        if (wire.Packet.GetType().GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public).Length > 0) // a packet of a header alone has nothing to compare
        {
            results[0].Should().BeEquivalentTo((object)wire.Packet);
        }

        results[1].Should().BeOfType(wire.FromClient ? typeof(CharacterPosition) : typeof(SafeboxWrongPassword));
        stream.Position.Should().Be(stream.Length);
    }

    [Fact]
    public void ANotice_IsRefusedWhereItIsBuilt_WhenTheFrameWouldPass512Bytes()
    {
        Notice.Create(9, new byte[Notice.MaxSize - 4]).GetSize().Should().Be(Notice.MaxSize);
        var tooBig = () => Notice.Create(9, new byte[Notice.MaxSize - 3]);
        tooBig.Should().Throw<ArgumentException>();
    }

    /// <summary>The ranking row grew by the class and the guild (45 bytes): 11 full rows are a frame under 512 bytes, a twelfth is refused where it is built</summary>
    [Fact]
    public void TheArenaRanking_ElevenFullRowsFit_AGuildNameIsCutOnTwelveCharacters()
    {
        Notice.ArenaRowsPerFrame.Should().Be(11);
        var rows = Enumerable.Range(1, 11).Select(i => ((ushort)i, new string('N', 24), (byte)99, 4_000_000_000u, (byte)7, "A guild name of fourteen")).ToList();
        var full = Notice.ArenaRanking(1, 0, 0, 1, 11, 5, 1500, rows);
        full.GetSize().Should().Be(4 + 12 + 11 * 45).And.BeLessThan(512);
        var bytes = new byte[full.GetSize()];
        full.Serialize(bytes);
        bytes.AsSpan(4 + 12 + 33, 12).ToArray().Should().Equal("A guild name"u8.ToArray(), "cut on a character, with no end mark");
        bytes[4 + 12 + 32].Should().Be(7, "the class");
        var tooMany = () => Notice.ArenaRanking(1, 0, 0, 1, 12, 5, 1500, [.. rows, rows[0]]);
        tooMany.Should().Throw<ArgumentException>();
    }

    /// <summary>The ten last matches and the rest of the info are one frame well under 512 bytes</summary>
    [Fact]
    public void TheArenaInfo_WithTenLastMatches_IsOneFrameUnder512()
    {
        var last = Enumerable.Range(0, 10).Select(i => (new string('M', 24), (byte)99, (byte)2, (short)-1000, 4_000_000_000u)).ToList();
        var info = Notice.ArenaInfo(2, 1, 0, 65535, 6, 4_000_000_000u, 100, 0, 0, 65535, 65535, 65535, 65535, 255, 255, 2, 2, (1439, 1439), (1439, 1439), last);
        info.GetSize().Should().Be(4 + Notice.ArenaInfoPayloadSize + 1 + 10 * 33 + 1).And.BeLessThan(512);
    }

    /// <summary>The season state is the last byte: at 37 with no last match, after the rows with some; an older client that reads the fields it knows reads the same bytes as before</summary>
    [Fact]
    public void TheArenaInfo_SeasonStateIsTheLastByte_AndTheFieldsBeforeItAreThoseOfTheOlderFrame()
    {
        Notice Info(byte state, IReadOnlyList<(string, byte, byte, short, uint)>? last) =>
            Notice.ArenaInfo(1, 0, 0, 65535, 2, 1210, 7, 90, 3, 12, 8, 3, 1, 3, 5, 0, 2, (1260, 1410), (840, 1140), last, state);
        var none = Info(2, null).Payload.ToArray();
        none.Length.Should().Be(Notice.ArenaInfoPayloadSize + 1);
        (none[36], none[37]).Should().Be(((byte)0, (byte)2), "no last match: the state is at 37");
        var some = Info(1, [("Bruno", 70, 1, -16, 1000)]).Payload.ToArray();
        (some[36], some[37], some[38 + 33]).Should().Be(((byte)1, (byte)33, (byte)1), "one last match: the state is after the row, at 38 + 33");
        some.Length.Should().Be(38 + 33 + 1);
        some.AsSpan(0, 36).ToArray().Should().Equal(none.AsSpan(0, 36).ToArray(), "what an older client reads is the same");
        Info(0, null).Payload.ToArray()[37].Should().Be(0, "not told");
    }

    [Fact]
    public void GuildNewsAdd_ATextOfMoreThanOneByteOfLength_CannotBeWritten()
    {
        var packet = new GuildNewsAddPacket { Message = new string('x', 256) };

        packet.Invoking(p => p.GetSize()).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task GuildNewsAdd_ATextOverTheServerLimit_IsReadAsSentAsync()
    {
        // the limit of 50 is the handler's to enforce (it closes the connection), not the reader's
        var text = new string('y', 51);
        var bytes = new byte[new GuildNewsAddPacket { Message = text }.GetSize()];
        new GuildNewsAddPacket { Message = text }.Serialize(bytes);
        using var stream = new MemoryStream(bytes);

        var results = await NetworkingTests.GetReader(4096, ProtocolPackets.Game(EDirection.INCOMING))
            .EnumerateAsync(stream, TestContext.Current.CancellationToken)
            .ToArrayAsync(cancellationToken: TestContext.Current.CancellationToken);

        results.Should().ContainSingle().Which.Should().BeOfType<GuildNewsAddPacket>().Which.Message.Should().Be(text);
    }

    [Fact]
    public async Task GuildNewsAdd_ReadsBackThroughTheStreamDeserializerAsync()
    {
        var packet = new GuildNewsAddPacket { Message = "Ol\u00e1 guild" };
        var bytes = new byte[packet.GetSize()];
        packet.Serialize(bytes);

        // header, sub header and sequence byte are the reader's: the deserializer gets what is between
        var body = bytes[2..^1];
        GuildNewsAddPacket.Deserialize(body).Message.Should().Be(packet.Message);
        ((GuildNewsAddPacket)await GuildNewsAddPacket.DeserializeFromStreamAsync(new MemoryStream(body))).Message.Should().Be(packet.Message);
    }

    [Fact]
    public void EveryCase_IsAPacketOfTheProtocol_WithTheHeaderOfItsBytes()
    {
        foreach (var (name, wire) in Cases)
        {
            var type = wire.Packet.GetType();
            ProtocolPackets.Game(wire.FromClient ? EDirection.INCOMING : EDirection.OUTGOING).Should().Contain(type, name);
            ((byte)type.GetProperty(nameof(IPacketSerializable.Header))!.GetValue(null)!).Should().Be(Hex(wire.Bytes)[0], name);
        }
    }

    [Fact]
    public async Task MyShopWithMoreItemsThanAPacketHolds_ClosesTheConnectionAsync()
    {
        // 255 items of 17 bytes do not fit the packet buffer: the reader stops, as for any size it cannot honour
        using var stream = new MemoryStream([.. Hex("37 z33 FF 00"), .. new byte[255 * 17 + 1], .. Hex("1C 01 00")]);

        var results = await NetworkingTests.GetReader(4096, ProtocolPackets.Game(EDirection.INCOMING))
            .EnumerateAsync(stream, TestContext.Current.CancellationToken)
            .ToArrayAsync(cancellationToken: TestContext.Current.CancellationToken);

        results.Should().BeEmpty();
    }

    [Fact]
    public async Task MessengerNameLongerThanTheClientKeeps_ClosesTheConnectionAsync()
    {
        // a friend of 30 characters in a list: the client keeps 24, so the packet is not one it sent
        using var stream = new MemoryStream(Hex("4A 24 00 01 1E " + string.Join(' ', Enumerable.Repeat("41", 30))));

        var results = await NetworkingTests.GetReader(4096, ProtocolPackets.Game(EDirection.OUTGOING))
            .EnumerateAsync(stream, TestContext.Current.CancellationToken)
            .ToArrayAsync(cancellationToken: TestContext.Current.CancellationToken);

        results.Should().BeEmpty();
    }

    [Fact]
    public async Task UnknownSubHeaderOfADefinedHeader_StillClosesTheConnectionAsync()
    {
        // messenger sub headers are 0, 1 and 2: a 7 is nothing the client sends
        using var stream = new MemoryStream(Hex("43 07 04 03 02 01 00 1C 01 00"));

        var results = await NetworkingTests.GetReader(4096, ProtocolPackets.Game(EDirection.INCOMING))
            .EnumerateAsync(stream, TestContext.Current.CancellationToken)
            .ToArrayAsync(cancellationToken: TestContext.Current.CancellationToken);

        results.Should().BeEmpty();
    }
}
