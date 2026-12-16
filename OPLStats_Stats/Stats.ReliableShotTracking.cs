using System;
using System.Collections.Generic;
using System.Reflection;
using Codebase;
using HarmonyLib;
using UnityEngine;

namespace OPLStats_Stats;

public partial class Stats
{
    private static bool ReliableShotTrackingEnabled => _logic && ServerConfig.EnableReliableShotTracking &&
        ServerFunc.IsDedicatedServer() && !_isShootoutActive;

    private static readonly Dictionary<ShotTracker, ReliableShotContext> _reliableShotContexts = new Dictionary<ShotTracker, ReliableShotContext>();
    private static readonly Dictionary<Puck, ShotContactFrame> _shotContactFrames = new Dictionary<Puck, ShotContactFrame>();
    private static readonly Dictionary<Collider, ShotColliderSurface> _shotColliderSurfaces = new Dictionary<Collider, ShotColliderSurface>();
    private static readonly FieldInfo StatisticsRecordedField = AccessTools.Field(typeof(MatchStatistics), "Recorded");
    private static long _nextReliableShotId, _shotPhysicsStep;
    private static double _shotSimulationTime;

    private sealed class ShotColliderSurface
    {
        internal Stick Stick;
        internal PlayerBody Body;
        internal SaveSurface Surface;
    }

    private struct GoalieContact
    {
        internal ShotActor Actor;
        internal SaveSurface Surface;
        internal Vector3 Position;
        internal bool Consumed;
    }

    private sealed class ShotContactFrame
    {
        internal Vector3 Position, Velocity, ReleasePosition, ReleaseVelocity;
        internal long Step = -1;
        internal bool HasRelease;
        internal Collider PhysicalCollider;
        internal bool HasSample, HasNativeReleaseTime;
        internal double SampleTime, ReleaseAt, NativeReleaseAt;
        internal long MotionChangedStep = -1, NativeReleaseStep = -1;
        internal readonly ShotReleaseHistory Releases = new ShotReleaseHistory();
        internal int ContactCount;
        internal readonly GoalieContact[] Contacts = new GoalieContact[8];
    }

    private sealed class ReliableShotEventData
    {
        internal Vector3 Position, Velocity, SavePosition, SaveVelocity;
        internal float GameTime, SaveGameTime;
        internal int Period;
        internal long PlaySequence;
        internal ulong PuckId;
        internal PlayByPlayEvent ReleaseContext;
        internal bool HasContactGeometry;
        internal PlayByPlayEvent ShotEvent, SaveEvent;
    }

    private sealed class ReliableShotContext
    {
        internal readonly MatchStatistics Statistics;
        internal readonly Dictionary<Puck, ReliablePuckTrack> Pucks = new Dictionary<Puck, ReliablePuckTrack>();
        internal ReliableShotContext(MatchStatistics statistics) { Statistics = statistics; }
    }

    private sealed class ReliablePuckTrack : IShotTrackingSink
    {
        internal readonly Puck Puck;
        internal readonly MatchStatistics Statistics;
        internal readonly ShotTrackingLedger Ledger;
        internal Vector3 Origin, ReleaseVelocity, LastAttackingTouchPosition;
        internal ShotActor PendingController;
        internal long ControllerShotId;

        internal ReliablePuckTrack(Puck puck, MatchStatistics statistics)
        {
            Puck = puck;
            Statistics = statistics;
            Ledger = new ShotTrackingLedger(this, () => ++_nextReliableShotId);
        }

        public void Started(TrackedShot shot)
        {
            shot.Tag = new ReliableShotEventData
            {
                Position = Origin,
                Velocity = ReleaseVelocity,
                GameTime = Mathf.Max(0f, GetCurrentGameTime() - (float)Math.Max(0, _shotSimulationTime - shot.StartedAt)),
                Period = GetCurrentPeriod(),
                PlaySequence = _statPlaySequence,
                PuckId = Puck ? Puck.NetworkObjectId : 0,
                ReleaseContext = CaptureShotReleaseContext(shot.Shooter)
            };
        }

        public void Resolved(TrackedShot shot)
        {
            if (shot.Resolution == ShotResolution.Cancelled) return;
            ReliableShotEventData data = (ReliableShotEventData)shot.Tag;
            if (data.PlaySequence != _statPlaySequence) return;
            PlayerSnapshot shooter = ToNativeActor(shot.Shooter);
            string outcome = shot.Resolution == ShotResolution.Goal ? "goal" : shot.Resolution == ShotResolution.Saved ? "on net" :
                shot.Resolution == ShotResolution.Blocked ? "blocked" : "missed";
            if (data.ShotEvent == null)
                data.ShotEvent = RecordReliableShotEvent(shot, shot.Shooter, PlayByPlayEventType.Shot, data.Position,
                    data.Velocity, outcome, DetermineShotFlag(data.Position, shooter.Team), data.GameTime, data.Period);
            else data.ShotEvent.Outcome = outcome;

            if (!shot.AttemptRecorded)
            {
                shot.AttemptRecorded = true;
                Statistics.RecordShotAttempt(shooter);
                data.ShotEvent.NativeAttemptRole = shooter.Role;
                data.ShotEvent.NativeAttemptCredited = true;
                IncrementShotAttemptForPlayer(shooter.SteamId, shooter.Team, data.ShotEvent);
            }
            if ((shot.Resolution == ShotResolution.Saved || shot.Resolution == ShotResolution.Goal) && !shot.SogRecorded)
            {
                shot.SogRecorded = true;
                Statistics.RecordShotOnGoal(shooter);
                data.ShotEvent.NativeCreditRole = shooter.Role;
                data.ShotEvent.NativeSogCredited = true;
                IncrementReliableTeamShot(shooter.Team, data.Position, shooter.SteamId);
                if (shot.Resolution == ShotResolution.Goal && DetermineShotFlag(data.Position, shooter.Team) == "HomePlate")
                {
                    Player goalie = PlayerFunc.GetOtherTeamGoalie(shooter.Team);
                    if (goalie)
                    {
                        _homePlateShots.TryGetValue(goalie.SteamId, out int shots);
                        _homePlateShots[goalie.SteamId] = shots + 1;
                        data.ShotEvent.NativeHomePlateGoalie = goalie.SteamId;
                        QueueStatUpdate("oomtm450_statsHOME_PLATE_SHOTS_FACED" + goalie.SteamId, (shots + 1).ToString());
                    }
                }
            }
            if (shot.Resolution == ShotResolution.Saved && !shot.SaveRecorded)
            {
                shot.SaveRecorded = true;
                Statistics.RecordSave(ToNativeActor(shot.Stopper));
                if (!data.HasContactGeometry)
                {
                    data.SavePosition = Puck ? GetShotContactFrame(Puck).Position : data.Position;
                    data.SaveVelocity = Puck ? GetShotContactFrame(Puck).Velocity : Vector3.zero;
                    data.SaveGameTime = GetCurrentGameTime();
                }
                string flags = shot.Surface.ToString();
                if (DetermineShotFlag(data.Position, shooter.Team) == "HomePlate") flags += ",HomePlate";
                data.SaveEvent = RecordReliableShotEvent(shot, shot.Stopper, PlayByPlayEventType.Save,
                    data.SavePosition, data.SaveVelocity, "successful", flags, data.SaveGameTime, data.Period);
                AdjustReliableSaveBreakdown(shot.Stopper.Id, shot.Surface, flags.Contains("HomePlate"), 1);
            }
            if (shot.Resolution == ShotResolution.Blocked && !shot.Stopper.IsGoalie)
            {
                Statistics.RecordBlockedShot(ToNativeActor(shot.Stopper));
                RecordReliableShotEvent(shot, shot.Stopper, PlayByPlayEventType.Block,
                    Puck ? Puck.transform.position : data.Position, Vector3.zero, "successful", "", GetCurrentGameTime(), data.Period);
            }
            PublishReliablePlayerCounts(shooter);
            if (shot.Stopper.IsValid) PublishReliablePlayerCounts(ToNativeActor(shot.Stopper));
            if (ServerConfig.TrackingDiagnosticLogging)
                LogTrackingDiagnostic("shot-ledger", $"Shot {shot.Id}: {shot.Resolution}, shooter={shot.Shooter.Id}, stopper={shot.Stopper.Id}, surface={shot.Surface}.", bypassThrottle: true);
        }

        public void SaveRetracted(TrackedShot shot)
        {
            if (!shot.SaveRecorded) return;
            if (((ReliableShotEventData)shot.Tag).PlaySequence != _statPlaySequence) return;
            shot.SaveRecorded = false;
            PlayerSnapshot goalie = ToNativeActor(shot.Stopper);
            PlayerResult result = MatchStatisticsRegistry.GetPlayerResult(goalie.SteamId, goalie.Team);
            if (result?.goalie != null) result.goalie.saves = Math.Max(0, result.goalie.saves - 1);
            // Native RecordSave publishes through this same notification. Only
            // reversal needs access to it: no public decrement API is available.
            (StatisticsRecordedField?.GetValue(Statistics) as Action<string>)?.Invoke(goalie.SteamId);
            ReliableShotEventData data = (ReliableShotEventData)shot.Tag;
            if (data.SaveEvent != null) data.SaveEvent.Outcome = "failed";
            AdjustReliableSaveBreakdown(goalie.SteamId, shot.Surface,
                data.SaveEvent != null && data.SaveEvent.Flags.Contains("HomePlate"), -1);
            PublishReliablePlayerCounts(goalie);
        }

        public void ShooterChanged(TrackedShot shot, ShotActor previous)
        {
            ReliableShotEventData data = (ReliableShotEventData)shot.Tag;
            if (data.PlaySequence == _statPlaySequence)
                TransferReliableShotCredit(Statistics, data.ShotEvent, ToNativeActor(shot.Shooter));
        }
    }

    private static ShotActor ToShotActor(PlayerSnapshot actor) => new ShotActor(actor.SteamId, (int)actor.Team, actor.Role == PlayerRole.Goalie);
    private static PlayerSnapshot ToNativeActor(ShotActor actor) => new PlayerSnapshot(actor.Id, (PlayerTeam)actor.Team,
        actor.IsGoalie ? PlayerRole.Goalie : PlayerRole.Attacker);

    private static ReliableShotContext GetReliableContext(ShotTracker tracker, MatchStatistics statistics)
    {
        if (!_reliableShotContexts.TryGetValue(tracker, out ReliableShotContext context))
            _reliableShotContexts.Add(tracker, context = new ReliableShotContext(statistics));
        return context;
    }

    private static ReliablePuckTrack GetReliablePuck(ShotTracker tracker, MatchStatistics statistics, Puck puck)
    {
        ReliableShotContext context = GetReliableContext(tracker, statistics);
        if (!context.Pucks.TryGetValue(puck, out ReliablePuckTrack track))
        {
            track = new ReliablePuckTrack(puck, statistics);
            context.Pucks.Add(puck, track);
        }
        return track;
    }

    private static ShotContactFrame GetShotContactFrame(Puck puck)
    {
        if (!_shotContactFrames.TryGetValue(puck, out ShotContactFrame frame))
        {
            frame = new ShotContactFrame();
            // The standard puck uses mesh colliders. The disabled net sphere
            // grows with speed and must never supply its scoring dimensions.
            frame.PhysicalCollider = puck.IceCollider ? puck.IceCollider : puck.StickCollider;
            _shotContactFrames.Add(puck, frame);
        }
        if (frame.Step != _shotPhysicsStep)
        {
            frame.Step = _shotPhysicsStep;
            frame.Position = puck.transform.position;
            frame.Velocity = puck.VelocityBeforeCollisions;
            frame.ContactCount = 0;
            frame.HasSample = false;
        }
        return frame;
    }

    private static void StartReliableShotTracking()
    {
        PhysicsManager.OnBeforeSimulate -= BeforeReliableShotSimulation;
        PhysicsManager.OnAfterSimulate -= AfterReliableShotSimulation;
        PhysicsManager.OnBeforeSimulate += BeforeReliableShotSimulation;
        PhysicsManager.OnAfterSimulate += AfterReliableShotSimulation;
    }

    private static void StopReliableShotTracking()
    {
        PhysicsManager.OnBeforeSimulate -= BeforeReliableShotSimulation;
        PhysicsManager.OnAfterSimulate -= AfterReliableShotSimulation;
        ResetReliableShotTracking();
    }

    private static void ResetReliableShotTracking()
    {
        _reliableShotContexts.Clear();
        _shotContactFrames.Clear();
        _shotColliderSurfaces.Clear();
    }

    private static void BeforeReliableShotSimulation(float deltaTime)
    {
        if (!ReliableShotTrackingEnabled || _paused || CurrentNetworkBehaviourSingleton<GameManager>.Instance?.Phase != GamePhase.Play) return;
        _shotPhysicsStep++;
        _shotSimulationTime += deltaTime;
        IReadOnlyList<Puck> pucks = PuckRegistry.GetPucks();
        for (int i = 0; i < pucks.Count; i++)
        {
            Puck puck = pucks[i];
            if (!puck || puck.IsReplay) continue;
            ShotContactFrame frame = GetShotContactFrame(puck);
            frame.Position = puck.transform.position;
            frame.Velocity = puck.Rigidbody.linearVelocity;
            frame.HasSample = true;
            frame.SampleTime = _shotSimulationTime;
        }
    }

    private static bool IsGoalBound(Puck puck, PlayerTeam attackingTeam, Vector3 position, Vector3 velocity)
    {
        if (!puck || velocity.sqrMagnitude < 0.000001f || !GoalMouth.TryGetAttackedBy(attackingTeam, out GoalMouth mouth)) return false;
        PuckTrajectory trajectory = puck.PredictTrajectory(position, velocity);
        float distance = mouth.GetDistanceInFront(position);
        float speed = mouth.GetApproachSpeed(velocity);
        if (distance <= 0f || !trajectory.TryGetTimeToTravel(distance, speed, out float arrival)) return false;
        if (arrival > trajectory.GetTimeToSlowTo(0.01f)) return false;
        Vector3 crossing = trajectory.GetPosition(arrival);
        PlayerTeam? defendingTeam = PlayerUtils.GetOpposingTeam(attackingTeam);
        Goal target = defendingTeam.HasValue ? GoalRegistry.GetGoal(defendingTeam.Value) : null;
        Goal own = GoalRegistry.GetGoal(attackingTeam);
        if (!target || !own) return false;
        Bounds opening = target.MouthBounds;
        Vector3 outward = own.MouthBounds.center - opening.center;
        outward.y = 0f;
        outward.Normalize();
        Vector3 across = Vector3.Cross(Vector3.up, outward);
        float halfWidth = Mathf.Abs(across.x) * opening.extents.x + Mathf.Abs(across.z) * opening.extents.z;
        Collider physical = GetShotContactFrame(puck).PhysicalCollider;
        Vector3 extent = physical && physical.enabled ? physical.bounds.extents : Vector3.zero;
        float puckHalfWidth = Mathf.Abs(across.x) * extent.x + Mathf.Abs(across.z) * extent.z;
        // World bounds include the mesh's current orientation. Preserve the
        // native ice-supported prediction (no lower ballistic y cutoff).
        return ShotOpeningGeometry.Contains(Vector3.Dot(crossing - opening.center, across), crossing.y,
            halfWidth, opening.max.y, puckHalfWidth, extent.y, ServerConfig.SogTolerance);
    }

    private static bool GetReliableIncoming(ReliablePuckTrack track, ShotContactFrame frame, ShotActor shooter, out bool known)
    {
        TrackedShot shot = track.Ledger.Current;
        bool incoming = shooter.IsValid && IsGoalBound(track.Puck, (PlayerTeam)shooter.Team, frame.Position, frame.Velocity);
        known = ShotIncomingEvidence.IsKnown(frame.HasSample, frame.MotionChangedStep, frame.Step,
            shot != null && shot.Resolution == ShotResolution.Pending && shot.HasRelease,
            shot?.ReleasedAt ?? 0, frame.SampleTime, incoming);
        return incoming;
    }

    private static void HandleReliableRelease(ShotTracker tracker, MatchStatistics statistics, Puck puck, PuckRelease release)
    {
        if (_paused || !statistics.IsRecording) return;
        ReliablePuckTrack track = GetReliablePuck(tracker, statistics, puck);
        ShotContactFrame frame = GetShotContactFrame(puck);
        track.Origin = frame.HasRelease ? frame.ReleasePosition : puck.transform.position;
        track.ReleaseVelocity = frame.HasRelease ? frame.ReleaseVelocity : puck.Rigidbody.linearVelocity;
        double releasedAt = frame.HasRelease ? frame.ReleaseAt : _shotSimulationTime;
        frame.HasRelease = false;
        bool onTarget = release.IsOnTarget || IsGoalBound(puck, release.Releaser.Team, track.Origin, track.ReleaseVelocity);
        track.Ledger.Release(ToShotActor(release.Releaser), release.Kind == PuckReleaseKind.Shot || onTarget, onTarget, releasedAt);
        // Apply cached impacts after the original launch whenever both
        // notifications arrive together. The ledger also accepts the
        // opposite ordering using the preserved physical release time.
        if (frame.ContactCount > 0) ApplyReliableContactEvidence(track, frame);
    }

    private static void AfterReliableShotSimulation(float deltaTime)
    {
        if (!ReliableShotTrackingEnabled || _paused || CurrentNetworkBehaviourSingleton<GameManager>.Instance?.Phase != GamePhase.Play) return;
        try
        {
            foreach (ReliableShotContext context in _reliableShotContexts.Values)
            foreach (ReliablePuckTrack track in context.Pucks.Values)
            {
                if (!track.Puck || track.Puck.IsReplay) continue;
                ShotContactFrame frame = GetShotContactFrame(track.Puck);
                ApplyReliableContactEvidence(track, frame);
                if (track.PendingController.IsValid)
                {
                    if (track.Ledger.Current?.Id == track.ControllerShotId) track.Ledger.Control(track.PendingController);
                    track.PendingController = default(ShotActor);
                }
                TrackedShot shot = track.Ledger.Current;
                if (shot != null && shot.Resolution == ShotResolution.Pending)
                    track.Ledger.Step(IsGoalBound(track.Puck, (PlayerTeam)shot.Shooter.Team, track.Puck.transform.position,
                        track.Puck.Rigidbody.linearVelocity), track.Puck.HasStickContact, _shotSimulationTime);
            }
        }
        catch (Exception exception) { Logging.LogError($"Reliable shot resolution failed: {exception}", ServerConfig); }
    }

    private static void ApplyReliableContactEvidence(ReliablePuckTrack track, ShotContactFrame frame)
    {
        // Recover physical contacts even when the native aggregated touch event
        // could not resolve a player. Refine geometry before control/end-play can
        // confirm a save in this same simulation step.
        for (int i = 0; i < frame.ContactCount; i++)
        {
            if (frame.Contacts[i].Consumed) continue;
            frame.Contacts[i].Consumed = true;
            GoalieContact contact = frame.Contacts[i];
            TrackedShot current = track.Ledger.Current;
            ShotActor shooter = current != null && current.Resolution == ShotResolution.Pending ? current.Shooter : track.Ledger.LastStickToucher;
            if (shooter.IsValid && shooter.Team != contact.Actor.Team)
            {
                track.Origin = track.LastAttackingTouchPosition;
                track.ReleaseVelocity = frame.Velocity;
                bool incoming = GetReliableIncoming(track, frame, shooter, out bool known);
                track.Ledger.Touch(contact.Actor, contact.Surface == SaveSurface.Stick, incoming,
                    contact.Surface, true, frame.Step, _shotSimulationTime, known);
            }
            else track.Ledger.AddSurfaceEvidence(contact.Actor, contact.Surface, frame.Step);
            current = track.Ledger.Current;
            if (current != null && current.Resolution == ShotResolution.Pending && current.HasStopper &&
                current.Stopper.Id == contact.Actor.Id && current.ContactStep == frame.Step)
            {
                ReliableShotEventData data = (ReliableShotEventData)current.Tag;
                if (!data.HasContactGeometry)
                {
                    data.HasContactGeometry = true;
                    data.SavePosition = contact.Position;
                    data.SaveVelocity = frame.Velocity;
                    data.SaveGameTime = GetCurrentGameTime();
                }
            }
        }
    }

    private static ShotColliderSurface ResolveShotCollider(Collider collider)
    {
        if (!collider) return null;
        if (_shotColliderSurfaces.TryGetValue(collider, out ShotColliderSurface cached)) return cached;
        Stick stick = collider.GetComponentInParent<Stick>();
        PlayerBody body = collider.GetComponentInParent<PlayerBody>();
        if (!body && collider.attachedRigidbody) body = collider.attachedRigidbody.GetComponent<PlayerBody>();
        SaveSurface surface = SaveSurface.Unknown;
        if (stick) surface = SaveSurface.Stick;
        else if (collider.GetComponentInParent<PlayerLegPad>()) surface = SaveSurface.Pad;
        else
        {
            // Nearest hit node first; a generic ancestor's "body" name must not
            // override a pad collider lower in the hierarchy.
            for (Transform node = collider.transform; node != null; node = node.parent)
            {
                string name = node.name.ToLowerInvariant();
                if (name.Contains("pad")) { surface = SaveSurface.Pad; break; }
                if (name.Contains("head") || name.Contains("torso") || name.Contains("groin") || node.GetComponent<PlayerBody>())
                { surface = SaveSurface.Body; break; }
            }
        }
        if (_shotColliderSurfaces.Count >= 4096) _shotColliderSurfaces.Clear();
        cached = new ShotColliderSurface { Stick = stick, Body = body, Surface = surface };
        _shotColliderSurfaces[collider] = cached;
        return cached;
    }

    [HarmonyPatch(typeof(Puck), "OnCollisionEnter")]
    private static class ReliableShotCollisionPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Puck __instance, Collision collision)
        {
            if (!ReliableShotTrackingEnabled || _paused || !__instance || __instance.IsReplay ||
                CurrentNetworkBehaviourSingleton<GameManager>.Instance?.Phase != GamePhase.Play) return;
            ShotColliderSurface hit = ResolveShotCollider(collision?.collider);
            if (hit == null) return;
            // Cache the surface/components, not the owner: pooled bodies/sticks
            // can be reassigned to a different player between spawns.
            Player owner = hit.Stick ? SystemFunc.GetPlayer(hit.Stick) : SystemFunc.GetPlayer(hit.Body);
            if (!owner) return;
            ShotContactFrame frame = GetShotContactFrame(__instance);
            if (owner.Role != PlayerRole.Goalie)
            {
                if (hit.Stick) frame.MotionChangedStep = frame.Step;
                return;
            }
            ShotActor actor = ToShotActor(PlayerSnapshot.From(owner));
            for (int i = 0; i < frame.ContactCount; i++)
                if (!frame.Contacts[i].Consumed && frame.Contacts[i].Actor.Id == actor.Id && frame.Contacts[i].Surface == hit.Surface) return;
            if (frame.ContactCount < frame.Contacts.Length)
                frame.Contacts[frame.ContactCount++] = new GoalieContact
                {
                    Actor = actor, Surface = hit.Surface,
                    Position = collision.contactCount > 0 ? collision.GetContact(0).point : __instance.transform.position
                };
        }
    }

    [HarmonyPatch(typeof(CollisionReporter), "ReportExit")]
    private static class ReliableShotPhysicalReleasePatch
    {
        [HarmonyPrefix]
        private static void Prefix(CollisionReporter __instance, GameObject other, out bool __state)
        {
            __state = ReliableShotTrackingEnabled && !_paused && __instance.IsTouching(other);
        }

        [HarmonyPostfix]
        private static void Postfix(CollisionReporter __instance, GameObject other, bool __state)
        {
            if (!__state || __instance.IsTouching(other)) return;
            Puck puck = __instance.GetComponent<Puck>();
            if (!puck || puck.IsReplay || CurrentNetworkBehaviourSingleton<GameManager>.Instance?.Phase != GamePhase.Play) return;
            Player actor = PlayerUtils.GetContactPlayer(other, out Stick stick);
            if (!actor || !stick) return;
            ShotContactFrame frame = GetShotContactFrame(puck);
            frame.Releases.Record(actor.SteamId, Time.time, _shotSimulationTime, _shotPhysicsStep);
            frame.MotionChangedStep = _shotPhysicsStep;
        }
    }

    [HarmonyPatch(typeof(Puck), "OnContactEnded")]
    private static class ReliableShotReleaseTimePatch
    {
        [HarmonyPrefix]
        private static void Prefix(Puck __instance, ContactRelease release)
        {
            if (!ReliableShotTrackingEnabled || !__instance || __instance.IsReplay) return;
            Player actor = PlayerUtils.GetContactPlayer(release.Other, out Stick stick);
            if (!actor || !stick) return;
            ShotContactFrame frame = GetShotContactFrame(__instance);
            frame.HasNativeReleaseTime = true;
            if (!frame.Releases.TryFind(actor.SteamId, release.ReleasedAt, out frame.NativeReleaseAt, out frame.NativeReleaseStep))
            {
                frame.NativeReleaseAt = _shotSimulationTime - Math.Max(0, Time.time - release.ReleasedAt);
                frame.NativeReleaseStep = -1;
            }
        }

        [HarmonyFinalizer]
        private static void Finalizer(Puck __instance)
        {
            if (__instance && _shotContactFrames.TryGetValue(__instance, out ShotContactFrame frame))
                frame.HasNativeReleaseTime = false;
        }
    }

    [HarmonyPatch(typeof(PuckStatistics), "HandleStickRelease")]
    private static class ReliableShotReleasePositionPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ShotTracker ___shots, MatchStatistics ___statistics, Puck puck, Player player, Vector3 position, Vector3 velocity)
        {
            if (!ReliableShotTrackingEnabled || !puck || puck.IsReplay) return true;
            ShotContactFrame frame = GetShotContactFrame(puck);
            frame.ReleasePosition = position;
            frame.ReleaseVelocity = velocity;
            frame.ReleaseAt = frame.HasNativeReleaseTime ? frame.NativeReleaseAt : _shotSimulationTime;
            if (frame.HasNativeReleaseTime && frame.NativeReleaseStep >= frame.Step)
                frame.MotionChangedStep = frame.Step;
            frame.HasRelease = true;
            if (!_paused && ___statistics.IsRecording && player && !puck.HasStickContact)
            {
                // Native HandleStickRelease normally skips classification when
                // its first touch was missed (for example at faceoff). Seed the
                // per-puck entry before its IsTracking gate, then let the native
                // release classifier run normally.
                ReliablePuckTrack track = GetReliablePuck(___shots, ___statistics, puck);
                track.LastAttackingTouchPosition = position;
            }

            // Native HandleStickRelease refuses to classify while Puck still
            // reports a stick claim. If this release is already a plausible
            // shot, route it through the reliable ledger instead of allowing
            // that guard to discard the release entirely. Ordinary passes and
            // non-shot releases remain on Puck's native path.
            if (!_paused && ___statistics.IsRecording && player && puck.HasStickContact)
            {
                PuckRelease release = PuckReleaseClassifier.Classify(PlayerSnapshot.From(player),
                    puck.PredictTrajectory(position, velocity));
                bool onTarget = release.IsOnTarget || IsGoalBound(puck, release.Releaser.Team, position, velocity);
                if (release.Kind == PuckReleaseKind.Shot || onTarget)
                {
                    ReliablePuckTrack track = GetReliablePuck(___shots, ___statistics, puck);
                    track.LastAttackingTouchPosition = position;
                    HandleReliableRelease(___shots, ___statistics, puck, release);
                    return false;
                }
            }
            return true;
        }

        [HarmonyFinalizer]
        private static void Finalizer(Puck puck)
        {
            if (puck && _shotContactFrames.TryGetValue(puck, out ShotContactFrame frame)) frame.HasRelease = false;
        }
    }

    [HarmonyPatch(typeof(ShotTracker), "IsTracking")]
    private static class ReliableShotIsTrackingPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ShotTracker __instance, Puck puck, ref bool __result)
        {
            if (!ReliableShotTrackingEnabled || !puck || puck.IsReplay) return true;
            __result = _reliableShotContexts.TryGetValue(__instance, out ReliableShotContext context) && context.Pucks.ContainsKey(puck);
            return false;
        }
    }

    [HarmonyPatch(typeof(ShotTracker), "HandleTouch")]
    private static class ReliableShotTouchPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ShotTracker __instance, MatchStatistics ___statistics, Puck puck, PlayerSnapshot toucher, bool isStick)
        {
            if (!ReliableShotTrackingEnabled || !puck || puck.IsReplay) return true;
            if (_paused || !___statistics.IsRecording) return false;
            ReliablePuckTrack track = GetReliablePuck(__instance, ___statistics, puck);
            ShotContactFrame frame = GetShotContactFrame(puck);
            if (frame.ContactCount > 0) ApplyReliableContactEvidence(track, frame);
            ShotActor actor = ToShotActor(toucher);
            TrackedShot shot = track.Ledger.Current;
            ShotActor shooter = shot != null && shot.Resolution == ShotResolution.Pending ? shot.Shooter : track.Ledger.LastStickToucher;
            bool incoming = GetReliableIncoming(track, frame, shooter, out bool known);
            track.Origin = track.LastAttackingTouchPosition;
            track.ReleaseVelocity = frame.Velocity;
            track.Ledger.Touch(actor, isStick, incoming, isStick ? SaveSurface.Stick : SaveSurface.Unknown,
                isStick, _shotPhysicsStep, _shotSimulationTime, known);
            if (isStick)
            {
                track.LastAttackingTouchPosition = puck.transform.position;
                frame.MotionChangedStep = frame.Step;
            }
            return false;
        }
    }

    [HarmonyPatch(typeof(ShotTracker), "HandleRelease")]
    private static class ReliableShotReleasePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ShotTracker __instance, MatchStatistics ___statistics, Puck puck, PuckRelease release)
        {
            if (!ReliableShotTrackingEnabled || !puck || puck.IsReplay) return true;
            if (_paused || !___statistics.IsRecording) return false;
            HandleReliableRelease(__instance, ___statistics, puck, release);
            return false;
        }
    }

    [HarmonyPatch(typeof(ShotTracker), "HandlePassAttempted")]
    private static class ReliableShotPassPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ShotTracker __instance, MatchStatistics ___statistics, Puck puck, PlayerSnapshot passer)
        {
            if (!ReliableShotTrackingEnabled || !puck || puck.IsReplay) return true;
            GetReliablePuck(__instance, ___statistics, puck).Ledger.Pass(ToShotActor(passer));
            return false;
        }
    }

    [HarmonyPatch(typeof(ShotTracker), "HandleControlGained")]
    private static class ReliableShotControlPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ShotTracker __instance, MatchStatistics ___statistics, Puck puck, PlayerSnapshot controller)
        {
            if (!ReliableShotTrackingEnabled || !puck || puck.IsReplay) return true;
            ReliablePuckTrack track = GetReliablePuck(__instance, ___statistics, puck);
            track.PendingController = ToShotActor(controller);
            track.ControllerShotId = track.Ledger.Current?.Id ?? 0;
            return false;
        }
    }

    [HarmonyPatch(typeof(ShotTracker), "HandleGoal")]
    private static class ReliableShotGoalPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ShotTracker __instance, MatchStatistics ___statistics, Puck puck, PlayerSnapshot? scorer)
        {
            if (!ReliableShotTrackingEnabled || !puck || puck.IsReplay) return true;
            ReliablePuckTrack track = GetReliablePuck(__instance, ___statistics, puck);
            track.Origin = track.LastAttackingTouchPosition;
            track.ReleaseVelocity = GetShotContactFrame(puck).Velocity;
            TrackedShot beforeGoal = track.Ledger.Current;
            track.Ledger.Goal(scorer.HasValue ? ToShotActor(scorer.Value) : default(ShotActor), _shotSimulationTime);
            _pendingScoringShot = (track.Ledger.Current?.Tag as ReliableShotEventData)?.ShotEvent;
            if (_pendingScoringShot != null && !ReferenceEquals(beforeGoal, track.Ledger.Current))
            {
                _pendingScoringShot.HasReleaseGeometry = false;
                _pendingScoringShot.Flags = string.IsNullOrEmpty(_pendingScoringShot.Flags) ? "RecoveredGoal" : _pendingScoringShot.Flags + ",RecoveredGoal";
            }
            _reliableShotContexts[__instance].Pucks.Remove(puck);
            _shotContactFrames.Remove(puck);
            return false;
        }
    }

    [HarmonyPatch(typeof(ShotTracker), "Update")]
    private static class ReliableShotUpdatePatch
    {
        [HarmonyPrefix]
        private static bool Prefix() => !ReliableShotTrackingEnabled;
    }

    [HarmonyPatch(typeof(ShotTracker), "Resolve")]
    private static class ReliableShotResolvePatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ShotTracker __instance, Puck puck)
        {
            if (_reliableShotContexts.TryGetValue(__instance, out ReliableShotContext context) && context.Pucks.TryGetValue(puck, out ReliablePuckTrack track))
            {
                if (ReliableShotTrackingEnabled)
                {
                    if (puck) ApplyReliableContactEvidence(track, GetShotContactFrame(puck));
                    track.Ledger.EndPlay();
                }
                context.Pucks.Remove(puck);
            }
            _shotContactFrames.Remove(puck);
            return !ReliableShotTrackingEnabled;
        }
    }

    [HarmonyPatch(typeof(ShotTracker), "ResolveAll")]
    private static class ReliableShotResolveAllPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ShotTracker __instance)
        {
            if (_reliableShotContexts.TryGetValue(__instance, out ReliableShotContext context))
            {
                if (ReliableShotTrackingEnabled)
                    foreach (ReliablePuckTrack track in context.Pucks.Values)
                    {
                        if (track.Puck) ApplyReliableContactEvidence(track, GetShotContactFrame(track.Puck));
                        track.Ledger.EndPlay();
                    }
                context.Pucks.Clear();
            }
            return !ReliableShotTrackingEnabled;
        }
    }

    [HarmonyPatch(typeof(ShotTracker), "Clear")]
    private static class ReliableShotClearPatch
    {
        [HarmonyPostfix]
        private static void Postfix(ShotTracker __instance) { _reliableShotContexts.Remove(__instance); }
    }

    [HarmonyPatch(typeof(PuckStatistics), "Dispose")]
    private static class ReliableShotDisposePatch
    {
        [HarmonyPostfix]
        private static void Postfix(ShotTracker ___shots) { _reliableShotContexts.Remove(___shots); }
    }

    [HarmonyPatch(typeof(MatchStatistics), "RecordGoal")]
    private static class ReliableShotGoalCountsPatch
    {
        [HarmonyPostfix]
        private static void Postfix(PlayerTeam byTeam)
        {
            if (!ReliableShotTrackingEnabled) return;
            IReadOnlyList<Player> players = PlayerRegistry.GetPlayers();
            for (int i = 0; i < players.Count; i++)
                if (players[i] && players[i].Team != byTeam && players[i].Role == PlayerRole.Goalie)
                    PublishReliablePlayerCounts(PlayerSnapshot.From(players[i]));
        }
    }

    private static PlayByPlayEvent RecordReliableShotEvent(TrackedShot shot, ShotActor actor, PlayByPlayEventType type,
        Vector3 position, Vector3 velocity, string outcome, string flags, float gameTime, int period)
    {
        Player player = PlayerRegistry.GetPlayerBySteamId(actor.Id);
        PlayByPlayEvent entry = RecordPlayByPlayEventInternal(type, player, position, velocity, outcome, flags,
            skipPossessionReset: true, gameTimeOverride: gameTime);
        if (entry == null)
        {
            // EndPlay/disconnect can resolve an attempt after the normal PBP
            // entry point stops accepting live events. Keep the captured actor.
            entry = new PlayByPlayEvent
            {
                EventId = _nextPlayByPlayEventId++, EventType = type, GameTime = gameTime, Period = period,
                PlayerSteamId = actor.Id, PlayerName = player ? player.Username : actor.Id,
                PlayerTeam = actor.Team, PlayerPosition = actor.IsGoalie ? "G" : "", Position = position,
                Velocity = velocity, ForceMagnitude = velocity.magnitude, Outcome = outcome, Flags = flags,
                Zone = DetermineEventZone(position, (PlayerTeam)actor.Team), Timestamp = DateTime.UtcNow
            };
            _playByPlayEvents.Add(entry);
        }
        entry.ShotId = shot.Id;
        entry.PlayerTeam = actor.Team;
        entry.Team = StatTeamLabel((PlayerTeam)actor.Team);
        entry.Period = period;
        ReliableShotEventData data = (ReliableShotEventData)shot.Tag;
        entry.PlaySequence = data.PlaySequence;
        entry.PuckNetworkId = data.PuckId;
        entry.PossessionSequence = data.ReleaseContext?.PossessionSequence ?? 0;
        if (type == PlayByPlayEventType.Shot && data.ReleaseContext != null)
        {
            PlayByPlayEvent captured = data.ReleaseContext;
            entry.TeamForwardsSteamID = captured.TeamForwardsSteamID;
            entry.TeamDefencemenSteamID = captured.TeamDefencemenSteamID;
            entry.TeamGoalieSteamID = captured.TeamGoalieSteamID;
            entry.OpposingTeamForwardsSteamID = captured.OpposingTeamForwardsSteamID;
            entry.OpposingTeamDefencemenSteamID = captured.OpposingTeamDefencemenSteamID;
            entry.OpposingTeamGoalieSteamID = captured.OpposingTeamGoalieSteamID;
            entry.ScoreState = captured.ScoreState;
            entry.TeamInPossession = captured.TeamInPossession;
            if (captured.PlayerSteamId == actor.Id) entry.PlayerPosition = captured.PlayerPosition;
        }
        if (actor.IsGoalie) entry.PlayerPosition = "G";
        if (type == PlayByPlayEventType.Shot) CancelTurnoverIfShotOccurred(entry);
        return entry;
    }

    private static PlayByPlayEvent CaptureShotReleaseContext(ShotActor actor)
    {
        Player player = PlayerRegistry.GetPlayerBySteamId(actor.Id);
        var captured = new PlayByPlayEvent
        {
            PlayerTeam = actor.Team, PlayerSteamId = actor.Id,
            PlayerPosition = actor.IsGoalie ? "G" : player ? GetPlayerPosition(player) : "",
            ScoreState = GetScoreState((PlayerTeam)actor.Team), TeamInPossession = StatTeamLabel(_currentTeamInPossession),
            PossessionSequence = _statPossessionSequence
        };
        CaptureTeamRosterData(captured, onlyOnIce: true);
        return captured;
    }

    private static void IncrementReliableTeamShot(PlayerTeam team, Vector3 origin, string shooter)
    {
        _teamShots.TryGetValue(team, out int count);
        _teamShots[team] = ++count;
        QueueStatUpdate("oomtm450_statsTEAM_SHOTS" + team, count.ToString());
        if (DetermineShotFlag(origin, team) != "HomePlate") return;
        _homePlateSogs.TryGetValue(shooter, out int individual);
        _homePlateSogs[shooter] = ++individual;
        QueueStatUpdate("oomtm450_statsHOME_PLATE_SOGS" + shooter, individual.ToString());
        _teamHomePlateSogs.TryGetValue(team, out int total);
        _teamHomePlateSogs[team] = ++total;
        QueueStatUpdate("oomtm450_statsTEAM_HOME_PLATE_SOGS" + team, total.ToString());
    }

    private static void AdjustReliableSaveBreakdown(string goalie, SaveSurface surface, bool homePlate, int delta)
    {
        LockDictionary<string, int> counts = surface == SaveSurface.Stick ? _stickSaves : surface == SaveSurface.Pad ? _padSaves :
            surface == SaveSurface.Body ? _bodySaves : null;
        string key = surface == SaveSurface.Stick ? "STICK_SAVES" : surface == SaveSurface.Pad ? "PAD_SAVES" : "BODY_SAVES";
        if (counts != null)
        {
            counts.TryGetValue(goalie, out int count);
            counts[goalie] = Math.Max(0, count + delta);
            QueueStatUpdate("oomtm450_stats" + key + goalie, counts[goalie].ToString());
        }
        if (!homePlate) return;
        _homePlateSaves.TryGetValue(goalie, out int saves);
        _homePlateSaves[goalie] = Math.Max(0, saves + delta);
        QueueStatUpdate("oomtm450_statsHOME_PLATE_SAVES" + goalie, _homePlateSaves[goalie].ToString());
        // A retracted save becomes a goal: it remains a home-plate shot faced.
        if (delta > 0)
        {
            _homePlateShots.TryGetValue(goalie, out int shots);
            _homePlateShots[goalie] = shots + 1;
            QueueStatUpdate("oomtm450_statsHOME_PLATE_SHOTS_FACED" + goalie, _homePlateShots[goalie].ToString());
        }
    }

}
