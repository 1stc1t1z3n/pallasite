using Pallasite.API.Packets.Finder;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.PartyFinding;

/// <summary>What the finder knows, as the packets of PF-02 (docs/design/social/party-finder.md, section 6). Nothing here is sent to a connection that never sent one</summary>
internal static class FinderPackets
{
    /// <summary>Sends to a connection that sent a packet of the finder, and to no other</summary>
    public static void Send<T>(PlayerEntity player, T packet) where T : Pallasite.Networking.IPacketSerializable
    {
        if (player.Connection is GameConnection { KnowsNewerPackets: true } connection) connection.Send(packet);
    }

    /// <summary>An ask of this player ended: told without a question, with request 0</summary>
    public static void AskEnded(PlayerEntity player, FinderCode code) =>
        Send(player, new PartyFinderReply { Request = 0, Code = (ushort)code, Ok = (byte)(code == FinderCode.Ok ? 1 : 0), Number = 0 });

    /// <summary>Every target, in parts of 60 (at least one packet)</summary>
    public static void SendTargets(PlayerEntity player, PartyFinder finder, FinderPlayer me, uint request)
    {
        var targets = finder.Targets;
        var parts = Math.Max(1, (targets.Count + PartyFinderTargets.MaxEntries - 1) / PartyFinderTargets.MaxEntries);
        for (var part = 0; part < parts; part++)
        {
            var entries = targets.Skip(part * PartyFinderTargets.MaxEntries).Take(PartyFinderTargets.MaxEntries)
                .Select(t => Entry(t, me, (byte)Math.Min(byte.MaxValue, finder.Parties(me, t.Number).Count))).ToArray();
            Send(player, new PartyFinderTargets { Request = request, Part = (byte)part, Parts = (byte)parts, Entries = entries });
        }
    }

    private static FinderTargetEntry Entry(FinderTarget target, FinderPlayer me, byte parties)
    {
        var dungeon = target.Kind == TargetKind.Dungeon;
        return new FinderTargetEntry
        {
            Number = target.Number,
            Kind = (byte)target.Kind,
            Id = dungeon ? target.Id : target.Map,
            Monster = target.Monster,
            Difficulty = 0,
            MinLevel = dungeon ? target.MinLevel : target.Level,
            MaxLevel = dungeon ? target.MaxLevel : target.Level,
            MinPlayers = target.MinPlayers,
            MaxPlayers = target.MaxPlayers,
            ComesBackMin = (uint)Math.Max(0, target.RespawnMin),
            ComesBackMax = (uint)Math.Max(0, target.RespawnMax),
            Parties = parties,
            DropsVersion = 0,
            State = (byte)(dungeon && target.MaxLevel != 0 ? me.Level < target.MinLevel ? 1 : me.Level > target.MaxLevel ? 2 : 0 : 0),
            MayEnterIn = 0,
        };
    }

    /// <summary>One page of the parties of a target, as this player's kingdom sees them. False: there is no such page</summary>
    public static bool SendParties(PlayerEntity player, PartyFinder finder, FinderPlayer me, uint request, ushort target, byte page)
    {
        var views = finder.Parties(me, target);
        var pages = Math.Max(1, (views.Count + PartyFinderParties.PerPage - 1) / PartyFinderParties.PerPage);
        if (page >= pages) return false;
        var entries = views.Skip(page * PartyFinderParties.PerPage).Take(PartyFinderParties.PerPage).Select(Party).ToArray();
        Send(player, new PartyFinderParties { Request = request, Target = target, Page = page, Pages = (byte)pages, Entries = entries });
        return true;
    }

    private static FinderPartyEntry Party(PartyView view)
    {
        var entry = new FinderPartyEntry { Number = view.Number, Offline = view.Offline };
        for (var i = 0; i < view.Members.Count && i < entry.Members.Length; i++)
            entry.Members[i] = new FinderMember { Name = view.Members[i].Name ?? "", Class = view.Members[i].Class, Level = view.Members[i].Level };
        return entry;
    }

    /// <summary>The drops of a target at the level of who asks: one packet for each part of at most 200 rows (one empty part if there are none), or the code if there are none to give</summary>
    public static void SendDrops(PlayerEntity player, PartyFinder finder, uint request, ushort target, FinderPlayer me)
    {
        var (code, drops) = finder.DropsOf(me, target);
        if (code != FinderCode.Ok || drops is null)
        {
            Send(player, new PartyFinderReply { Request = request, Code = (ushort)code, Ok = 0, Number = 0 });
            return;
        }

        var parts = Math.Max(1, drops.Parts.Count);
        for (var part = 0; part < parts; part++)
        {
            var rows = part < drops.Parts.Count ? drops.Parts[part] : [];
            Send(player, new PartyFinderDrops
            {
                Request = request, Target = target, Version = 0, Level = drops.Level, Part = (byte)part, Parts = (byte)parts,
                Rows = [.. rows.Select(r => new FinderDropEntry { Monster = r.Monster, Item = r.Item, Count = r.Count, Chance = r.Chance, Rule = r.Rule, FromLevel = r.FromLevel })],
            });
        }
    }

    public static void SendMine(PlayerEntity player, PartyFinder finder, FinderPlayer me, uint request)
    {
        SendMine(player, finder.MineOf(me.Pid, me.Account), request);
    }

    public static void SendMine(PlayerEntity player, MineView mine, uint request)
    {
        Send(player, new PartyFinderMine
        {
            Request = request, Listing = mine.Listing, Target = mine.Target, OwnAsk = mine.OwnAsk,
            Entries = [.. mine.Lines.Select(l => new FinderMineEntry { Kind = l.Kind, Number = l.Number, Name = l.Name, Class = l.Class, Level = l.Level })],
        });
    }
}
