using System;
using System.Collections.Generic;

namespace EasyBIS.Core;

/// <summary>A rectangle on the screen.</summary>
public readonly record struct Area(float Left, float Top, float Right, float Bottom)
{
    public bool IsEmpty => Right <= Left || Bottom <= Top;

    public bool Contains(float x, float y) => x >= Left && x < Right && y >= Top && y < Bottom;

    public Area Intersect(Area other)
        => new(Math.Max(Left, other.Left), Math.Max(Top, other.Top), Math.Min(Right, other.Right), Math.Min(Bottom, other.Bottom));

    /// <summary>The parts of this area that none of the others cover. The parts do not overlap.</summary>
    public List<Area> Without(IEnumerable<Area> others)
    {
        var parts = new List<Area> { this };
        foreach (var other in others)
        {
            var next = new List<Area>();
            foreach (var part in parts)
                part.Cut(other, next);
            parts = next;
        }

        return parts;
    }

    private void Cut(Area other, List<Area> rest)
    {
        var hole = Intersect(other);
        if (hole.IsEmpty)
        {
            rest.Add(this);
            return;
        }

        foreach (var part in new[]
                 {
                     this with { Bottom = hole.Top },
                     this with { Top = hole.Bottom },
                     new Area(Left, hole.Top, hole.Left, hole.Bottom),
                     new Area(hole.Right, hole.Top, Right, hole.Bottom),
                 })
            if (!part.IsEmpty)
                rest.Add(part);
    }
}

public static class WindowOrder
{
    /// <summary>
    /// Whether a game window is in front of another. A higher layer is in front, but within a layer
    /// the game counts from the front: the focused window has the lowest order.
    /// </summary>
    public static bool IsInFront(uint layer, ushort order, uint ofLayer, ushort ofOrder)
        => layer != ofLayer ? layer > ofLayer : order < ofOrder;
}
