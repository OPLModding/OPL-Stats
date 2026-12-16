using System;

namespace Codebase;

internal static class ShotOpeningGeometry
{
    internal const float DefaultTolerance = 0.35f;

    internal static float NormalizeTolerance(float tolerance) =>
        float.IsNaN(tolerance) || float.IsInfinity(tolerance) || tolerance < 0f ? DefaultTolerance : tolerance;

    // Separate horizontal/vertical support keeps a flat mesh puck's radius
    // from being applied as its height. All inputs are in world space.
    internal static bool Contains(float across, float height, float halfWidth, float top,
        float puckHalfWidth, float puckHalfHeight, float tolerance)
    {
        tolerance = NormalizeTolerance(tolerance);
        return Math.Abs(across) <= halfWidth + puckHalfWidth + tolerance &&
            height <= top + puckHalfHeight + tolerance;
    }
}
