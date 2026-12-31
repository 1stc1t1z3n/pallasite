using Pallasite.API.Core.Models;
using Pallasite.Game.Persistence;
using Pallasite.API.Game.Types.Items;
using Pallasite.API.Packets.Quest;
using Pallasite.Game.Extensions;
using Pallasite.Game.PlayerUtils;

namespace Pallasite.Game.World.Entities;

// The Metin Stone Compass and the Fruit of Life (docs/design/items/items-use.md)
public partial class PlayerEntity
{
    private const int CompassUses = 6, CompassSeconds = 60;
    private const int CompassTarget = 900; // below the numbers the quests take for their arrows

    private long _compassArrow; // the event that takes the arrow away
    private DateTimeOffset _fruitAgainAt;

    /// <summary>
    /// One of the six uses, with or without a stone on the map: an arrow to the nearest one for a minute. What was used is in the item's first socket,
    /// and the last use takes the item
    /// </summary>
    internal async Task UseStoneCompassAsync(ItemInstance compass)
    {
        if (Dead) return;
        if (compass.Count > 1)
        {
            if (await SplitOneOffAsync(compass) is not { } split)
            {
                this.SendText(Texts.Items.ScrollNoRoom);
                return;
            }

            compass = split;
        }

        if (Map is not Map map || WarpTo is not null || LeftTheGame) return; // read after the split's write: he may have left the map meanwhile
        var used = Math.Max(0, compass.Sockets[0]) + 1;
        compass.Sockets[0] = used;
        if (used >= CompassUses)
        {
            using (MoveScope.BeginNow(MoveReason.Used)) TakeFrom(compass, 1);
        }
        else
        {
            QueueItem(compass);
            this.SendItem(compass);
        }

        PointAtNearestStone(map);
    }

    private void PointAtNearestStone(Map map)
    {
        MonsterEntity? nearest = null;
        var best = double.MaxValue;
        foreach (var entity in map.EntityList)
        {
            if (entity is not MonsterEntity { Dead: false, IsStone: true } stone) continue;
            double dx = stone.PositionX - PositionX, dy = stone.PositionY - PositionY;
            var far = dx * dx + dy * dy;
            if (far >= best) continue;
            (nearest, best) = (stone, far);
        }

        TakeCompassArrowAway();
        if (nearest is null)
        {
            this.SendText(Texts.Items.CompassNothing);
            return;
        }

        Connection.Send(new TargetCreate { Id = CompassTarget, Name = nearest.Proto.TranslatedName, Type = TargetCreate.Place });
        Connection.Send(new TargetUpdate { Id = CompassTarget, X = nearest.PositionX, Y = nearest.PositionY });
        _compassArrow = _events.EnqueueEvent(() =>
        {
            _compassArrow = 0;
            Connection.Send(new TargetDelete { Id = CompassTarget });
            return TimeSpan.Zero;
        }, TimeSpan.FromSeconds(CompassSeconds));
    }

    private void TakeCompassArrowAway()
    {
        if (_compassArrow == 0) return;
        _events.CancelEvent(_compassArrow);
        _compassArrow = 0;
        Connection.Send(new TargetDelete { Id = CompassTarget });
    }

    /// <summary>Rank points from a fruit, once every so many hours of the clock, never at the highest rank. The item and the wait are written in one unit</summary>
    /// <param name="points">As shown to the player, a tenth of the alignment</param>
    internal async Task EatFruitOfLifeAsync(ItemInstance fruit, int points, int hours)
    {
        if (points <= 0 || hours <= 0)
        {
            this.SendText(Texts.Items.NoEffectYet); // a row of the item table that gives nothing, or no wait: kept
            return;
        }

        if (Player.Alignment >= AlignmentRules.Max)
        {
            this.SendText(Texts.Items.FruitAtTop);
            return;
        }

        var left = _fruitAgainAt - UtcNow;
        if (left > TimeSpan.Zero)
        {
            this.SendText(Texts.Items.FruitWait, (int)Math.Ceiling(left.TotalMinutes));
            return;
        }

        var before = (Again: _fruitAgainAt, Gain: 0);
        var next = UtcNow + TimeSpan.FromHours(hours);
        await UseOneAsync(fruit, [.. AffectsToSave().Where(a => a.Type != SavedAffectRows.FruitOfLife), FruitRow(next)], () =>
        {
            before.Gain = Math.Min(points * 10, AlignmentRules.Max - Player.Alignment);
            _fruitAgainAt = next;
            AddAlignment(before.Gain);
        }, () =>
        {
            _fruitAgainAt = before.Again;
            AddAlignment(-before.Gain);
        });
    }

    private AffectData FruitRow(DateTimeOffset again) => new(SavedAffectRows.FruitOfLife, 0, (int)Math.Min(again.ToUnixTimeSeconds(), int.MaxValue), 0,
        Math.Max(1, (int)Math.Ceiling((again - UtcNow).TotalSeconds)), 0);

    private void AppendFruit(List<AffectData> rows)
    {
        if (_fruitAgainAt > UtcNow) rows.Add(FruitRow(_fruitAgainAt));
    }
}
