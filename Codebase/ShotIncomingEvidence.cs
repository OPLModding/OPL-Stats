namespace Codebase;

internal static class ShotIncomingEvidence
{
    internal static bool IsKnown(bool hasSample, long motionChangedStep, long sampleStep,
        bool hasRelease, double releasedAt, double sampledAt, bool onTarget)
    {
        if (!hasSample || motionChangedStep >= sampleStep) return false;
        // A positive, uninterrupted incoming path can recover a missed launch.
        // A negative sample needs a known earlier launch: without one it may
        // simply be the stationary puck from before this step's shot impulse.
        return hasRelease ? releasedAt < sampledAt : onTarget;
    }
}
