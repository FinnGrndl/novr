using System;
using System.Collections.Generic;

namespace NoMapOverhaul.MapTools;

/// <summary>
/// Every drawing on the map, from every tool, with undo and redo. Each change stores a new snapshot of the shape list,
/// so undo and redo only move between snapshots, and every Add, Remove, Replace, and Clear is exactly one undo step.
/// Snapshots share immutable geometry; <see cref="KeepLocal"/> can revoke channels throughout their history.
/// List order is draw order: the last shape draws on top.
/// </summary>
public sealed class ShapeStore
{
    /// <summary>Undo steps kept. Older ones drop off, which also bounds the memory held by erased shapes.</summary>
    public const int HistoryDepth = 100;

    private readonly List<MapShape[]> _history = new() { Array.Empty<MapShape>() };
    private int _current;
    private int _nextId = 1;

    /// <summary>The most shapes <see cref="Add"/> accepts. Undo can still bring back more.</summary>
    public int MaxShapes { get; set; } = int.MaxValue;

    /// <summary>The most <see cref="MapShape.PointCount"/> summed over all shapes that Add and Replace accept.</summary>
    public int MaxPoints { get; set; } = int.MaxValue;

    /// <summary>The selected channel for new drawings. Existing drawings keep their assigned channel.</summary>
    public string DrawingChannel { get; set; } = string.Empty;

    /// <summary>The current shapes. Index it with a for loop in per-frame code: foreach over the interface allocates.</summary>
    public IReadOnlyList<MapShape> Shapes => _history[_current];

    /// <summary>Changes on every edit, undo, redo, and reset, so a renderer can tell when to redraw.</summary>
    public int Version { get; private set; }

    public bool CanUndo => _current > 0;

    public bool CanRedo => _current < _history.Count - 1;

    /// <summary>At the shape cap: <see cref="Add"/> refuses until something is erased or undone.</summary>
    public bool IsFull => _history[_current].Length >= MaxShapes;

    public int PointCount
    {
        get
        {
            var total = 0;
            foreach (var shape in _history[_current])
            {
                total += shape.PointCount;
            }

            return total;
        }
    }

    /// <summary>Whether a shape with this id is here, or undo or redo can bring it back.</summary>
    public bool InHistory(int id)
    {
        foreach (var shapes in _history)
        {
            foreach (var shape in shapes)
            {
                if (shape.Id == id)
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>False when an undo, the eraser, or Clear has taken the shape out, so a tool can let go of it.</summary>
    public bool Contains(MapShape shape) => Array.IndexOf(_history[_current], shape) >= 0;

    /// <summary>False, and nothing changes, when the shape is already here or would pass a cap.</summary>
    public bool Add(MapShape shape)
    {
        var shapes = _history[_current];
        if (Array.IndexOf(shapes, shape) >= 0 || shapes.Length >= MaxShapes || PointCount + shape.PointCount > MaxPoints)
        {
            return false;
        }

        shape.Id = _nextId++;
        shape.Channel = DrawingChannel;
        var next = new MapShape[shapes.Length + 1];
        shapes.CopyTo(next, 0);
        next[shapes.Length] = shape;
        Commit(next);
        return true;
    }

    public bool Remove(MapShape shape)
    {
        var shapes = _history[_current];
        var index = Array.IndexOf(shapes, shape);
        if (index < 0)
        {
            return false;
        }

        Commit(Without(shapes, index));
        return true;
    }

    /// <summary>
    /// Takes a drawing out of the current shapes and out of every undo and redo step, so nothing brings it back: for a
    /// drawing whose subject is gone. Adds no step. False if no step holds it.
    /// </summary>
    public bool Forget(MapShape shape) => RewriteAll(kept => kept.Id == shape.Id ? null : kept) > 0;

    /// <summary>
    /// Rewrites drawings in the current shapes and every undo and redo step, so no step brings back what changed: for
    /// drawings whose subject is gone, such as those on a destroyed unit. <paramref name="rewrite"/> returns the drawing
    /// itself to keep it, null to take it out, or a copy to put in its place, which takes the drawing's id and channel.
    /// It's called once per drawing object, in the order the steps hold them, oldest step first. A step left the same
    /// as the one before it merges into it, so no undo or redo is left doing nothing. Adds no step. Returns how many
    /// drawings changed.
    /// </summary>
    public int RewriteAll(Func<MapShape, MapShape?> rewrite)
    {
        var rewritten = new Dictionary<MapShape, MapShape?>();
        var changed = new HashSet<int>();
        var history = new List<MapShape[]>(_history.Count);
        var current = 0;
        for (var i = 0; i < _history.Count; i++)
        {
            var shapes = _history[i];
            List<MapShape>? next = null;
            for (var j = 0; j < shapes.Length; j++)
            {
                var shape = shapes[j];
                if (!rewritten.TryGetValue(shape, out var replacement))
                {
                    replacement = rewrite(shape);
                    if (!ReferenceEquals(replacement, shape))
                    {
                        changed.Add(shape.Id);
                        if (replacement != null)
                        {
                            replacement.Id = shape.Id;
                            replacement.Channel = shape.Channel;
                        }
                    }

                    rewritten.Add(shape, replacement);
                }

                if (next == null && !ReferenceEquals(replacement, shape))
                {
                    next = new List<MapShape>(shapes.Length);
                    for (var k = 0; k < j; k++)
                    {
                        next.Add(shapes[k]);
                    }
                }

                if (next != null && replacement != null)
                {
                    next.Add(replacement);
                }
            }

            var step = next?.ToArray() ?? shapes;
            if (history.Count == 0 || !SameShapes(history[history.Count - 1], step))
            {
                history.Add(step);
            }

            if (i == _current)
            {
                current = history.Count - 1;
            }
        }

        if (changed.Count == 0)
        {
            return 0;
        }

        _history.Clear();
        _history.AddRange(history);
        _current = current;
        Version++;
        return changed.Count;
    }

    /// <summary>Swaps in an edited copy at the same place in the draw order, keeping the id. Growing past the point cap fails.</summary>
    public bool Replace(MapShape shape, MapShape replacement)
    {
        var shapes = _history[_current];
        var index = Array.IndexOf(shapes, shape);
        if (index < 0 || Array.IndexOf(shapes, replacement) >= 0 ||
            (replacement.PointCount > shape.PointCount && PointCount - shape.PointCount + replacement.PointCount > MaxPoints))
        {
            return false;
        }

        replacement.Id = shape.Id;
        replacement.Channel = shape.Channel;
        var next = (MapShape[])shapes.Clone();
        next[index] = replacement;
        Commit(next);
        return true;
    }

    /// <summary>Removes every shape as one undo step. Nothing to clear adds no step.</summary>
    public void Clear()
    {
        if (_history[_current].Length > 0)
        {
            Commit(Array.Empty<MapShape>());
        }
    }

    public bool Undo()
    {
        if (!CanUndo)
        {
            return false;
        }

        _current--;
        Version++;
        return true;
    }

    public bool Redo()
    {
        if (!CanRedo)
        {
            return false;
        }

        _current++;
        Version++;
        return true;
    }

    /// <summary>
    /// A team change keeps drawings but revokes their sharing channels, including every undo and redo version.
    /// This deliberately changes metadata on shared shape objects so undo cannot publish the previous team's work.
    /// Adds no history step and keeps the selected channel for new drawings.
    /// </summary>
    public void KeepLocal()
    {
        var changed = false;
        foreach (var shapes in _history)
        {
            foreach (var shape in shapes)
            {
                if (shape.Channel.Length == 0) continue;
                shape.Channel = string.Empty;
                changed = true;
            }
        }

        if (changed) Version++;
    }

    /// <summary>Leaving the mission: no shapes and no history, so nothing can be undone back into the next one.</summary>
    public void Reset()
    {
        _history.Clear();
        _history.Add(Array.Empty<MapShape>());
        _current = 0;
        Version++;
    }

    /// <summary>The shapes and the whole undo history, for <see cref="Restore"/>. Snapshots share shapes, so this copies only the list.</summary>
    public Saved Save() => new(_history.ToArray(), _current);

    /// <summary>Puts back a <see cref="Save"/>, history included, without adding an undo step.</summary>
    public void Restore(Saved saved)
    {
        _history.Clear();
        _history.AddRange(saved.History);
        _current = saved.Current;
        Version++;
    }

    private static MapShape[] Without(MapShape[] shapes, int index)
    {
        var next = new MapShape[shapes.Length - 1];
        Array.Copy(shapes, 0, next, 0, index);
        Array.Copy(shapes, index + 1, next, index, shapes.Length - index - 1);
        return next;
    }

    private static bool SameShapes(MapShape[] a, MapShape[] b)
    {
        if (a.Length != b.Length)
        {
            return false;
        }

        for (var i = 0; i < a.Length; i++)
        {
            if (!ReferenceEquals(a[i], b[i]))
            {
                return false;
            }
        }

        return true;
    }

    private void Commit(MapShape[] next)
    {
        _history.RemoveRange(_current + 1, _history.Count - _current - 1);
        _history.Add(next);
        if (_history.Count > HistoryDepth + 1)
        {
            _history.RemoveAt(0);
        }

        _current = _history.Count - 1;
        Version++;
    }

    public sealed class Saved
    {
        internal Saved(MapShape[][] history, int current)
        {
            History = history;
            Current = current;
        }

        internal MapShape[][] History { get; }

        internal int Current { get; }

        /// <summary>The shapes that were current when saved.</summary>
        public IReadOnlyList<MapShape> Shapes => History[Current];
    }
}
