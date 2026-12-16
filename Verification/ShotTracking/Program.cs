using System;
using System.Collections.Generic;
using System.Diagnostics;
using Codebase;

internal static partial class Program
{
    private static readonly ShotActor Shooter = new ShotActor("shooter", 1, false);
    private static readonly ShotActor Tip = new ShotActor("tip", 1, false);
    private static readonly ShotActor Goalie = new ShotActor("goalie", 2, true);
    private static readonly ShotActor Defender = new ShotActor("defender", 2, false);
    private static int passed;

    private sealed class Sink : IShotTrackingSink
    {
        internal int Attempts, Sog, Saves, Pads, Sticks, Bodies, Unknown, Blocks, Retracted;
        internal long NextId;
        internal readonly HashSet<long> AttemptIds = new HashSet<long>();
        public void Started(TrackedShot shot) { }
        public void ShooterChanged(TrackedShot shot, ShotActor previous) { }
        public void Resolved(TrackedShot shot)
        {
            if (shot.Resolution == ShotResolution.Cancelled) return;
            if (!shot.AttemptRecorded)
            {
                Check(AttemptIds.Add(shot.Id), "duplicate attempt ID");
                shot.AttemptRecorded = true; Attempts++;
            }
            if ((shot.Resolution == ShotResolution.Saved || shot.Resolution == ShotResolution.Goal) && !shot.SogRecorded)
            { shot.SogRecorded = true; Sog++; }
            if (shot.Resolution == ShotResolution.Saved && !shot.SaveRecorded)
            {
                shot.SaveRecorded = true; Saves++;
                switch (shot.Surface)
                {
                    case SaveSurface.Pad: Pads++; break;
                    case SaveSurface.Stick: Sticks++; break;
                    case SaveSurface.Body: Bodies++; break;
                    default: Unknown++; break;
                }
            }
            if (shot.Resolution == ShotResolution.Blocked) Blocks++;
        }
        public void SaveRetracted(TrackedShot shot)
        {
            if (!shot.SaveRecorded) return;
            shot.SaveRecorded = false; Saves--; Retracted++;
            switch (shot.Surface)
            {
                case SaveSurface.Pad: Pads--; break;
                case SaveSurface.Stick: Sticks--; break;
                case SaveSurface.Body: Bodies--; break;
                default: Unknown--; break;
            }
        }
    }

    private sealed class Scenario
    {
        internal readonly Sink Counts = new Sink();
        internal readonly ShotTrackingLedger Ledger;
        internal Scenario(bool release = true)
        {
            Ledger = new ShotTrackingLedger(Counts, () => ++Counts.NextId);
            Ledger.Touch(Shooter, true, false, SaveSurface.Unknown, false, 0, 0);
            if (release) Ledger.Release(Shooter, true, true, 0.01);
        }
        internal void Contact(SaveSurface surface, long step = 1, bool onTarget = true)
            => Ledger.Touch(Goalie, surface == SaveSurface.Stick, onTarget, surface, true, step, step * 0.01);
        internal void Settle(double time = 0.1)
        {
            Ledger.Step(false, false, time);
            Ledger.Step(false, false, time + 0.05);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Test(string name, Action action)
    {
        action(); passed++; Console.WriteLine("PASS " + name);
    }

    public static void Main()
    {
        foreach (SaveSurface surface in new[] { SaveSurface.Pad, SaveSurface.Stick, SaveSurface.Body, SaveSurface.Unknown })
            Test("on-target " + surface + " save", () => {
                var s = new Scenario(); s.Contact(surface); s.Settle();
                Check(s.Counts.Saves == 1 && s.Counts.Sog == 1 && s.Counts.Attempts == 1, "save accounting");
                Check(s.Ledger.Current.Surface == surface, "surface");
            });

        Test("repeated enter/stay contacts count once", () => {
            var s = new Scenario();
            for (int i = 0; i < 100; i++) s.Contact(SaveSurface.Pad);
            s.Settle(); s.Contact(SaveSurface.Pad, 20); s.Settle(0.4);
            Check(s.Counts.Saves == 1 && s.Counts.Attempts == 1, "duplicate save");
        });
        Test("pad then later stick clearance remains pad", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad); s.Contact(SaveSurface.Stick, 2);
            s.Ledger.Release(Goalie, false, false, 0.03); s.Settle();
            Check(s.Counts.Pads == 1 && s.Counts.Sticks == 0, "clearance overwrote pad");
        });
        Test("simultaneous pad/stick contact is uncertain", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad); s.Contact(SaveSurface.Stick); s.Settle();
            Check(s.Counts.Unknown == 1 && s.Counts.Pads + s.Counts.Sticks == 0, "guessed simultaneous contact");
        });
        Test("late physical evidence refines aggregated native touch", () => {
            var s = new Scenario(); s.Ledger.Touch(Goalie, false, true, SaveSurface.Unknown, false, 1, 0.02);
            s.Ledger.AddSurfaceEvidence(Goalie, SaveSurface.Pad, 1); s.Settle();
            Check(s.Counts.Pads == 1, "pad evidence missed");
        });
        Test("wide shot touched by goalie is not a save", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Stick, onTarget: false); s.Settle();
            Check(s.Counts.Saves == 0 && s.Counts.Sog == 0 && s.Counts.Attempts == 1, "wide shot awarded save");
        });
        Test("recover missing native release", () => {
            var s = new Scenario(false); s.Contact(SaveSurface.Pad); s.Settle();
            Check(s.Counts.Pads == 1 && s.Counts.Sog == 1, "unreleased shot lost");
        });
        Test("release establishes a shooter when the pre-play touch was missed", () => {
            var sink = new Sink(); var ledger = new ShotTrackingLedger(sink, () => ++sink.NextId);
            ledger.Release(Shooter, false, false, 0.1);
            ledger.Touch(Goalie, false, true, SaveSurface.Pad, true, 2, 0.2);
            ledger.EndPlay();
            Check(sink.Pads == 1 && sink.Attempts == 1, "faceoff release attribution lost");
        });
        Test("no shooter means no invented save", () => {
            var sink = new Sink(); var ledger = new ShotTrackingLedger(sink, () => ++sink.NextId);
            ledger.Touch(Goalie, false, true, SaveSurface.Pad, true, 1, 1); ledger.EndPlay();
            Check(sink.Attempts + sink.Saves == 0, "invented shooter");
        });
        Test("stale attacking touch cannot create a save", () => {
            var s = new Scenario(false); s.Ledger.Touch(Goalie, false, true, SaveSurface.Pad, true, 1, 20); s.Settle(21);
            Check(s.Counts.Saves == 0, "stale shooter used");
        });
        Test("goal-bound deflection is pending, not an immediate save", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad);
            for (int i = 0; i < 500; i++) s.Ledger.Step(true, false, 0.1 + i * 0.01);
            Check(s.Counts.Saves == 0, "still-threatening puck counted");
        });
        Test("dribble into net before confirmation", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad); s.Ledger.Goal(Shooter, 0.2);
            Check(s.Counts.Saves == 0 && s.Counts.Sog == 1 && s.Counts.Attempts == 1, "goal counted as save");
        });
        Test("same-shot goal retracts an already confirmed save", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad); s.Settle(); s.Ledger.Goal(Shooter, 0.5);
            Check(s.Counts.Saves == 0 && s.Counts.Pads == 0 && s.Counts.Retracted == 1 && s.Counts.Sog == 1 && s.Counts.Attempts == 1,
                "save rollback accounting");
        });
        Test("new shooter rebound keeps first save", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad);
            s.Ledger.Touch(Tip, true, true, SaveSurface.Unknown, false, 2, 0.2);
            s.Ledger.Release(Tip, true, true, 0.21); s.Ledger.Goal(Tip, 0.3);
            Check(s.Counts.Saves == 1 && s.Counts.Sog == 2 && s.Counts.Attempts == 2, "rebound conflated with original shot");
        });
        Test("same shooter rebound is a separate attempt", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad);
            s.Ledger.Touch(Shooter, true, true, SaveSurface.Unknown, false, 2, 0.2);
            s.Ledger.Release(Shooter, true, true, 0.21); s.Contact(SaveSurface.Stick, 30); s.Settle(0.4);
            Check(s.Counts.Saves == 2 && s.Counts.Sog == 2 && s.Counts.Attempts == 2, "same shooter rebound lost");
        });
        Test("same shooter rebound goal survives a missing release notification", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad);
            s.Ledger.Touch(Shooter, true, true, SaveSurface.Stick, true, 2, 0.2);
            s.Ledger.Goal(Shooter, 0.3);
            Check(s.Counts.Saves == 1 && s.Counts.Sog == 2 && s.Counts.Attempts == 2, "rebound erased prior save");
        });
        Test("same shooter rebound save survives a missing release notification", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad); s.Settle();
            s.Ledger.Touch(Shooter, true, true, SaveSurface.Stick, true, 2, 0.2);
            s.Contact(SaveSurface.Stick, 30); s.Settle(0.4);
            Check(s.Counts.Saves == 2 && s.Counts.Attempts == 2, "unreleased rebound save lost");
        });
        Test("late on-target evidence upgrades a missed attempt without doubling it", () => {
            var s = new Scenario(); s.Settle(); s.Contact(SaveSurface.Pad, 30); s.Settle(0.4);
            Check(s.Counts.Saves == 1 && s.Counts.Attempts == 1 && s.Counts.Sog == 1, "late evidence duplicated attempt");
        });
        Test("a defender's new play does not erase a prior save on an own goal", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad); s.Settle();
            s.Ledger.Touch(Defender, true, false, SaveSurface.Stick, true, 2, 0.2);
            s.Ledger.Goal(default(ShotActor), 0.3);
            Check(s.Counts.Saves == 1 && s.Counts.Retracted == 0, "prior save incorrectly erased");
        });
        Test("late goal upgrades a missed attempt without doubling it", () => {
            var s = new Scenario(); s.Settle(); s.Ledger.Goal(Shooter, 0.4);
            Check(s.Counts.Attempts == 1 && s.Counts.Sog == 1, "late goal duplicated attempt");
        });
        Test("native stick evidence works without a raw collision callback", () => {
            var s = new Scenario(); s.Ledger.Touch(Goalie, true, true, SaveSurface.Stick, true, 1, 0.1); s.Settle();
            Check(s.Counts.Sticks == 1, "native stick evidence lost");
        });
        Test("defender deflection onto goalie is a save without a block", () => {
            var s = new Scenario(); s.Ledger.Touch(Defender, false, true, SaveSurface.Body, true, 1, 0.1);
            s.Contact(SaveSurface.Pad, 2); s.Settle();
            Check(s.Counts.Saves == 1 && s.Counts.Blocks == 0 && s.Counts.Attempts == 1, "deflection counted as block");
        });
        Test("actual defender block", () => {
            var s = new Scenario(); s.Ledger.Touch(Defender, false, true, SaveSurface.Body, true, 1, 0.1); s.Settle();
            Check(s.Counts.Blocks == 1 && s.Counts.Saves == 0 && s.Counts.Sog == 0, "block counted as save");
        });
        Test("attacking tip changes shooter without doubling attempts", () => {
            var s = new Scenario(); s.Ledger.Touch(Tip, false, true, SaveSurface.Body, true, 1, 0.1);
            s.Contact(SaveSurface.Pad, 2); s.Settle();
            Check(s.Ledger.Current.Shooter.Id == Tip.Id && s.Counts.Attempts == 1, "tip attribution");
        });
        Test("control confirms a save once", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad); s.Ledger.Control(Goalie); s.Ledger.Control(Goalie); s.Settle();
            Check(s.Counts.Saves == 1, "duplicate control");
        });
        Test("recovered possession cancels a dribble, not a shot attempt", () => {
            var s = new Scenario(); s.Ledger.Touch(Shooter, true, true, SaveSurface.Stick, true, 2, 0.1); s.Ledger.EndPlay();
            Check(s.Counts.Attempts == 0 && s.Counts.Sog == 0, "dribble attempt");
        });
        Test("EndPlay resolves one pending save", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Body); s.Ledger.EndPlay(); s.Ledger.EndPlay();
            Check(s.Counts.Saves == 1 && s.Counts.Attempts == 1, "end play duplicate");
        });
        Test("different pucks have independent accounting", () => {
            var a = new Scenario(); var b = new Scenario(); a.Contact(SaveSurface.Pad); b.Contact(SaveSurface.Stick); a.Settle(); b.Settle();
            Check(a.Counts.Pads == 1 && b.Counts.Sticks == 1 && a.Counts.Saves == 1 && b.Counts.Saves == 1, "cross-puck state");
        });
        Test("physics rate does not change confirmation outcome", () => {
            foreach (int hz in new[] { 30, 60, 120, 360 })
            {
                var s = new Scenario(); s.Contact(SaveSurface.Pad);
                for (int i = 0; i < hz; i++) s.Ledger.Step(false, false, 0.1 + (double)i / hz);
                Check(s.Counts.Saves == 1 && s.Counts.Pads == 1, "tick-rate dependent result");
            }
        });
        Test("idle pending updates allocate no managed memory", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad);
            for (int i = 0; i < 1000; i++) s.Ledger.Step(true, false, 0.1);
            long before = GC.GetAllocatedBytesForCurrentThread();
            var timer = Stopwatch.StartNew();
            for (int i = 0; i < 1000000; i++) s.Ledger.Step(true, false, 0.1);
            timer.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Check(allocated <= 128, "per-tick allocations: " + allocated);
            Console.WriteLine($"  1,000,000 ledger updates: {timer.Elapsed.TotalMilliseconds:F2} ms; {allocated} bytes (timer included)");
        });
        Test("random contact sequences preserve accounting invariants", () => {
            var random = new Random(82439);
            for (int run = 0; run < 1000; run++)
            {
                var s = new Scenario();
                for (int i = 1; i < 100; i++)
                {
                    double now = i * 0.1;
                    switch (random.Next(8))
                    {
                        case 0: s.Contact((SaveSurface)random.Next(4), i, random.Next(2) == 0); break;
                        case 1: s.Ledger.Step(random.Next(2) == 0, false, now); break;
                        case 2: s.Ledger.Touch(Shooter, true, true, SaveSurface.Stick, true, i, now); break;
                        case 3: s.Ledger.Release(Shooter, true, true, now); break;
                        case 4: s.Ledger.Goal(Shooter, now); break;
                        case 5: s.Ledger.Control(Goalie); break;
                        case 6: s.Ledger.EndPlay(); break;
                        case 7: s.Ledger.Pass(Shooter); break;
                    }
                    Check(s.Counts.Saves >= 0 && s.Counts.Sog >= s.Counts.Saves && s.Counts.Attempts >= s.Counts.Sog,
                        "shot/save balance");
                    Check(s.Counts.Pads + s.Counts.Sticks + s.Counts.Bodies + s.Counts.Unknown == s.Counts.Saves,
                        "surface balance");
                }
            }
        });
        DetectionRegression();
        NativeBindings.Verify();
        Console.WriteLine($"{passed} verification scenarios passed.");
    }
}
