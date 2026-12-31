using System.Security.Cryptography;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pallasite.API;
using Pallasite.API.Core.Models;
using Pallasite.API.Extensions;
using Pallasite.API.Game.Types;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Game.Types.Monsters;
using Pallasite.Core.Utils;
using Pallasite.API.Game.World;
using Pallasite.API.Packets;
using Pallasite.Core.Event;
using Pallasite.Game.Extensions;
using Pallasite.Game.Persistence;
using Pallasite.Game.World;
using Pallasite.Game.World.Entities;

#pragma warning disable CA5394 // the draws with a fixed seed are for tests
namespace Pallasite.Game.Mining;

/// <summary>
/// Mining (docs/design/items/mining.md): the veins and their clocks, the dig, the pickaxe and its upgrade, and the smelting. It lives on the tick: the server alone decides
/// how long a dig takes and what comes out of it, from its own clock and one draw made when the dig starts; the client only shows.
/// </summary>
public sealed class MiningService(ILogger<MiningService> logger, IOptions<GameOptions> gameOptions, IFileProvider files, IItemManager items, EventSystem events) : ILoadable
{
    /// <summary>The socket of a pickaxe that holds its points</summary>
    internal const int PointsSocket = 0;

    private MiningFile _file = new();
    private Random _random = new();

    private MiningOptions Options => gameOptions.Value.Mining;

    internal MiningFile File => _file;

    /// <summary>For tests: the file that was read, instead of the data folder</summary>
    internal void Set(MiningFile file) => _file = file;

    public async Task LoadAsync(CancellationToken token = default)
    {
        _random = new Random(Options.Seed); // used only with a fixed seed
        if (Options.Seed != 0) logger.LogWarning("Game:Mining:Seed is {Seed}: a fixed seed makes every dig predictable. It is for tests only", Options.Seed);
        var info = files.GetFileInfo("mining.json");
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
            throw new FatalLoadException($"mining.json: the file cannot be read: {e.Message}");
        }

        if (!MiningFile.TryParse(text, out var file, out var error)) throw new FatalLoadException($"mining.json: {error}");
        Set(file);
        logger.LogInformation("Mining: {Pickaxes} pickaxes, {Ores} ores, {Places} places", file.Pickaxes.Count, file.Ores.Count, file.Places.Count);
    }

    /// <summary>What only the loaded server can say: every item number is an item of the table, a vein is a monster of the type NPC, every map a map of the world. Then the clocks start</summary>
    internal void Validate(IWorld world, IMonsterManager monsters)
    {
        ArgumentNullException.ThrowIfNull(world);
        ArgumentNullException.ThrowIfNull(monsters);
        foreach (var pickaxe in _file.Pickaxes)
        {
            if (items.GetItem(pickaxe) is not { } proto) throw new FatalLoadException($"mining.json: the pickaxe {pickaxe} is not an item of the table");
            if (proto.Type != (byte)EItemType.PICK) throw new FatalLoadException($"mining.json: the pickaxe {pickaxe} is not an item of the type pickaxe");
        }

        foreach (var item in _file.SpiritStones.Concat(_file.Ores.SelectMany(o => new[] { o.Ore, o.Refined })))
        {
            if (items.GetItem(item) is null) throw new FatalLoadException($"mining.json: the item {item} is not an item of the table");
        }

        foreach (var npc in _file.Ores.Select(o => o.Smelter).Append(_file.PickaxeNpc).Where(n => n != 0).Distinct())
        {
            if (monsters.GetMonster(npc) is null) throw new FatalLoadException($"mining.json: the NPC {npc} (the pickaxe NPC or a smelter) is not a monster of the table");
        }

        foreach (var place in _file.Places)
        {
            foreach (var kind in place.Kinds)
            {
                if (monsters.GetMonster(kind.Vein) is not { } race) throw new FatalLoadException($"mining.json: the vein {kind.Vein} of {place.Id} is not a monster of the table");
                if (race.Type != EEntityType.NPC) throw new FatalLoadException($"mining.json: the vein {kind.Vein} of {place.Id} must be a monster of the type NPC");
            }

            if (world.GetMapByName(place.Map) is not Map) logger.LogWarning("mining.json: the map {Map} of {Place} is not a map of this process", place.Map, place.Id);
        }

        if (_file.PickaxeNpc == 0 && _file.Pickaxes.Count > 0) logger.LogWarning("mining.json: there is no pickaxeNpc, so no pickaxe can be upgraded");
        if (Options.Enabled)
        {
            foreach (var place in _file.Places) Arm(world, place);
        }
    }

    // ---- the veins

    /// <summary>For tests: every draw of the service (min, max exclusive) is this, instead of the secure one</summary>
    internal Func<int, int, int>? Roller { get; set; }

    private int Between(int min, int max) => Roller is { } roll ? roll(min, max) : Options.Seed != 0 ? _random.Next(min, max) : RandomNumberGenerator.GetInt32(min, max);

    /// <summary>One event for a place: at each of its turns one vein grows, then the next turn is drawn. It runs on the tick; the place costs nothing in between</summary>
    private void Arm(IWorld world, VeinPlace place) =>
        events.EnqueueEvent(() =>
        {
            Grow(world, place, Pick(place));
            return TimeSpan.FromSeconds(Between(place.EveryMinSeconds, place.EveryMaxSeconds + 1));
        }, TimeSpan.FromSeconds(Between(place.EveryMinSeconds, place.EveryMaxSeconds + 1)));

    private VeinKind Pick(VeinPlace place)
    {
        var roll = Between(0, place.Kinds.Sum(k => k.Weight));
        foreach (var kind in place.Kinds)
        {
            if (roll < kind.Weight) return kind;
            roll -= kind.Weight;
        }

        return place.Kinds[^1];
    }

    /// <summary>A vein of this kind in this place, unless one lives there already or the ground has no room; it goes by itself when its life is over</summary>
    internal MonsterEntity? Grow(IWorld world, VeinPlace place, VeinKind kind)
    {
        if (place.Alive is { Vein.Gone: false } || world.GetMapByName(place.Map) is not Map map) return null;
        var point = new SpawnPoint { Type = ESpawnPointType.MONSTER, X = place.X, Y = place.Y, RangeX = place.Range, RangeY = place.Range };
        if (!map.TrySpawnMonster(kind.Vein, point, out var vein)) return null;
        vein.Vein = new MiningVein { Kind = kind, Place = place };
        place.Alive = vein;
        events.EnqueueEvent(() =>
        {
            Remove(map, vein);
            return TimeSpan.Zero;
        }, TimeSpan.FromSeconds(Between(place.LivesMinSeconds, place.LivesMaxSeconds + 1)));
        return vein;
    }

    /// <summary>The vein goes: a dig on it ends at its next tick without a roll</summary>
    internal static void Remove(Map map, MonsterEntity vein)
    {
        if (vein.Vein is not { Gone: false } info) return;
        info.Gone = true;
        if (ReferenceEquals(info.Place.Alive, vein)) info.Place.Alive = null;
        map.DespawnEntity(vein);
    }

    // ---- the click

    internal int GradeOf(uint item) => _file.GradeOf(item);

    private static void Refuse(PlayerEntity p, Text text, params object[] args)
    {
        if (p.DigPace.MayTell(p.Time)) p.SendText(text, args);
    }

    private bool Near(PlayerEntity p, MonsterEntity vein) =>
        MathUtils.DistanceApprox(vein.PositionX - p.PositionX, vein.PositionY - p.PositionY) <= Options.ReachUnits;

    /// <summary>A click on a vein: a second click on anything while a dig goes ends it; otherwise the dig starts when every condition holds</summary>
    internal void Click(PlayerEntity p, MonsterEntity vein)
    {
        if (p.Digging is { } going)
        {
            Stop(p, going, Texts.Digging.Stopped);
            return;
        }

        if (!p.DigPace.Allow(p.Time, Options.MinSecondsBetweenClicks))
        {
            Refuse(p, Texts.Digging.TooSoon);
            return;
        }

        if (p.RefuseInQuiz()) return;

        if (!Options.Enabled || _file.Pickaxes.Count == 0)
        {
            Refuse(p, Texts.Digging.Disabled);
            return;
        }

        if (p.WhyNot(Activity.Dig) is { } why)
        {
            if (why.Text is { } text) Refuse(p, text);
            return;
        }

        if (p.GetPoint(EPoint.LEVEL) < Options.MinLevel)
        {
            Refuse(p, Texts.Digging.Level, Options.MinLevel);
            return;
        }

        var grade = p.PickaxeGrade;
        if (grade < 0 || p.Inventory.EquipmentWindow.Weapon is not { } pickaxe)
        {
            Refuse(p, Texts.Digging.NoPickaxe);
            return;
        }

        if (vein.Vein is not { Gone: false } || !Near(p, vein))
        {
            Refuse(p, Texts.Digging.TooFar);
            return;
        }

        var draw = DigDraw.Make(Between);
        p.Digging = new DigSession
        {
            Vein = vein, Map = p.Map!, Pickaxe = pickaxe, Grade = grade, Draw = draw, Length = TimeSpan.FromSeconds(draw.Strokes * Options.StrokeSeconds), StartedAt = p.Time.GetTimestamp(), At = (p.PositionX, p.PositionY), Hp = p.GetPoint(EPoint.HP),
        };
        var packet = new DigMotion { Vid = p.Vid, TargetVid = vein.Vid, Count = (byte)draw.Strokes };
        p.Connection.Send(packet);
        foreach (var nearby in p.NearbyEntities)
        {
            if (nearby is IPlayerEntity { Connection: { } connection } other && !ReferenceEquals(other, p)) connection.Send(packet);
        }

        p.SendText(Texts.Digging.Started);
    }

    // ---- the tick

    /// <summary>
    /// The one question for the tick and the end of the dig: it is still valid when nothing is busy, he stands where he started, his life did not fall (a hit), the vein is
    /// still there and in reach, and the pickaxe is still the one in his hand, his own, not held, of the grade it had.
    /// </summary>
    private bool DigIsValid(PlayerEntity p, DigSession s) =>
        p.WhyNot(Activity.Dig) is null && (p.PositionX, p.PositionY) == s.At && p.GetPoint(EPoint.HP) >= s.Hp &&
        ReferenceEquals(p.Map, s.Map) && ReferenceEquals(s.Vein.Map, s.Map) && s.Vein.Vein is { Gone: false } && Near(p, s.Vein) &&
        ReferenceEquals(p.Inventory.EquipmentWindow.Weapon, s.Pickaxe) && s.Pickaxe.PlayerId == p.Player.Id && !p.IsHeld(s.Pickaxe) && p.PickaxeGrade == s.Grade;

    /// <summary>Once a tick for a player who digs: it ends when the dig is not valid any more; at its end the roll is made</summary>
    internal void Tick(PlayerEntity p)
    {
        if (p.Digging is not { } s) return;
        if (!DigIsValid(p, s))
        {
            Stop(p, s, Texts.Digging.Stopped);
            return;
        }

        s.Hp = p.GetPoint(EPoint.HP);
        if (p.Time.GetElapsedTime(s.StartedAt, p.Time.GetTimestamp()) < s.Length) return;
        GameEventManager.RunWithoutWaiting(FinishAsync(p, s), logger); // the dig is over at once; the write is awaited, a failure is logged
    }

    /// <summary>The dig ends with nothing: no roll, no point</summary>
    internal static void Stop(PlayerEntity p, DigSession s, Text text)
    {
        if (!ReferenceEquals(p.Digging, s)) return;
        p.Digging = null;
        p.SendText(text);
    }

    /// <summary>
    /// The dig reached its end with everything valid: one point for the pickaxe, written in one awaited unit that saves only a pickaxe still in his hand, then the roll.
    /// A unit that is refused (dead letter or stopped queue) puts the points back and ends the dig; the ore is made only after the commit, so a refused point gives no ore.
    /// Any other failure may come after the commit: nothing is put back and the session ends, as everywhere.
    /// </summary>
    internal async Task FinishAsync(PlayerEntity p, DigSession s)
    {
        p.Digging = null;
        var pickaxe = s.Pickaxe;
        var old = pickaxe.Sockets[PointsSocket];
        var needed = s.Grade < MiningRules.PointsToFull.Length ? MiningRules.PointsToFull[s.Grade] : 0;
        var points = old < needed ? old + 1 : old;
        if (points != old)
        {
            PlayerEntity.Granted granted;
            // only a pickaxe that is still in his hand and his own is saved; no await between this and the unit, so it is still so inside it
            if (!ReferenceEquals(p.Inventory.EquipmentWindow.Weapon, pickaxe) || pickaxe.PlayerId != p.Player.Id) return;
            using (MoveScope.Begin(MoveReason.Used))
            {
                // Undo puts the saved value back when the unit is known not to be written (refused, stopped, or failed before the commit)
                try
                {
                    granted = await p.GrantAsync(new PlayerEntity.Grant([], InUnit: () =>
                    {
                        pickaxe.Sockets[PointsSocket] = points;
                        p.QueueItem(pickaxe);
                    }, Undo: () => pickaxe.Sockets[PointsSocket] = old));
                }
                catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
                {
                    p.SendText(Texts.Digging.NotSaved); // the unit was refused (Undo ran): he is told, and the session ends as for every refused grant
                    throw;
                }
            }

            if (!granted.Done)
            {
                p.SendText(Texts.Digging.Busy);
                return;
            }

            p.SendItem(pickaxe);
            if (points >= needed) p.SendText(Texts.Digging.TrainedFull, points, needed);
        }

        // the write took time: nothing more happens for one who left the game or went to another map; the ore falls where the dig was
        if (p.LeftTheGame || !p.CanReceiveReward || !ReferenceEquals(p.Map, s.Map) || s.Map is not Map map) return;
        var skill = p.SkillLevelOf(_file.Skill);
        var d = s.Draw;
        if (d.OreRoll > MiningRules.DigChance(s.Grade, skill) || s.Vein.Vein is not { } info)
        {
            p.SendText(Texts.Digging.Nothing);
            return;
        }

        var amount = MiningRules.OreAmount(d.BandRoll, d.WithinRoll);
        var ore = items.CreateItem(items.GetItem(info.Kind.Ore)!, (byte)amount);
        map.AddGroundItem(ore, s.At.X + d.OffsetX, s.At.Y + d.OffsetY, 1u, p.Name); // his for the ownership time, then anybody's
        EconomyMeter.Items(MoveReason.Mined, amount);
        p.SendText(Texts.Digging.Found, amount);
    }

    // ---- the NPCs

    /// <summary>Whether an item given to an NPC is the business of mining: a pickaxe to the pickaxe NPC, a raw ore to a smelter</summary>
    internal bool Takes(uint npc, ItemInstance item) =>
        (_file.PickaxeNpc != 0 && _file.PickaxeNpc == npc && _file.GradeOf(item.ItemId) >= 0) ||
        (_file.OreOf(item.ItemId) is not null && _file.Ores.Exists(o => o.Smelter == npc));

    internal Task GivenAsync(PlayerEntity p, uint npc, ItemInstance item) =>
        _file.PickaxeNpc == npc && _file.GradeOf(item.ItemId) >= 0 ? UpgradeAsync(p, item) : SmeltAsync(p, npc, item);

    /// <summary>
    /// A full pickaxe given to the NPC (the one in the bag, never the one in hand): the next grade with no points, or, on failure, 10 % fewer points (or one grade down, by
    /// <see cref="MiningOptions.FailedUpgrade"/>). Nothing else is paid. One write unit for what goes and what comes.
    /// </summary>
    internal async Task UpgradeAsync(PlayerEntity p, ItemInstance pickaxe)
    {
        var grade = _file.GradeOf(pickaxe.ItemId);
        if (ReferenceEquals(pickaxe, p.Inventory.EquipmentWindow.Weapon) || pickaxe.Window != WindowType.INVENTORY)
        {
            p.SendText(Texts.Digging.UpgradeWorn);
            return;
        }

        if (grade >= MiningRules.PointsToFull.Length)
        {
            p.SendText(Texts.Digging.UpgradeLast);
            return;
        }

        var points = pickaxe.Sockets[PointsSocket];
        if (points < MiningRules.PointsToFull[grade])
        {
            p.SendText(Texts.Digging.UpgradeNotFull, points, MiningRules.PointsToFull[grade]);
            return;
        }

        var rule = Options.OnFailedUpgrade;
        var (succeeded, next, kept) = MiningRules.Upgrade(grade, points, Between(1, 101), rule);
        PlayerEntity.Granted granted;
        if (succeeded || rule == FailedUpgrade.OneGradeDown)
        {
            using var move = MoveScope.BeginWithLines(succeeded ? MoveReason.UpgradeSuccess : MoveReason.UpgradeKept);
            granted = await p.GrantAsync(new PlayerEntity.Grant([items.CreateItem(items.GetItem(_file.Pickaxes[next])!, 1)], Spend: pickaxe));
        }
        else
        {
            // the pickaxe stays with fewer points: only a pickaxe that is still in the bag is saved
            if (pickaxe.Window != WindowType.INVENTORY || pickaxe.PlayerId != p.Player.Id || p.IsHeld(pickaxe)) return; // no await between this and the unit
            using var move = MoveScope.BeginWithLines(MoveReason.UpgradeKept);
            try
            {
                granted = await p.GrantAsync(new PlayerEntity.Grant([], InUnit: () =>
                {
                    pickaxe.Sockets[PointsSocket] = (int)kept;
                    p.QueueItem(pickaxe);
                }, Undo: () => pickaxe.Sockets[PointsSocket] = points));
            }
            catch (Exception e) when (e is DeadLetterException or WriteBehindStoppedException)
            {
                p.SendText(Texts.Digging.NotSaved);
                throw;
            }

            if (granted.Done) p.SendItem(pickaxe);
        }

        if (!granted.Done)
        {
            p.SendText(Texts.Digging.Busy);
            return;
        }

        p.SendText(succeeded ? Texts.Digging.UpgradeOk : rule == FailedUpgrade.OneGradeDown ? Texts.Digging.UpgradeFailedDown : Texts.Digging.UpgradeFailed,
            succeeded || rule == FailedUpgrade.OneGradeDown ? next : grade, succeeded || rule == FailedUpgrade.OneGradeDown ? 0 : points - kept);
    }

    /// <summary>
    /// A raw ore given to a smelter: a stack of at least 100, a spirit stone (unless the ore needs none) and the price. Every check first, then the ore, the stone and the yang
    /// leave in one write and the refined ore comes with 60 % at the smelter of that ore (30 % at another); a failure loses the three.
    /// </summary>
    /// <param name="terms">what a guild's alchemist takes: his fee instead of the price, the guild's part of it, and the spirit stone the
    /// player chose (null when the ore needs none) (docs/design/guilds/guild-land.md)</param>
    /// <returns>null when nothing was taken (and the player told why), else whether the smelting succeeded</returns>
    internal async Task<bool?> SmeltAsync(PlayerEntity p, uint npc, ItemInstance ore, (uint Fee, GuildMoney? Share, ItemInstance? Stone)? terms = null)
    {
        var kind = _file.OreOf(ore.ItemId)!;
        if (ore.Window != WindowType.INVENTORY || p.IsHeld(ore) || ore.PlayerId != p.Player.Id)
        {
            p.SendText(Texts.Digging.Busy);
            return null;
        }

        if (ore.Count < MiningRules.OrePerSmelt)
        {
            p.SendText(Texts.Digging.SmeltFew, MiningRules.OrePerSmelt);
            return null;
        }

        ItemInstance? stone = null;
        if (NeedsStone(kind))
        {
            stone = terms is { } chosen
                ? chosen.Stone is { } picked && IsStone(p, picked) ? picked : null
                : p.Inventory.Items.FirstOrDefault(i => IsStone(p, i));
            if (stone is null)
            {
                p.SendText(Texts.Digging.SmeltNoStone);
                return null;
            }
        }

        var price = terms?.Fee ?? kind.Price;
        if (p.GetPoint(EPoint.GOLD) < price)
        {
            p.SendText(Texts.Digging.SmeltNoYang, price);
            return null;
        }

        var success = Between(1, 101) <= _file.SmeltChance(kind.Smelter == npc);
        var refined = success ? items.CreateItem(items.GetItem(kind.Refined)!, 1) : null;
        PlayerEntity.Granted granted;
        using (var move = MoveScope.BeginWithLines(MoveReason.Smelted))
        {
            granted = await p.SmeltAsync(ore, MiningRules.OrePerSmelt, stone, price, refined, terms?.Share);
        }

        if (!granted.Done)
        {
            p.SendText(granted.Outcome == PlayerEntity.GrantOutcome.NoSpace ? Texts.Digging.NoRoom : Texts.Digging.Busy);
            return null;
        }

        p.SendText(success ? Texts.Digging.SmeltOk : Texts.Digging.SmeltFailed);
        return success;
    }

    internal bool NeedsStone(OreKind kind) => kind.NeedsStone && _file.SpiritStones.Count > 0;

    /// <summary>A spirit stone in his bag that nothing holds</summary>
    internal bool IsStone(PlayerEntity p, ItemInstance item) =>
        item.Window == WindowType.INVENTORY && item.PlayerId == p.Player.Id && !p.IsHeld(item) && !item.IsKey &&
        ReferenceEquals(p.Inventory.GetItem((ushort)item.Position), item) && _file.SpiritStones.Contains(item.ItemId);
}
