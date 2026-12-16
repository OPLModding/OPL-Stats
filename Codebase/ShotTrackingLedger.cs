using System;

namespace Codebase;

// No Unity dependencies: resolution rules can be exercised with recorded/synthetic
// physics sequences without launching a game or loading its assemblies.
internal enum SaveSurface { Unknown, Stick, Pad, Body }
internal enum ShotResolution { Pending, Cancelled, Missed, Blocked, Saved, Goal }

internal readonly struct ShotActor
{
    internal readonly string Id;
    internal readonly int Team;
    internal readonly bool IsGoalie;
    internal bool IsValid => !string.IsNullOrEmpty(Id);
    internal ShotActor(string id, int team, bool goalie) { Id = id; Team = team; IsGoalie = goalie; }
}

internal sealed class TrackedShot
{
    internal long Id;
    internal ShotActor Shooter, Stopper;
    internal bool OnTarget, HasStopper, AttemptRecorded, SogRecorded, SaveRecorded;
    internal ShotResolution Resolution;
    internal SaveSurface Surface;
    internal int SurfaceMask;
    internal long ContactStep;
    internal double StartedAt, ContactAt, ReleasedAt, QuietSince = -1;
    internal bool HasRelease, HasIncomingEvidence;
    internal ShotActor ReleaseShooter;
    internal object Tag { get; set; }
}

internal interface IShotTrackingSink
{
    void Started(TrackedShot shot);
    void Resolved(TrackedShot shot);
    void SaveRetracted(TrackedShot shot);
    void ShooterChanged(TrackedShot shot, ShotActor previous);
}

internal sealed class ShotTrackingLedger
{
    private const double SettleSeconds = 0.04;
    private const double TouchFreshnessSeconds = 10;
    private const double ContactAttachSeconds = 0.35;
    private readonly IShotTrackingSink sink;
    private readonly Func<long> nextId;
    private double lastStickAt;
    private bool newPlayAfterResolution;
    private ShotActor recentGoalie, recentShooter;
    private SaveSurface recentSurface;
    private int recentSurfaceMask;
    private long recentStep;
    private double recentContactAt;
    private bool hasRecentContact, recentOnTarget, recentIncomingKnown;
    internal ShotActor LastStickToucher { get; private set; }
    internal TrackedShot Current { get; private set; }

    internal ShotTrackingLedger(IShotTrackingSink sink, Func<long> nextId)
    {
        this.sink = sink;
        this.nextId = nextId;
    }

    private TrackedShot Begin(ShotActor shooter, bool onTarget, double now)
    {
        newPlayAfterResolution = false;
        Current = new TrackedShot { Id = nextId(), Shooter = shooter, OnTarget = onTarget, StartedAt = now };
        sink.Started(Current);
        return Current;
    }

    private void Finish(ShotResolution resolution)
    {
        if (Current == null || Current.Resolution != ShotResolution.Pending) return;
        Current.Resolution = resolution;
        sink.Resolved(Current);
    }

    private void FinishStop()
    {
        Finish(Current.Stopper.IsGoalie && Current.OnTarget ? ShotResolution.Saved :
            Current.Stopper.IsGoalie ? ShotResolution.Missed : ShotResolution.Blocked);
    }

    internal void Release(ShotActor actor, bool isShot, bool onTarget, double now)
    {
        if (!actor.IsValid) return;
        TrackedShot shot = Current;
        // Native contact merging can deliver the original release AFTER its
        // goalie contact (or even after the save was confirmed). Its physical
        // release time identifies the same episode; arrival order does not.
        if (shot != null)
        {
            if (shot.HasRelease && now <= shot.ReleasedAt) return;
            if (shot.HasStopper && Math.Abs(now - shot.ContactAt) <= ContactAttachSeconds &&
                lastStickAt <= shot.ContactAt &&
                (actor.Id == shot.Shooter.Id || actor.Id == shot.ReleaseShooter.Id))
            {
                shot.HasRelease = true;
                shot.ReleasedAt = now;
                shot.ReleaseShooter = actor;
                if (!shot.HasIncomingEvidence) shot.OnTarget |= onTarget;
                if (shot.Resolution == ShotResolution.Missed && shot.OnTarget && shot.Stopper.IsGoalie)
                {
                    shot.Resolution = ShotResolution.Pending;
                    FinishStop();
                }
                return;
            }
            if (now < shot.StartedAt) return; // an older episode cannot replace a rebound
        }
        // A release names its actual stick owner even if its initial touch
        // happened before play began and the native tracker never saw it.
        RememberStick(actor, true, now);
        if (shot != null && shot.Resolution == ShotResolution.Pending && shot.HasStopper)
        {
            // A goalie's clearance is not another save or a new attacking attempt.
            // Keep the original episode until its outcome is established.
            if (shot.Stopper.Id == actor.Id && !isShot) return;
            FinishStop();
        }
        if (!isShot)
        {
            if (Current != null && Current.Resolution == ShotResolution.Pending && Current.Shooter.Id == actor.Id)
                Finish(ShotResolution.Cancelled);
            return;
        }
        if (Current != null && Current.Resolution == ShotResolution.Pending && Current.Shooter.Id == actor.Id)
        {
            Current.OnTarget = onTarget;
            Current.HasRelease = true;
            Current.ReleasedAt = now;
            Current.ReleaseShooter = actor;
            return; // A deflection/contact release belongs to the existing attempt.
        }
        if (Current != null && Current.Resolution == ShotResolution.Pending) Finish(ShotResolution.Missed);
        shot = Begin(actor, onTarget, now);
        shot.HasRelease = true;
        shot.ReleasedAt = now;
        shot.ReleaseShooter = actor;
        // Preserve a physical contact whose incoming sample was inconclusive
        // while the release notification was still waiting in the native queue.
        if (hasRecentContact && recentShooter.Id == actor.Id &&
            Math.Abs(now - recentContactAt) <= ContactAttachSeconds)
        {
            shot.Stopper = recentGoalie;
            shot.HasStopper = true;
            shot.ContactAt = recentContactAt;
            shot.ContactStep = recentStep;
            shot.HasIncomingEvidence = recentIncomingKnown;
            shot.OnTarget = recentIncomingKnown ? recentOnTarget : onTarget;
            shot.Surface = recentSurface;
            shot.SurfaceMask = recentSurfaceMask;
            hasRecentContact = false;
        }
    }

    internal void Touch(ShotActor actor, bool isStick, bool incomingOnTarget, SaveSurface surface,
        bool hasSurfaceEvidence, long step, double now, bool incomingEvidenceKnown = true)
    {
        if (!actor.IsValid) return;
        TrackedShot shot = Current;
        if (actor.IsGoalie && LastStickToucher.IsValid && LastStickToucher.Team != actor.Team &&
            now - lastStickAt <= TouchFreshnessSeconds)
        {
            if (hasRecentContact && recentGoalie.Id == actor.Id && recentShooter.Id == LastStickToucher.Id &&
                lastStickAt <= recentContactAt)
            {
                if (step == recentStep && hasSurfaceEvidence) recentSurfaceMask |= 1 << (int)surface;
                recentSurface = SurfaceFromMask(recentSurfaceMask);
            }
            else
            {
                hasRecentContact = true;
                recentGoalie = actor;
                recentShooter = LastStickToucher;
                recentStep = step;
                recentContactAt = now;
                recentOnTarget = incomingOnTarget;
                recentIncomingKnown = incomingEvidenceKnown;
                recentSurfaceMask = hasSurfaceEvidence ? 1 << (int)surface : 0;
                recentSurface = SurfaceFromMask(recentSurfaceMask);
            }
        }
        if (shot != null && shot.Resolution == ShotResolution.Pending && shot.HasStopper)
        {
            if (shot.Stopper.Id == actor.Id)
            {
                AddSurface(shot, surface, hasSurfaceEvidence, step);
                RememberStick(actor, isStick, now);
                return;
            }
            // Body brushes and duplicate same-step attacking reports do not
            // prove a second shot after a goalie contact. A later stick touch
            // or a genuinely newer release can establish a rebound.
            if (shot.Stopper.IsGoalie && actor.Team == shot.Shooter.Team &&
                (!isStick || step <= shot.ContactStep)) return;
            if (!shot.Stopper.IsGoalie && actor.Team == shot.Stopper.Team && incomingEvidenceKnown && incomingOnTarget)
            {
                // A defender's deflection that continues to goal is not a block.
                shot.HasStopper = false;
                shot.OnTarget = true;
            }
            else
            {
                FinishStop();
                shot = null;
            }
        }
        if (shot == null || shot.Resolution != ShotResolution.Pending)
        {
            if (Current != null && isStick && step > Current.ContactStep &&
                (actor.Team == Current.Shooter.Team ||
                (Current.Resolution == ShotResolution.Saved && actor.Id != Current.Stopper.Id))) newPlayAfterResolution = true;
            // Recover an unreleased/missed native attempt only with a fresh known
            // attacking touch AND a goal-bound incoming trajectory.
            if (actor.IsGoalie && incomingEvidenceKnown && incomingOnTarget && LastStickToucher.IsValid &&
                LastStickToucher.Team != actor.Team && now - lastStickAt <= TouchFreshnessSeconds &&
                !(Current != null && Current.Resolution == ShotResolution.Saved && Current.Stopper.Id == actor.Id && !newPlayAfterResolution))
            {
                // An early off-target assessment must not produce two attempts
                // when the same puck is subsequently deflected onto goal.
                if (Current != null && Current.Resolution == ShotResolution.Missed && !newPlayAfterResolution &&
                    Current.Shooter.Id == LastStickToucher.Id)
                {
                    shot = Current;
                    shot.Resolution = ShotResolution.Pending;
                    shot.OnTarget = true;
                    shot.QuietSince = -1;
                }
                else shot = Begin(LastStickToucher, true, now);
            }
            else shot = null;
        }
        if (shot != null)
        {
            if (actor.Team != shot.Shooter.Team)
            {
                shot.Stopper = actor;
                shot.HasStopper = true;
                // Only a sample known to follow the launch can overturn its
                // classification. A pre-impulse sample is inconclusive.
                if (incomingEvidenceKnown) shot.OnTarget = incomingOnTarget;
                shot.HasIncomingEvidence = incomingEvidenceKnown;
                shot.ContactStep = step;
                shot.ContactAt = now;
                shot.SurfaceMask = 0;
                AddSurface(shot, surface, hasSurfaceEvidence, step);
            }
            else if (actor.Id == shot.Shooter.Id)
            {
                if (isStick) Finish(ShotResolution.Cancelled); // regained own stick possession
            }
            else
                shot.Shooter = actor; // attacking tip, still one attempt
        }
        RememberStick(actor, isStick, now);
    }

    private void RememberStick(ShotActor actor, bool isStick, double now)
    {
        if (!isStick) return;
        if (now < lastStickAt) return;
        LastStickToucher = actor;
        lastStickAt = now;
    }

    internal void AddSurfaceEvidence(ShotActor actor, SaveSurface surface, long step)
    {
        if (hasRecentContact && recentGoalie.Id == actor.Id && recentStep == step)
        {
            recentSurfaceMask |= 1 << (int)surface;
            recentSurface = SurfaceFromMask(recentSurfaceMask);
        }
        if (Current != null && Current.Resolution == ShotResolution.Pending && Current.HasStopper && Current.Stopper.Id == actor.Id)
            AddSurface(Current, surface, true, step);
    }

    private static void AddSurface(TrackedShot shot, SaveSurface surface, bool evidence, long step)
    {
        if (!evidence || step != shot.ContactStep) return;
        shot.SurfaceMask |= 1 << (int)surface;
        shot.Surface = SurfaceFromMask(shot.SurfaceMask);
    }

    private static SaveSurface SurfaceFromMask(int mask) =>
        mask == 1 << (int)SaveSurface.Stick ? SaveSurface.Stick :
        mask == 1 << (int)SaveSurface.Pad ? SaveSurface.Pad :
        mask == 1 << (int)SaveSurface.Body ? SaveSurface.Body : SaveSurface.Unknown;

    internal void Control(ShotActor controller)
    {
        if (Current == null || Current.Resolution != ShotResolution.Pending) return;
        if (Current.HasStopper) FinishStop();
        else Finish(controller.Id == Current.Shooter.Id ? ShotResolution.Cancelled : ShotResolution.Missed);
    }

    internal void Pass(ShotActor passer)
    {
        if (Current != null && Current.Resolution == ShotResolution.Pending && !Current.HasStopper &&
            !Current.OnTarget && Current.Shooter.Id == passer.Id) Finish(ShotResolution.Cancelled);
    }

    internal void Step(bool threatensGoal, bool hasStickContact, double now)
    {
        TrackedShot shot = Current;
        if (shot == null || shot.Resolution != ShotResolution.Pending) return;
        if (threatensGoal || (!shot.HasStopper && hasStickContact)) { shot.QuietSince = -1; return; }
        if (shot.QuietSince < 0) shot.QuietSince = now;
        if (now - shot.QuietSince < SettleSeconds) return;
        if (shot.HasStopper) FinishStop();
        else Finish(ShotResolution.Missed);
    }

    internal void Goal(ShotActor scorer, double now)
    {
        TrackedShot shot = Current;
        if (shot != null && shot.Resolution == ShotResolution.Saved && !newPlayAfterResolution &&
            (!scorer.IsValid || scorer.Team == shot.Shooter.Team))
        {
            // Same shot dribbled in. Keep its attempt/SOG, retract only its save.
            shot.Resolution = ShotResolution.Goal;
            sink.SaveRetracted(shot);
        }
        if (shot != null && scorer.IsValid && !newPlayAfterResolution && scorer.Team == shot.Shooter.Team &&
            scorer.Id != shot.Shooter.Id && (shot.Resolution == ShotResolution.Pending ||
            shot.Resolution == ShotResolution.Missed || shot.Resolution == ShotResolution.Goal))
        {
            // An attacking body redirect can change the native goal scorer
            // without proving another shot. Move any already-owned credits.
            ShotActor previous = shot.Shooter;
            shot.Shooter = scorer;
            sink.ShooterChanged(shot, previous);
        }
        if (!scorer.IsValid)
        {
            if (Current != null && Current.Resolution == ShotResolution.Pending) Finish(ShotResolution.Missed);
            return;
        }
        if (Current != null && Current.Resolution == ShotResolution.Pending && Current.Shooter.Team != scorer.Team)
            Finish(ShotResolution.Missed);
        if (Current != null && Current.Resolution == ShotResolution.Missed && !newPlayAfterResolution && Current.Shooter.Id == scorer.Id)
            Current.Resolution = ShotResolution.Pending;
        if (Current == null || (Current.Resolution != ShotResolution.Pending && Current.Resolution != ShotResolution.Goal) ||
            Current.Shooter.Id != scorer.Id)
            Begin(scorer, true, now);
        else Current.Shooter = scorer;
        if (Current.Resolution == ShotResolution.Goal) sink.Resolved(Current);
        else Finish(ShotResolution.Goal);
    }

    internal void EndPlay()
    {
        if (Current == null || Current.Resolution != ShotResolution.Pending) return;
        if (Current.HasStopper) FinishStop();
        else Finish(ShotResolution.Missed);
    }
}
