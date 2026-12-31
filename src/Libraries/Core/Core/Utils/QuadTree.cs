using System.Collections.Immutable;
using System.Diagnostics;
using System.Drawing;
using Pallasite.API.Core.Utils;
using Pallasite.API.Game.Types.Entities;
using Pallasite.API.Game.World;

namespace Pallasite.Core.Utils;

[DebuggerDisplay("{Bounds}")]
public class QuadTree : IQuadTree
{
    private const int MIN_QUAD_SIZE = 16;
    public int X { get; private set; }
    public int Y { get; private set; }
    public int Width { get; private set; }
    public int Height { get; private set; }
    public uint Capacity { get; private set; }
    public Rectangle Bounds { get; private set; }
    public bool Subdivided { get; private set; }

    public ImmutableArray<IEntity> Objects => [.. _objects];

    private QuadTree _nw = null!;
    private QuadTree _ne = null!;
    private QuadTree _sw = null!;
    private QuadTree _se = null!;
    private readonly List<IEntity> _objects = [];

    public QuadTree(int x, int y, int width, int height, uint capacity)
    {
        X = x;
        Y = y;
        Width = width;
        Height = height;
        Capacity = capacity;
        Bounds = new Rectangle(X, Y, Width, Height);
    }

    public bool Insert(IEntity obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        if (!Bounds.Contains(obj.PositionX, obj.PositionY)) return false;

        if (_objects.Count < Capacity && !Subdivided)
        {
            // We still have places in the quad and are not subdivided yet
            obj.LastPositionX = obj.PositionX;
            obj.LastPositionY = obj.PositionY;
            obj.LastQuadTree = this;

            _objects.Add(obj);
            return true;
        }

        if (!Subdivided)
        {
            if (Width > MIN_QUAD_SIZE && Height > MIN_QUAD_SIZE)
            {
                // No place left but we aren't subdivded yet
                Subdivide();
            }
            else
            {
                // quad is too small to subdivide - increase capacity
                Capacity++;
                return Insert(obj);
            }
        }

        // Add the object to one of our quadrants
        return _nw.Insert(obj) || _ne.Insert(obj) || _sw.Insert(obj) || _se.Insert(obj);
    }

    public bool Remove(IEntity obj)
    {
        ArgumentNullException.ThrowIfNull(obj);
        if (Subdivided)
        {
            return _nw.Remove(obj) || _ne.Remove(obj) || _sw.Remove(obj) || _se.Remove(obj);
        }

        if (_objects.Remove(obj))
        {
            obj.LastQuadTree = null;
            return true;
        }

        return false;
    }

#pragma warning disable CA1002 // do not expose lists - okay because we want to reuse existing lists not return new ones
    public void QueryAround(List<IEntity> objects, int x, int y, int radius, EEntityType? filter = null)
#pragma warning restore CA1002
    {
        ArgumentNullException.ThrowIfNull(objects);
        // Check if the circle is in our bounds
        if (!CircleIntersects(x, y, radius)) return;

        // If we are divided ask our child quadrants
        if (Subdivided)
        {
            _ne.QueryAround(objects, x, y, radius, filter);
            _nw.QueryAround(objects, x, y, radius, filter);
            _se.QueryAround(objects, x, y, radius, filter);
            _sw.QueryAround(objects, x, y, radius, filter);
        }
        else
        {
            // Go through all objects and check if their position is inside the circle
            foreach (var obj in _objects)
            {
                if (filter is not null && obj.Type != filter)
                {
                    continue;
                }

                // squared in long: the coordinates reach millions, their squares overflow an int
                long dx = obj.PositionX - x, dy = obj.PositionY - y;
                if (dx * dx + dy * dy <= (long)radius * radius)
                {
                    objects.Add(obj);
                }
            }
        }
    }

    private bool CircleIntersects(int x, int y, int radius)
    {
        var halfWidth = Width / 2;
        var halfHeight = Height / 2;
        var centerX = X + halfWidth;
        var centerY = Y + halfHeight;

        var xDist = Math.Abs(centerX - x);
        var yDist = Math.Abs(centerY - y);

        if (xDist > radius + halfWidth || yDist > radius + halfHeight)
        {
            return false;
        }

        if (xDist <= halfWidth || yDist <= halfHeight)
        {
            return true;
        }

        long ex = xDist - halfWidth, ey = yDist - halfHeight;
        return ex * ex + ey * ey <= (long)radius * radius;
    }

    private void Subdivide()
    {
        var halfWidth1 = Width / 2;
        var halfHeight1 = Height / 2;

        // when we have a none dividable number we have to make one quadrant bigger than the other to avoid gaps
        var halfWidth2 = Width > 2 && Width % 2 > 0 ? Width / 2 + Width % 2 : halfWidth1;
        var halfHeight2 = Height > 2 && Height % 2 > 0 ? Height / 2 + Height % 2 : halfHeight1;

        _nw = new QuadTree(X, Y, halfWidth1, halfHeight1, Capacity);
        _ne = new QuadTree(X, Y + halfHeight1, halfWidth1, halfHeight2, Capacity);
        _sw = new QuadTree(X + halfWidth1, Y, halfWidth2, halfHeight1, Capacity);
        _se = new QuadTree(X + halfWidth1, Y + halfHeight1, halfWidth2, halfHeight2, Capacity);
        Subdivided = true;

        // Move our own objects to our children. By where each one is now against the middle, never by the children's bounds: one that moved and
        // the tree was not told yet may be outside this quad, and it goes to the nearest child, whose bounds its next UpdatePosition looks at
        var midX = X + halfWidth1;
        var midY = Y + halfHeight1;
        foreach (var entity in _objects)
        {
            var child = entity.PositionX < midX
                ? entity.PositionY < midY ? _nw : _ne
                : entity.PositionY < midY ? _sw : _se;
            entity.LastQuadTree = child;
            child._objects.Add(entity);
        }

        _objects.Clear();
    }

    public void UpdatePosition(IEntity entity)
    {
        ArgumentNullException.ThrowIfNull(entity);
        if (entity.LastQuadTree is null)
        {
            Insert(entity);
            return;
        }

        if (entity.LastQuadTree is QuadTree qt)
        {
            // a position outside the whole tree has no quad: the entity stays filed where it was, not nowhere
            if (!qt.Bounds.Contains(entity.PositionX, entity.PositionY) && Bounds.Contains(entity.PositionX, entity.PositionY))
            {
                qt.Remove(entity);
                Insert(entity);
            }
        }
    }
}