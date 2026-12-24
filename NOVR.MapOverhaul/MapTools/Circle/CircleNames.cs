using System;
using System.Collections.Generic;

namespace NoMapOverhaul.MapTools.Circle;

internal interface ICircleNames
{
    string? CircleName(CircleShape circle, bool cockpit = false);
}

internal sealed class CircleNames
{
    private readonly Dictionary<uint, CircleShape> _map = new();
    private readonly Dictionary<uint, CircleShape> _cockpit = new();
    private int _storeVersion = -1;
    private IReadOnlyList<MapShape> _received = Array.Empty<MapShape>();
    private string _channel = string.Empty;
    private float _otherOpacity;

    public void Update(ShapeStore store, IReadOnlyList<MapShape> received, float otherOpacity)
    {
        if (store.Version == _storeVersion && ReferenceEquals(received, _received) &&
            store.DrawingChannel == _channel && otherOpacity == _otherOpacity)
        {
            return;
        }

        _storeVersion = store.Version;
        _received = received;
        _channel = store.DrawingChannel;
        _otherOpacity = otherOpacity;
        _map.Clear();
        _cockpit.Clear();
        Collect(store.Shapes);
        Collect(received);
    }

    public bool IsLargest(CircleShape circle, bool cockpit = false) =>
        (cockpit ? _cockpit : _map).TryGetValue(circle.Center.UnitId, out var leader) && ReferenceEquals(leader, circle);

    private void Collect(IReadOnlyList<MapShape> shapes)
    {
        for (var i = shapes.Count - 1; i >= 0; i--)
        {
            if (shapes[i] is not CircleShape circle || !circle.Center.IsAnchored || circle.Color.A == 0 ||
                !float.IsFinite(circle.Radius) || circle.Radius <= 0f)
            {
                continue;
            }

            KeepLargest(_cockpit, circle);
            if (circle.Channel == _channel || (byte)(circle.Color.A * _otherOpacity) != 0)
            {
                KeepLargest(_map, circle);
            }
        }
    }

    private static void KeepLargest(Dictionary<uint, CircleShape> largest, CircleShape circle)
    {
        var unit = circle.Center.UnitId;
        if (!largest.TryGetValue(unit, out var leader) || circle.Radius > leader.Radius)
        {
            largest[unit] = circle;
        }
    }
}
