using System.Security.Cryptography;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.Game.Extensions;
using Pallasite.Game.PacketHandlers.Game;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

namespace Pallasite.Game.Alchemist;

/// <summary>The piece as he saw it at the question: the number (the upgrade is in it), the stones and the bonuses</summary>
internal sealed class AskedPiece
{
    private readonly uint _itemId;
    private readonly int[] _sockets;
    private readonly ItemAttribute[] _attributes;

    private AskedPiece(ItemInstance piece) => (Id, _itemId, _sockets, _attributes) = (piece.Id, piece.ItemId, [.. piece.Sockets], [.. piece.Attributes]);

    public Guid Id { get; }

    public static AskedPiece Of(ItemInstance piece) => new(piece);

    public bool IsStill(ItemInstance piece) =>
        piece.ItemId == _itemId && piece.Sockets.AsSpan().SequenceEqual(_sockets) && piece.Attributes.AsSpan().SequenceEqual(_attributes);
}

/// <summary>
/// The Alchemist takes old pieces for Energy Fragments (docs/design/alchemist.md): the file, the checks and the exchange. The question is in
/// <see cref="Quest.AlchemistQuest"/>. All on the tick; the client only names a cell.
/// </summary>
public sealed class AlchemistService(ILogger<AlchemistService> logger, IFileProvider files, IItemManager items) : ILoadable
{
    internal AlchemistFile File { get; private set; } = new();

    /// <summary>For tests: the file that was read, instead of the data folder</summary>
    internal void Set(AlchemistFile file) => File = file;

    /// <summary>For tests: the draw (min, max exclusive), instead of the secure one</summary>
    internal Func<int, int, int>? Roller { get; set; }

    public async Task LoadAsync(CancellationToken token = default)
    {
        var info = files.GetFileInfo("alchemist.json");
        if (!info.Exists) return;
        string text;
        try
        {
            await using var stream = info.CreateReadStream();
            using var reader = new StreamReader(stream);
            text = await reader.ReadToEndAsync(token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new FatalLoadException($"alchemist.json: the file cannot be read: {e.Message}");
        }

        if (!AlchemistFile.TryParse(text, out var file, out var error)) throw new FatalLoadException($"alchemist.json: {error}");
        Set(file);
        logger.LogInformation("Alchemist: {Npcs} persons, {Bands} bands", file.Npcs.Count, file.Bands.Count);
    }

    /// <summary>What only the loaded server can say: the fragment and the persons are in the tables; a keeper that sells a piece he takes is warned about</summary>
    internal void Validate(IMonsterManager monsters, IEnumerable<ShopMonsterInfo> shops)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(shops);
        if (File.Npcs.Count == 0) return;
        if (items.GetItem(File.Fragment) is not { } fragment) throw new FatalLoadException($"alchemist.json: the fragment {File.Fragment} is not an item of the table");
        if (File.Amounts.Max() > Inventory.MostInOnePlace(fragment.Flags))
            throw new FatalLoadException($"alchemist.json: an amount is more than one stack of the item {File.Fragment} holds");
        foreach (var npc in File.Npcs)
        {
            if (monsters.GetMonster(npc) is null) throw new FatalLoadException($"alchemist.json: the NPC {npc} is not a monster of the table");
        }

        foreach (var (npc, item, yang) in AlchemistRules.CheapFragments(File, shops, items.GetItem))
        {
            logger.LogWarning("alchemist.json: the keeper {Npc} sells the item {Item}, which the Alchemist takes: a fragment would cost {Yang} yang", npc, item, yang);
        }
    }

    /// <summary>Every check of the server, before the question and again after the answer; false and a line to him otherwise</summary>
    internal bool MayTake(PlayerEntity p, ItemInstance piece)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(piece);
        // Activity.Sort: both mean "his own bag, nobody else in it"; if sorting is ever loosened, the Alchemist needs an activity of his own
        if (p.WhyNot(Activity.Sort) is { } why)
        {
            if (why.Text is { } text) p.SendText(text);
            return false;
        }

        if (p.GetPoint(EPoint.LEVEL) < File.PlayerLevel) return Refuse(p, Texts.Dismantle.TooLow, File.PlayerLevel);

        // in his bag: not worn, not dropped, not given away, not held
        if (piece.PlayerId != p.Player.Id || piece.Window != WindowType.INVENTORY || piece.Position >= p.Bag.Size ||
            !ReferenceEquals(p.Bag.GetItem((ushort)piece.Position), piece) || p.IsHeld(piece))
        {
            return Refuse(p, Texts.Digging.Busy);
        }

        if (items.GetItem(piece.ItemId) is not { } proto || piece.Count != 1 || !AlchemistRules.IsKind(proto) ||
            AlchemistRules.BandOf(File, AlchemistRules.LevelOf(proto)) is null)
        {
            return Refuse(p, Texts.Dismantle.NotThis, File.Bands[0].FromLevel);
        }

        if (piece.Bound || (proto.AntiFlags & WayOut.Trade) != 0) return Refuse(p, Texts.Dismantle.Bound);

        // room for the most he may give, before the roll; the cells of the piece are still taken
        if (!p.HasRoomFor(items.CreateItem(items.GetItem(File.Fragment)!, (byte)File.Amounts.Max()))) return Refuse(p, Texts.Dismantle.NoRoom);
        return true;
    }

    private static bool Refuse(PlayerEntity p, Text text, params object[] args)
    {
        p.SendText(text, args);
        return false;
    }

    /// <summary>
    /// The answer was yes: the person (still on the map where the piece was given, and in reach) and the piece (by its id) are looked at again, then one roll, and in one
    /// write unit the piece goes and the fragments come. A refused write leaves the piece. A piece that is not as it was at the question is refused.
    /// </summary>
    internal async Task DismantleAsync(PlayerEntity p, uint npc, IMap map, AskedPiece asked)
    {
        ArgumentNullException.ThrowIfNull(p);
        var near = ReferenceEquals(p.Map, map) && p.NearbyEntities.Any(e => e is MonsterEntity && e.EntityClass == npc && ReferenceEquals(e.Map, map) &&
                                                                           p.DistanceTo(e) <= ItemGiveHandler.GIVE_MAX_DISTANCE);
        var piece = p.Inventory.Items.FirstOrDefault(i => i.Id == asked.Id);
        if (!near || piece is null || !asked.IsStill(piece))
        {
            p.SendText(Texts.Digging.Busy);
            return;
        }

        if (MayTake(p, piece)) await ExchangeAsync(p, piece);
    }

    /// <summary>The roll and the write of a piece that passed every check; no await between the checks and the unit</summary>
    internal async Task ExchangeAsync(PlayerEntity p, ItemInstance piece)
    {
        var band = AlchemistRules.BandOf(File, AlchemistRules.LevelOf(items.GetItem(piece.ItemId)!))!;
        var amount = AlchemistRules.Amount(File, band, Roller?.Invoke(0, 100) ?? RandomNumberGenerator.GetInt32(0, 100));
        ItemInstance[] made = amount > 0 ? [items.CreateItem(items.GetItem(File.Fragment)!, (byte)amount)] : [];
        PlayerEntity.Granted granted;
        using (var move = MoveScope.BeginWithLines(MoveReason.Dismantled))
        {
            try
            {
                granted = await p.GrantAsync(new PlayerEntity.Grant(made, Spend: piece));
            }
            catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
            {
                p.SendText(Texts.Digging.NotSaved); // the unit was refused: the piece is back, he is told, and the session ends as for every refused grant
                throw;
            }
        }

        if (p.LeftTheGame) return; // nobody is there to read it

        if (!granted.Done)
        {
            p.SendText(granted.Outcome == PlayerEntity.GrantOutcome.NoSpace ? Texts.Dismantle.NoRoom : Texts.Digging.Busy);
            return;
        }

        if (amount > 0) p.SendText(Texts.Dismantle.Got, amount);
        else p.SendText(Texts.Dismantle.Failed);
    }
}
