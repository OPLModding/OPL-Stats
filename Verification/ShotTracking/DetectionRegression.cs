using System;
using Codebase;
using OPLStats_Stats.Configs;

internal static partial class Program
{
    private static void DetectionRegression()
    {
        foreach (SaveSurface surface in new[] { SaveSurface.Pad, SaveSurface.Stick })
        foreach (bool delayed in new[] { false, true })
        foreach (bool confirmed in new[] { false, true })
        foreach (bool goal in new[] { false, true })
            Test($"{surface}: delayed release={delayed}, confirmed={confirmed}, goal={goal}", () => {
                var s = new Scenario(false);
                if (!delayed) s.Ledger.Release(Shooter, true, true, 0.01);
                s.Ledger.Touch(Goalie, surface == SaveSurface.Stick, true, surface, true, 2, 0.02);
                long shotId = s.Ledger.Current.Id;
                if (confirmed) s.Settle();
                if (delayed) s.Ledger.Release(Shooter, true, true, 0.01);
                // The native aggregated report describes the same physical hit.
                s.Ledger.Touch(Goalie, surface == SaveSurface.Stick, true, surface, true, 2, 0.02);
                s.Settle(0.2);
                if (goal) s.Ledger.Goal(Shooter, 0.3);
                Check(s.Ledger.Current.Id == shotId, "late launch created a second episode");
                Check(s.Counts.Attempts == 1 && s.Counts.Sog == 1 && s.Counts.Saves == (goal ? 0 : 1),
                    "delivery order changed shot/save totals");
            });

        Test("pre-impulse negative sample cannot reject an on-target launch", () => {
            var s = new Scenario();
            s.Ledger.Touch(Goalie, false, false, SaveSurface.Pad, true, 2, 0.02, incomingEvidenceKnown: false);
            s.Settle();
            Check(s.Counts.Sog == 1 && s.Counts.Pads == 1, "stale sample rejected save");
        });
        Test("inconclusive contact does not promote an off-target launch", () => {
            var s = new Scenario(false); s.Ledger.Release(Shooter, true, false, 0.01);
            s.Ledger.Touch(Goalie, false, true, SaveSurface.Pad, true, 2, 0.02, incomingEvidenceKnown: false);
            s.Settle();
            Check(s.Counts.Sog == 0 && s.Counts.Saves == 0, "stale positive invented save");
        });
        Test("release arriving after inconclusive contact retains the pad evidence", () => {
            var s = new Scenario(false);
            s.Ledger.Touch(Goalie, false, false, SaveSurface.Pad, true, 2, 0.02, incomingEvidenceKnown: false);
            s.Ledger.Release(Shooter, true, true, 0.01);
            s.Settle();
            Check(s.Counts.Pads == 1 && s.Counts.Attempts == 1 && s.Counts.Sog == 1, "orphan contact lost");
        });
        Test("release callback arriving after the physical contact still attaches the save", () => {
            var s = new Scenario(false);
            s.Ledger.Touch(Goalie, false, false, SaveSurface.Pad, true, 2, 0.02, incomingEvidenceKnown: false);
            // This is callback time, not the original collision time.
            s.Ledger.Release(Shooter, true, true, 0.20);
            s.Settle(0.3);
            Check(s.Counts.Pads == 1 && s.Counts.Attempts == 1 && s.Counts.Sog == 1,
                "late callback detached the physical save");
        });
        Test("late release merges with an already pending goalie stop", () => {
            var s = new Scenario();
            s.Contact(SaveSurface.Pad, 2, onTarget: true);
            long shotId = s.Ledger.Current.Id;
            s.Ledger.Release(Shooter, true, true, 0.20);
            s.Settle(0.3);
            Check(s.Ledger.Current.Id == shotId && s.Counts.Attempts == 1 && s.Counts.Sog == 1 && s.Counts.Saves == 1,
                "late release resolved the same pending stop as a new shot");
        });
        Test("known wide contact still rejects a late on-target release", () => {
            var s = new Scenario(false);
            s.Ledger.Touch(Goalie, false, false, SaveSurface.Pad, true, 2, 0.02);
            s.Ledger.Release(Shooter, true, true, 0.01); s.Settle();
            Check(s.Counts.Saves == 0 && s.Counts.Sog == 0, "known changed path ignored");
        });
        Test("late launch preserves an orphan pad hit before a later stick clearance", () => {
            var s = new Scenario(false);
            s.Ledger.Touch(Goalie, false, false, SaveSurface.Pad, true, 2, 0.02, incomingEvidenceKnown: false);
            s.Ledger.Touch(Goalie, true, false, SaveSurface.Stick, true, 3, 0.03, incomingEvidenceKnown: false);
            s.Ledger.Release(Shooter, true, true, 0.01); s.Settle();
            Check(s.Counts.Attempts == 1 && s.Counts.Pads == 1 && s.Counts.Sticks == 0, "clearance replaced initial pad evidence");
        });
        foreach (bool confirmed in new[] { false, true })
            Test("attacker body brush cannot manufacture rebound, confirmed=" + confirmed, () => {
                var s = new Scenario(); s.Contact(SaveSurface.Pad);
                if (confirmed) s.Settle();
                s.Ledger.Touch(Shooter, false, true, SaveSurface.Body, true, 3, 0.2);
                s.Ledger.Goal(Shooter, 0.3);
                Check(s.Counts.Attempts == 1 && s.Counts.Sog == 1 && s.Counts.Saves == 0,
                    "body brush retained a save and added a goal shot");
            });
        Test("same-step attacking stick report alone cannot manufacture rebound", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad, 2);
            s.Ledger.Touch(Shooter, true, true, SaveSurface.Stick, true, 2, 0.02);
            s.Ledger.Goal(Shooter, 0.03);
            Check(s.Counts.Sog == 1 && s.Counts.Saves == 0, "same-step touch split shot");
        });
        foreach (bool confirmed in new[] { false, true })
            Test("teammate body redirect changes scorer within the same shot, confirmed=" + confirmed, () => {
                var s = new Scenario(); s.Contact(SaveSurface.Pad);
                long shotId = s.Ledger.Current.Id;
                if (confirmed) s.Settle();
                s.Ledger.Touch(Tip, false, true, SaveSurface.Body, true, 3, 0.2);
                s.Ledger.Goal(Tip, 0.3);
                Check(s.Ledger.Current.Id == shotId && s.Ledger.Current.Shooter.Id == Tip.Id &&
                    s.Counts.Attempts == 1 && s.Counts.Sog == 1 && s.Counts.Saves == 0, "body redirect split episode");
            });
        Test("old release cannot replace a newer rebound", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Pad);
            s.Ledger.Touch(Tip, true, true, SaveSurface.Stick, true, 3, 0.2);
            s.Ledger.Release(Tip, true, true, 0.21);
            long rebound = s.Ledger.Current.Id;
            s.Ledger.Release(Shooter, true, true, 0.01);
            s.Ledger.Touch(Goalie, true, true, SaveSurface.Stick, true, 4, 0.3); s.Settle(0.4);
            Check(s.Ledger.Current.Id == rebound && s.Ledger.Current.Shooter.Id == Tip.Id &&
                s.Counts.Saves == 2 && s.Counts.Sog == 2, "stale launch replaced rebound");
        });
        Test("duplicate original release after confirmation does not change stick owner", () => {
            var s = new Scenario(); s.Contact(SaveSurface.Stick); s.Settle();
            s.Ledger.Release(Shooter, true, true, 0.01);
            Check(s.Ledger.LastStickToucher.Id == Goalie.Id && s.Counts.Sog == 1, "late release rewound ownership");
        });

        Test("incoming evidence rejects samples predating a launch or a same-step impulse", () => {
            Check(!ShotIncomingEvidence.IsKnown(true, -1, 5, false, 0, 0.05, false), "stationary pre-launch sample deemed conclusive");
            Check(!ShotIncomingEvidence.IsKnown(true, 5, 5, true, 0.01, 0.05, true), "same-step stick contact ignored");
            Check(!ShotIncomingEvidence.IsKnown(true, -1, 5, true, 0.05, 0.05, false), "same-step launch deemed older than sample");
            Check(!ShotIncomingEvidence.IsKnown(false, -1, 5, true, 0.01, 0.05, true), "missing pre-step sample trusted");
            Check(ShotIncomingEvidence.IsKnown(true, -1, 5, true, 0.01, 0.05, false), "valid negative incoming evidence lost");
            Check(ShotIncomingEvidence.IsKnown(true, -1, 5, false, 0, 0.05, true), "positive unreleased recovery rejected");
        });
        Test("unknown pre-launch sample is repaired using the delayed original release", () => {
            var s = new Scenario(false);
            bool known = ShotIncomingEvidence.IsKnown(true, -1, 2, false, 0, 0.02, false);
            s.Ledger.Touch(Goalie, false, false, SaveSurface.Pad, true, 2, 0.02, known);
            s.Ledger.Release(Shooter, true, true, 0.01); s.Settle();
            Check(s.Counts.Sog == 1 && s.Counts.Pads == 1, "pre-shot zero velocity rejected close shot");
        });

        Test("server config adds default tolerance and preserves custom/zero values", () => {
            Check(ServerConfig.SetConfig("{}").SogTolerance == 0.35f, "old config missing default");
            foreach (float value in new[] { 0f, 0.03f, 0.35f, 0.8f })
            {
                var config = new ServerConfig { SogTolerance = value };
                var loaded = ServerConfig.SetConfig(config.ToString());
                loaded.UpdateDefaultValues(new OldServerConfig());
                Check(loaded.SogTolerance == value, "server value not retained");
            }
        });
        Test("invalid server tolerances normalize to finite default", () => {
            foreach (float value in new[] { -1f, float.NaN, float.NegativeInfinity, float.PositiveInfinity })
            {
                var config = new ServerConfig { SogTolerance = value };
                config.UpdateDefaultValues(new OldServerConfig());
                Check(config.SogTolerance == 0.35f, "invalid config propagated");
            }
        });
        Test("configured SOG boundary includes puck mesh width and height independently", () => {
            const float halfWidth = 1.6372473f, top = 1.6030261f, radius = 0.152f, halfHeight = 0.05f;
            foreach (float tolerance in new[] { 0f, 0.03f, 0.35f, 0.8f })
            {
                float right = halfWidth + radius + tolerance, high = top + halfHeight + tolerance;
                Check(ShotOpeningGeometry.Contains(right, high, halfWidth, top, radius, halfHeight, tolerance), "edge excluded");
                Check(ShotOpeningGeometry.Contains(-right, high, halfWidth, top, radius, halfHeight, tolerance), "left/right differ");
                Check(!ShotOpeningGeometry.Contains(right + 0.001f, high, halfWidth, top, radius, halfHeight, tolerance), "wide path accepted");
                Check(!ShotOpeningGeometry.Contains(0, high + 0.001f, halfWidth, top, radius, halfHeight, tolerance), "high path accepted");
            }
            Check(!ShotOpeningGeometry.Contains(0, top + 0.1f, halfWidth, top, radius, halfHeight, 0), "radius treated as puck height");
        });
        Test("wider tolerance admits borderline saves but still needs a goalie stop", () => {
            foreach (float tolerance in new[] { 0f, 0.35f })
            foreach (bool goalieStop in new[] { false, true })
            {
                bool target = ShotOpeningGeometry.Contains(1.95f, 0.05f, 1.6372473f, 1.6030261f, 0.152f, 0.05f, tolerance);
                var s = new Scenario(false); s.Ledger.Release(Shooter, true, target, 0.01);
                if (goalieStop) s.Ledger.Touch(Goalie, false, target, SaveSurface.Pad, true, 2, 0.02);
                s.Settle();
                Check(s.Counts.Attempts == 1 && s.Counts.Sog == (goalieStop && tolerance > 0 ? 1 : 0), "tolerance awarded unsupported SOG");
            }
        });
        Test("release history retains original physics clock despite delayed native delivery", () => {
            var releases = new ShotReleaseHistory();
            releases.Record(Shooter.Id, 50f, 1.25, 125);
            releases.Record(Goalie.Id, 50.1f, 1.35, 135);
            Check(releases.TryFind(Shooter.Id, 50f, out double at, out long step) && at == 1.25 && step == 125,
                "launch clock changed to delivery clock");
            Check(!releases.TryFind(Tip.Id, 50f, out _, out _), "mixed players' releases");
        });
        Test("release history stays bounded and chooses latest merged exit", () => {
            var releases = new ShotReleaseHistory();
            for (int i = 0; i < 100; i++) releases.Record(Shooter.Id, i, i * 0.01, i);
            Check(!releases.TryFind(Shooter.Id, 1f, out _, out _), "history is unbounded");
            Check(releases.TryFind(Shooter.Id, 99f, out _, out long step) && step == 99, "latest exit lost");
            releases.Record(Shooter.Id, 99f, 1.1, 110);
            Check(releases.TryFind(Shooter.Id, 99f, out _, out step) && step == 110, "native merged exit used old step");
        });
    }
}
