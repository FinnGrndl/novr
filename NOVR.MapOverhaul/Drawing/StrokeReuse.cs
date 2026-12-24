namespace NoMapOverhaul.Drawing;

/// <summary>
/// Whether a line's mesh still fits a drawing that has only moved. A panned drawing's points differ from the old ones by
/// float rounding, so points are compared within a tolerance. A join's shape comes from its segments' directions, and a
/// segment shorter than that tolerance can turn right round inside it, so each segment must also keep its own vector to
/// a hundredth of its length, and a line that doubles back always rebuilds.
/// </summary>
public static class StrokeReuse
{
    public static bool SegmentHeld(float nowX, float nowY, float thenX, float thenY)
    {
        var dx = nowX - thenX;
        var dy = nowY - thenY;
        return dx * dx + dy * dy <= 1e-4f * (thenX * thenX + thenY * thenY);
    }

    /// <summary>
    /// True when a line doubles back at a point to within about 6 degrees. A join there jumps from a mitre to the flat
    /// reversal as the turn passes a full half circle, so the segments' hundredth can flip it and the mesh is rebuilt.
    /// </summary>
    public static bool NearReversal(float inX, float inY, float outX, float outY)
    {
        var dot = inX * outX + inY * outY;
        return dot < 0f && dot * dot > 0.99f * (inX * inX + inY * inY) * (outX * outX + outY * outY);
    }
}
