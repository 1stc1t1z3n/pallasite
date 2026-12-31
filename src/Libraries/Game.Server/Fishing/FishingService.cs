using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Core.Event;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.PlayerUtils;
using Pallasite.Game.Services;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

#pragma warning disable CA5394 // fishing draws are game draws from a seed, not secrets
namespace Pallasite.Game.Fishing;

/// <summary>
/// Fishing (docs/design/items/fishing.md): the cast, the bite, the pull, the rod and its training, the bait and the Fisherman's upgrade. It lives on the tick:
/// the server alone decides when the bite comes and what the pull is worth, from its own clock and the draw of the cast. The client only shows.
/// </summary>
public sealed class FishingService(ILogger<FishingService> logger, IOptions<GameOptions> gameOptions, IFileProvider files, IItemManager items, EventSystem events) : ILoadable
{
    /// <summary>The affect of a Fishing Marble: our number, the client only draws an icon for it</summary>
    internal const uint MarbleAffect = 560;

    /// <summary>The sockets of a rod: the training points, and the strength of the bait on it</summary>
    internal const int PointsSocket = 0, BaitSocket = 1;

    private FishingFile _file = new();
    private Random _random = new();

    private FishingOptions Options => gameOptions.Value.Fishing;

    internal FishingFile File => _file;

    /// <summary>Nothing can be caught without at least one rod, one bait and one place with a fish</summary>
    internal bool HasData => _file.Rods.Count > 0 && _file.Baits.Count > 0 && _file.Places.Count > 0;

    /// <summary>For tests: the file that was read, instead of the data folder</summary>
    internal void Set(FishingFile file) => _file = file;

    public async Task LoadAsync(CancellationToken token = default)
    {
        if (!Options.IsValid) throw new FatalLoadException("Game:Fishing: the times, the reach and the limits are out of their bounds (see docs/guide/configuration/fishing.md)");
        _random = new Random(Options.Seed); // used only with a fixed seed
        if (Options.Seed != 0) logger.LogWarning("Game:Fishing:Seed is {Seed}: a fixed seed makes every cast predictable. It is for tests only", Options.Seed);
        var info = files.GetFileInfo("fishing.json");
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
            throw new FatalLoadException($"fishing.json: the file cannot be read: {e.Message}");
        }

        if (!FishingFile.TryParse(text, out var file, out var error)) throw new FatalLoadException($"fishing.json: {error}");
        Set(file);
        logger.LogInformation("Fishing: {Rods} rods, {Baits} baits, {Fish} fish, {Places} places", file.Rods.Count, file.Baits.Count, file.Fish.Count, file.Places.Count);
    }

    /// <summary>What only the loaded server can say: every item number is an item of the table (a rod of the type rod), every map a map of the world</summary>
    internal void Validate(IWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        foreach (var rod in _file.Rods)
        {
            if (items.GetItem(rod) is not { } proto) throw new FatalLoadException($"fishing.json: the rod {rod} is not an item of the table");
            if (proto.Type != (byte)EItemType.ROD) throw new FatalLoadException($"fishing.json: the rod {rod} is not an item of the type rod");
        }

        foreach (var item in _file.Baits.Select(b => b.Item).Concat(_file.Fish.Select(f => f.Item)).Concat(_file.Marbles.Select(m => m.Item))
                     .Concat(_file.Grill.SelectMany(g => new[] { g.From, g.To })).Concat(_file.CampfireItem == 0 ? [] : [_file.CampfireItem]))
        {
            if (items.GetItem(item) is null) throw new FatalLoadException($"fishing.json: the item {item} is not an item of the table");
        }

        foreach (var row in _file.Grill)
        {
            var (from, to) = (items.GetItem(row.From)!, items.GetItem(row.To)!);
            if (Inventory.MostInOnePlace(to.Flags) < Inventory.MostInOnePlace(from.Flags))
            {
                throw new FatalLoadException($"fishing.json: the grilled item {row.To} stacks to {Inventory.MostInOnePlace(to.Flags)}, less than the fish {row.From} ({Inventory.MostInOnePlace(from.Flags)})");
            }
        }

        foreach (var map in _file.Places.SelectMany(p => p.Maps))
        {
            if (world.GetMapByName(map) is null) logger.LogWarning("fishing.json: the map {Map} is not a map of this process", map);
        }

        if (_file.Fisherman == 0 && _file.Rods.Count > 1) logger.LogWarning("fishing.json: there is no Fisherman, so no rod can be upgraded");
    }

    // ---- the packet

    /// <summary>The packet of the client: with a line out it is the pull (or the end of a cast that has had no bite), without one it is a cast</summary>
    internal async Task OnPacketAsync(PlayerEntity p, byte rotation)
    {
        if (p.Fishing is not null)
        {
            await PullAsync(p);
            return;
        }

        Cast(p, rotation);
    }

    // ---- the cast

    private void Cast(PlayerEntity p, byte rotation)
    {
        // every cast counts for the pace, refused or not; the text of a refusal is told once a second at most
        switch (p.FishingPace.Allow(p.Time, Options))
        {
            case CastPace.TooSoon:
                Refuse(p, Texts.Angling.TooSoon);
                return;
            case CastPace.TooMany:
                Refuse(p, Texts.Angling.TooMany);
                return;
        }

        if (p.RefuseInQuiz()) return;

        if (!Options.Enabled || !HasData)
        {
            Refuse(p, Texts.Angling.Disabled);
            return;
        }

        if (p.WhyNot(Activity.Fish) is { } why)
        {
            if (why.Text is { } text) Refuse(p, text);
            return;
        }

        if (p.GetPoint(EPoint.LEVEL) < Options.MinLevel)
        {
            Refuse(p, Texts.Angling.Level, Options.MinLevel);
            return;
        }

        var number = 0;
        if (p.Inventory.EquipmentWindow.Weapon is not { } rod || (number = _file.RodNumber(rod.ItemId)) <= 0)
        {
            Refuse(p, Texts.Angling.NoRod);
            return;
        }

        if (rod.Sockets[BaitSocket] <= 0)
        {
            Refuse(p, Texts.Angling.NoBait);
            return;
        }

        if (!WaterInFront(p, rotation))
        {
            Refuse(p, Texts.Angling.NoWater);
            return;
        }

        var place = p.Map is { } map ? _file.PlaceOf(map.Name) : null;
        var book = HasBook(p);
        if (place is null || place.ListFor(book).All(f => f.Weight == 0))
        {
            Refuse(p, Texts.Angling.NoFish); // the bait stays
            return;
        }

        var draw = CastDraw.Make(new Random(NextCastSeed()), Options, FishingRules.TotalWeight(place, book));
        var picked = FishingRules.Pick(place, draw.FishRoll, book);
        var now = p.Time.GetTimestamp();
        p.Fishing = new FishingSession
        {
            Rod = rod, RodNumber = number, Fish = picked is null ? null : _file.FishById(picked.Fish), Draw = draw, CastAt = now, Rotation = rotation,
            At = (p.PositionX, p.PositionY), Hp = p.GetPoint(EPoint.HP),
        };
        Tell(p, FishingEvent.Start, rotation, everybody: true);
    }

    private static void Refuse(PlayerEntity p, Text text, params object[] args)
    {
        if (p.FishingPace.MayTell(p.Time)) p.SendText(text, args);
    }

    /// <summary>The seed of one cast: a secure number, or, with a fixed <see cref="FishingOptions.Seed"/> (for tests), the next of its sequence</summary>
    private int NextCastSeed() => Options.Seed != 0 ? _random.Next() : RandomNumberGenerator.GetInt32(int.MaxValue);

    /// <summary>A roll from 0 to <paramref name="max"/> exclusive: secure, or from the fixed seed (for tests)</summary>
    private int Roll(int max) => Options.Seed != 0 ? _random.Next(max) : RandomNumberGenerator.GetInt32(max);

    /// <summary>
    /// There is water in front of the player, within reach: some point of the line he casts along, from <see cref="FishingOptions.NearMeters"/> to
    /// <see cref="FishingOptions.ReachMeters"/> away, has the water attribute of the map. Rotation in steps of 5 degrees as the client sends it, 0 up the map and
    /// clockwise; the line is also tried 5 degrees to each side, which is the rounding of the client.
    /// </summary>
    private static readonly int[] CastOffsets = [0, -1, 1];

    internal bool WaterInFront(PlayerEntity p, byte rotation)
    {
        if (p.Map is not Map map) return false;
        foreach (var offset in CastOffsets)
        {
            var angle = (rotation + offset) * 5 * Math.PI / 180;
            double dx = Math.Sin(angle), dy = Math.Cos(angle);
            for (var meters = Options.NearMeters * 2; meters <= Options.ReachMeters * 2; meters++) // every half meter
            {
                var x = p.PositionX + (int)Math.Round(dx * meters * 50);
                var y = p.PositionY + (int)Math.Round(dy * meters * 50);
                if (x >= 0 && y >= 0 && map.IsAttr(new Coordinates((uint)x, (uint)y), EMapAttributes.WATER)) return true;
            }
        }

        return false;
    }

    // ---- the tick

    /// <summary>
    /// The one question for the tick and the pull: the line is still valid when nothing is busy, he stands where he cast, his life did not fall (a hit), and the rod is
    /// still the one in his hand, his own, not held, with bait on it.
    /// </summary>
    private static bool LineIsValid(PlayerEntity p, FishingSession s) =>
        p.WhyNot(Activity.Fish) is null && (p.PositionX, p.PositionY) == s.At && p.GetPoint(EPoint.HP) >= s.Hp &&
        ReferenceEquals(p.Inventory.EquipmentWindow.Weapon, s.Rod) && s.Rod.PlayerId == p.Player.Id && !p.IsHeld(s.Rod) && s.Rod.Sockets[BaitSocket] > 0;

    /// <summary>Once a tick for a player with a line out: it ends when the line is not valid any more; then the bite and the end of the window</summary>
    internal void Tick(PlayerEntity p)
    {
        if (p.Fishing is not { } s) return;
        if (!LineIsValid(p, s))
        {
            Stop(p, s);
            return;
        }

        s.Hp = p.GetPoint(EPoint.HP);
        var now = p.Time.GetTimestamp();
        if (!s.Bitten)
        {
            if (p.Time.GetElapsedTime(s.CastAt, now) < s.Draw.BiteAfter) return;
            s.Bitten = true;
            s.BiteAt = now;
            // the float moves for the one who fishes only: the others see the pose and nothing of the timing
            p.Connection.Send(new FishingNotice { Event = FishingEvent.React, Info = p.Vid });
            // the Marble and the Book tell which fish bites (0: nothing), to the angler only
            if (HasBook(p) || p.HasAffect(MarbleAffect)) p.Connection.Send(new FishingNotice { Event = FishingEvent.Fish, Info = s.Fish?.Item ?? 0 });
            return;
        }

        if (p.Time.GetElapsedTime(s.BiteAt, now).TotalSeconds <= Options.PullWindowSeconds) return;
        try
        {
            Lose(p, s, trained: false, Texts.Angling.GotAway);
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            logger.LogWarning(e, "Fishing: the rod of {Player} could not be saved; it is as it was", p.Name); // Lose put it back and ended the line
        }
    }

    /// <summary>The line comes in with nothing: nothing is lost, the bait stays</summary>
    internal static void Stop(PlayerEntity p, FishingSession s)
    {
        if (!ReferenceEquals(p.Fishing, s)) return;
        p.Fishing = null;
        Tell(p, FishingEvent.Stop, 0, everybody: true);
    }

    // ---- the pull

    private async Task PullAsync(PlayerEntity p)
    {
        var s = p.Fishing!;
        if (!LineIsValid(p, s) || !s.Bitten)
        {
            Stop(p, s); // pulled before the bite, or the line was not valid any more (the rod left his hand...): stops, nothing lost
            return;
        }

        var since = p.Time.GetElapsedTime(s.BiteAt, p.Time.GetTimestamp());
        if (since.TotalSeconds > Options.PullWindowSeconds)
        {
            Lose(p, s, trained: false, Texts.Angling.GotAway);
            return;
        }

        var ok = s.Fish is { } fish &&
                 s.Draw.TimeRoll < FishingRules.TimeChance(fish.Timing, since, s.Draw.Shift) &&
                 s.Draw.StrengthRoll < FishingRules.StrengthChance(FishingRules.RodStrength(s.RodNumber) + s.Rod.Sockets[BaitSocket], fish.Difficulty);
        if (ok) await CatchAsync(p, s);
        else Lose(p, s, trained: true, Texts.Angling.GotAway);
    }

    /// <summary>The training of a pull made after a bite: the points the rod has after it, and the text to tell</summary>
    private (int Points, Text? Text, int Needed) Train(FishingSession s, bool trained)
    {
        var points = s.Rod.Sockets[PointsSocket];
        var needed = FishingRules.PointsNeeded(s.RodNumber);
        if (!trained || s.RodNumber >= FishingFile.MaxRods || s.RodNumber >= _file.Rods.Count || points >= needed) return (points, null, needed);
        if (s.Draw.TrainRoll % FishingRules.TrainOneIn(s.RodNumber) != 0) return (points, null, needed);
        points++;
        return (points, points >= needed ? Texts.Angling.TrainedFull : Texts.Angling.Trained, needed);
    }

    /// <summary>
    /// The fish got away, nothing bit, or it cannot be kept: the bait is gone, and a pull inside the window trains the rod. A refused unit (a database that
    /// refuses, a queue that stopped) puts the rod back as it was, ends the line and goes on. It is synchronous, and relies on that: after <c>GrantAsync</c>
    /// answered "no room" (which it does before any await) nothing changed in between.
    /// </summary>
    internal void Lose(PlayerEntity p, FishingSession s, bool trained, Text what)
    {
        p.Fishing = null;
        var (points, text, needed) = Train(s, trained);
        var (oldPoints, oldBait) = (s.Rod.Sockets[PointsSocket], s.Rod.Sockets[BaitSocket]);
        try
        {
            using var move = MoveScope.Begin(MoveReason.Used);
            using var unit = p.BeginWriteUnit();
            s.Rod.Sockets[PointsSocket] = points;
            s.Rod.Sockets[BaitSocket] = 0;
            p.QueueItem(s.Rod);
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            (s.Rod.Sockets[PointsSocket], s.Rod.Sockets[BaitSocket]) = (oldPoints, oldBait);
            Tell(p, FishingEvent.Stop, 0, everybody: true);
            throw;
        }

        p.SendItem(s.Rod);
        Tell(p, FishingEvent.Fail, 0, everybody: true);
        p.SendText(what);
        if (text is not null) p.SendText(text, points, needed);
    }

    /// <summary>The catch: the fish into the bag and the bait off the rod, with the points, in one write unit</summary>
    internal async Task CatchAsync(PlayerEntity p, FishingSession s)
    {
        p.Fishing = null;
        var kind = s.Fish!;
        var proto = items.GetItem(kind.Item)!;
        var fish = items.CreateItem(proto, 1);
        if (kind.Length is { } length) fish.Sockets[0] = FishingRules.DrawLength(length, new Random(s.Draw.LengthSeed));
        var (points, text, needed) = Train(s, trained: true);
        var (oldPoints, oldBait) = (s.Rod.Sockets[PointsSocket], s.Rod.Sockets[BaitSocket]);
        PlayerEntity.Granted granted;
        try
        {
            using var move = MoveScope.BeginWithLines(MoveReason.Fished);
            // GrantAsync decides and changes everything in one step with no await before its commit, so the hook below runs in the same step as the check of <see cref="PullAsync"/> (a rod that left his hand ends the line there, quietly, the players near are told that it stopped):
            // the rod cannot leave his hand between them. A rod that leaves while the unit is written is saved as it is (the bait gone), his own either way.
            granted = await p.GrantAsync(new PlayerEntity.Grant([fish], InUnit: () =>
            {
                s.Rod.Sockets[PointsSocket] = points;
                s.Rod.Sockets[BaitSocket] = 0;
                p.QueueItem(s.Rod);
            }, Undo: () => (s.Rod.Sockets[PointsSocket], s.Rod.Sockets[BaitSocket]) = (oldPoints, oldBait)));
        }
        catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
        {
            Tell(p, FishingEvent.Stop, 0, everybody: true);
            throw;
        }

        if (!granted.Done)
        {
            // no room, or he cannot receive now: the fish is lost with the bait
            Lose(p, s, trained: true, granted.Outcome == PlayerEntity.GrantOutcome.NoSpace ? Texts.Angling.NoRoom : Texts.Angling.GotAway);
            return;
        }

        p.SendItem(s.Rod);
        Tell(p, FishingEvent.Success, 0, everybody: true);
        p.Connection.Send(new FishingNotice { Event = FishingEvent.Fish, Info = kind.Item });
        p.SendText(Texts.Angling.Caught, proto.TranslatedName.Length > 0 ? proto.TranslatedName : proto.Name);
        if (text is not null) p.SendText(text, points, needed);
    }

    // ---- what the others see

    private static void Tell(PlayerEntity p, FishingEvent what, byte direction, bool everybody)
    {
        var packet = new FishingNotice { Event = what, Info = p.Vid, Direction = direction };
        p.Connection.Send(packet);
        if (!everybody) return;
        foreach (var nearby in p.NearbyEntities)
        {
            if (nearby is IPlayerEntity { Connection: { } connection } other && !ReferenceEquals(other, p)) connection.Send(packet);
        }
    }

    // ---- the bait

    /// <summary>
    /// A bait used on the rod in hand (an item used on an item). True when it was a bait use, even a refused one: the item-to-item handler goes no further.
    /// One piece goes and the rod keeps its strength (a second bait replaces the first, which is lost); not while a line is out.
    /// </summary>
    internal async Task<bool> UseBaitAsync(PlayerEntity p, ItemInstance source, ItemInstance target)
    {
        if (_file.BaitOf(source.ItemId) is not { } bait) return false;
        if (!ReferenceEquals(target, p.Inventory.EquipmentWindow.Weapon) || _file.RodNumber(target.ItemId) <= 0)
        {
            p.SendText(Texts.Angling.BaitNeedsRod);
            return true;
        }

        if (p.Fishing is not null)
        {
            p.SendText(Texts.Angling.BaitWhileFishing);
            return true;
        }

        var before = target.Sockets[BaitSocket];
        using var move = MoveScope.BeginWithLines(MoveReason.Used);
        var granted = await p.GrantAsync(new PlayerEntity.Grant([], Spend: source, InUnit: () =>
        {
            target.Sockets[BaitSocket] = bait.Strength;
            p.QueueItem(target);
        }, Undo: () => target.Sockets[BaitSocket] = before));
        if (!granted.Done)
        {
            p.SendText(Texts.Angling.UpgradeBusy);
            return true;
        }

        p.SendItem(target);
        p.SendText(Texts.Angling.BaitOn, bait.Strength);
        return true;
    }

    // ---- the Fisherman

    /// <summary>Whether an NPC is the Fisherman of the file</summary>
    internal bool IsFisherman(uint npc) => _file.Fisherman != 0 && _file.Fisherman == npc;

    /// <summary>
    /// A rod given to the Fisherman: when it is full of points it becomes the next rod (or the one below) with no points, nothing else paid. The rod
    /// is the one in the bag, not the one in hand. One write unit for the old rod that goes and the new one that comes.
    /// </summary>
    internal async Task<bool> UpgradeAsync(PlayerEntity p, ItemInstance rod)
    {
        var number = _file.RodNumber(rod.ItemId);
        if (number <= 0) return false; // not a rod of this file: the NPC's other business goes on
        if (ReferenceEquals(rod, p.Inventory.EquipmentWindow.Weapon) || rod.Window != WindowType.INVENTORY)
        {
            p.SendText(Texts.Angling.UpgradeWorn);
            return true;
        }

        if (number >= _file.Rods.Count)
        {
            p.SendText(Texts.Angling.UpgradeLast);
            return true;
        }

        var needed = FishingRules.PointsNeeded(number);
        if (rod.Sockets[PointsSocket] < needed)
        {
            p.SendText(Texts.Angling.UpgradeNotFull, rod.Sockets[PointsSocket], needed);
            return true;
        }

        var success = Roll(100) < FishingRules.UpgradeChance(number);
        var next = success ? number + 1 : FishingRules.FailedUpgradeRod(number);
        var made = items.CreateItem(items.GetItem(_file.Rods[next - 1])!, 1);
        using var move = MoveScope.BeginWithLines(success ? MoveReason.UpgradeSuccess : MoveReason.UpgradeKept);
        var granted = await p.GrantAsync(new PlayerEntity.Grant([made], Spend: rod));
        if (!granted.Done)
        {
            p.SendText(Texts.Angling.UpgradeBusy);
            return true;
        }

        p.SendText(success ? Texts.Angling.UpgradeOk : Texts.Angling.UpgradeFailed, next);
        return true;
    }

    // ---- the Book and the Marble

    /// <summary>Does the player have the Fishing Book: the one question, answered by the effect <c>FishingBook</c> of a worn special item (<c>Game:Special:Kinds</c>)</summary>
    internal static bool HasBook(PlayerEntity p) => ((IHasSpecialGains)p).SpecialGains.FishingBook;

    /// <summary>An item used from the bag that fishing owns: a Marble, the campfire's item or a bait. True when it was one (the use ends there)</summary>
    internal async Task<bool> TryUseAsync(PlayerEntity p, ItemInstance item)
    {
        if (_file.MarbleOf(item.ItemId) is { } marble)
        {
            using var move = MoveScope.BeginWithLines(MoveReason.Used);
            // the affect is written in the same unit as the item it spends (a player who leaves meanwhile never pays for nothing); a unit the
            // database refuses gives the item back and takes the affect off again, putting the one he had before back
            var before = p.AffectSecondsLeft(MarbleAffect, EApplyType.NONE);
            // a unit the database refuses ends the session's writes, so the Marble he had is saved ahead of it, with the time it has left
            if (before is > 0) p.SaveAffects();
            var granted = await p.GrantAsync(new PlayerEntity.Grant([], Spend: item,
                InUnit: () => p.AddAffect(MarbleAffect, EApplyType.NONE, 0, 0, marble.Minutes * 60, 0, evenIfZero: true),
                Undo: () =>
                {
                    p.RemoveAffect(MarbleAffect, EApplyType.NONE);
                    if (before is > 0 && !p.LeftTheGame) p.AddAffect(MarbleAffect, EApplyType.NONE, 0, 0, before.Value, 0, evenIfZero: true);
                }));
            p.SendText(granted.Done ? Texts.Angling.MarbleOn : Texts.Angling.MarbleBusy, marble.Minutes);
            return true;
        }

        if (_file.CampfireItem != 0 && item.ItemId == _file.CampfireItem)
        {
            await LightCampfireAsync(p, item);
            return true;
        }

        // a double-click on a bait puts it on the rod in the hand, as dragging it there does
        if (_file.BaitOf(item.ItemId) is not null)
        {
            if (p.Inventory.EquipmentWindow.Weapon is not { } rod) p.SendText(Texts.Angling.BaitNeedsRod);
            else if (p.IsHeld(rod)) p.SendText(Texts.Items.ItemInUse);
            else await UseBaitAsync(p, item, rod);
            return true;
        }

        return false;
    }

    // ---- the campfire

    /// <summary>How far in front of the player the fire is put: 1 m</summary>
    internal const int CampfireDistance = 100;

    /// <summary>How near the player must be to put a fish on the fire: 3 m</summary>
    internal const int CampfireReach = 300;

    /// <summary>The fire is not lit within this many units of the edge of a portal: 2 m</summary>
    internal const int CampfirePortalMargin = 200;

    /// <summary>The fire is 1 m in front of the player, on ground that is walkable and not water; one for each player, gone after <see cref="FishingOptions.CampfireSeconds"/></summary>
    private async Task LightCampfireAsync(PlayerEntity p, ItemInstance item)
    {
        if (Options.CampfireVnum == 0 || !Options.Enabled)
        {
            p.SendText(Texts.Angling.NoCampfire);
            return;
        }

        if (p.WhyNot(Activity.Fish) is { } why)
        {
            if (why.Text is { } text) p.SendText(text);
            return;
        }

        if (p.Campfire is not null)
        {
            p.SendText(Texts.Angling.CampfireBurning);
            return;
        }

        if (p.Map is Map { IsCopy: true } || p.InMatch || p.InWarFight || p.InGuildWar || p.CopyPlace is not null)
        {
            p.SendText(Texts.Angling.CampfireNoPlace); // a copy of a dungeon, a war field or an arena
            return;
        }

        var angle = p.Rotation * Math.PI / 180;
        var x = p.PositionX + (int)Math.Round(Math.Sin(angle) * CampfireDistance);
        var y = p.PositionY + (int)Math.Round(Math.Cos(angle) * CampfireDistance);
        if (p.Map is not Map map || !map.IsPositionInside(x, y) || !((IMovementTerrain)map).IsWalkable(x, y) || map.IsAttr(new Coordinates((uint)x, (uint)y), EMapAttributes.WATER) ||
            map.IsNearPortal(x, y, CampfirePortalMargin))
        {
            p.SendText(Texts.Angling.CampfireNoPlace);
            return;
        }

        var monsters = p.Services.GetRequiredService<IMonsterManager>();
        if (monsters.GetMonster(Options.CampfireVnum) is not { Type: EEntityType.NPC }) // an NPC: no behaviour, no experience, and the rules of a hit refuse it
        {
            p.SendText(Texts.Angling.NoCampfire);
            return;
        }

        using var move = MoveScope.BeginWithLines(MoveReason.Used);
        var granted = await p.GrantAsync(new PlayerEntity.Grant([], Spend: item));
        if (!granted.Done)
        {
            p.SendText(Texts.Angling.CampfireBusy);
            return;
        }

        if (p.Campfire is not null || p.Map != map) return; // changed while the unit was written: the item is used, no fire
        var fire = new MonsterEntity(monsters, p.Services.GetRequiredService<IDropProvider>(), p.Services.GetRequiredService<IAnimationManager>(), p.Services, map,
            logger, Options.CampfireVnum, x, y) { CampfireOf = p };
        map.SpawnEntity(fire);
        var id = events.EnqueueEvent(() =>
        {
            Burn(p, fire);
            return TimeSpan.Zero;
        }, TimeSpan.FromSeconds(Options.CampfireSeconds));
        p.Campfire = new Campfire(fire, map, id);
        p.SendText(Texts.Angling.CampfireLit, Options.CampfireSeconds);
    }

    /// <summary>The fire is gone: its time is over, or its owner left</summary>
    internal void Burn(PlayerEntity owner, MonsterEntity fire)
    {
        IMap? where = fire.Map;
        if (owner.Campfire is { } own && ReferenceEquals(own.Fire, fire))
        {
            events.CancelEvent(own.EventId);
            where ??= own.Map;
            owner.Campfire = null;
        }

        where?.DespawnEntity(fire);
    }

    /// <summary>The owner leaves the game: his fire goes with him</summary>
    internal void EndCampfire(PlayerEntity owner)
    {
        if (owner.Campfire is { } c) Burn(owner, c.Fire);
    }

    /// <summary>
    /// A stack of fish given to a campfire (anybody's, within reach): all of it becomes the grilled item, in one write unit; no room, nothing changes.
    /// True when the NPC was a campfire (the give goes no further).
    /// </summary>
    internal async Task<bool> GrillAsync(PlayerEntity p, IEntity npc, ItemInstance item)
    {
        if (npc is not MonsterEntity { CampfireOf: not null } fire) return false;
        if (p.DistanceTo(fire) > CampfireReach)
        {
            p.SendText(Texts.Angling.CampfireTooFar);
            return true;
        }

        if (_file.GrillOf(item.ItemId) is not { } row || items.GetItem(row.To) is not { } proto)
        {
            p.SendText(Texts.Angling.CampfireNotFish);
            return true;
        }

        var count = item.Count;
        var made = (proto.Flags & Inventory.StackableFlag) != 0 ? [items.CreateItem(proto, count)] : Enumerable.Range(0, count).Select(_ => items.CreateItem(proto, 1)).ToList();
        using var move = MoveScope.BeginWithLines(MoveReason.Used);
        var granted = await p.GrantAsync(new PlayerEntity.Grant(made, Spend: item, SpendCount: count));
        p.SendText(granted.Done ? Texts.Angling.Grilled : granted.Outcome == PlayerEntity.GrantOutcome.NoSpace ? Texts.Angling.NoRoom : Texts.Angling.GrillBusy,
            proto.TranslatedName.Length > 0 ? proto.TranslatedName : proto.Name);
        return true;
    }
}
