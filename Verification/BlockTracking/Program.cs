using System;
using System.Text.Json;
using Codebase;
using OPLStats_Stats;

internal static class Program
{
    private static int passed;
    private const string DefenderId = "defender";
    private static readonly PlayerSnapshot Defender = new PlayerSnapshot(DefenderId, PlayerTeam.Blue, PlayerRole.Attacker);
    private static PlayerResult Register(int blocks)
    {
        var result = new PlayerResult();
        result.skater.blockedShots = blocks;
        MatchStatisticsRegistry.Results[(DefenderId, PlayerTeam.Blue)] = result;
        return result;
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static int JsonBlocks(int? offlineFallback = null)
    {
        using JsonDocument json = JsonDocument.Parse(Stats.SerializePlayerStats(DefenderId, PlayerTeam.Blue, offlineFallback));
        return json.RootElement.GetProperty("blocks").GetInt32();
    }

    private static void Test(string name, Action run)
    {
        Stats.Reset(); run(); passed++; Console.WriteLine("PASS " + name);
    }

    private sealed class NativeRecordingSink : IShotTrackingSink
    {
        internal long NextId;
        public void Started(TrackedShot shot) { shot.Tag = null; }
        public void SaveRetracted(TrackedShot shot) { }
        public void ShooterChanged(TrackedShot shot, ShotActor previous) { }
        public void Resolved(TrackedShot shot)
        {
            shot.AttemptRecorded = shot.Resolution != ShotResolution.Cancelled;
            shot.SogRecorded = shot.Resolution == ShotResolution.Saved || shot.Resolution == ShotResolution.Goal;
            shot.SaveRecorded = shot.Resolution == ShotResolution.Saved;
            if (shot.Resolution != ShotResolution.Blocked) return;
            // Model the native recorder, not the mod cache. Only production
            // PublishReliablePlayerCounts is allowed to populate that cache.
            var actor = new PlayerSnapshot(shot.Stopper.Id, (PlayerTeam)shot.Stopper.Team, PlayerRole.Attacker);
            MatchStatisticsRegistry.GetPlayerResult(actor.SteamId, actor.Team).skater.blockedShots++;
            Stats.Publish(actor);
        }
    }

    public static void Main()
    {
        Test("native block total populates the mod cache and client update", () => {
            Register(3); Stats.Publish(Defender);
            Check(Stats.ReadBlocks(DefenderId) == 3, "live cache lost native blocks");
            Check(Stats.QueuedUpdates["oomtm450_statsBLOCK" + DefenderId] == "3", "missing block notification");
        });
        Test("connected-player snapshot bypasses a stale zero mod cache", () => {
            Register(3); Stats.SeedBlocks(DefenderId, 0);
            Check(JsonBlocks() == 3, "connected player exported stale zero");
        });
        Test("offline fallback and connected registry produce identical JSON totals", () => {
            Register(3); int connected = JsonBlocks();
            MatchStatisticsRegistry.Results.Clear();
            Check(JsonBlocks(3) == connected, "connection state changed the block total");
        });
        Test("native zero overrides stale cached and fallback counts", () => {
            Register(0); Stats.SeedBlocks(DefenderId, 8);
            Check(JsonBlocks(6) == 0, "combined stale counts with official zero");
            Stats.Publish(Defender);
            Check(Stats.ReadBlocks(DefenderId) == 0, "cache did not accept native zero");
        });
        Test("repeated publication neither increments native totals nor duplicates block updates", () => {
            PlayerResult native = Register(3);
            for (int i = 0; i < 100; i++) Stats.Publish(Defender);
            Check(native.skater.blockedShots == 3 && JsonBlocks() == 3 && Stats.ReadBlocks(DefenderId) == 3, "double counting");
            Check(Stats.BlockNotifications == 1, "redundant unchanged block updates");
        });
        Test("a second block updates the cache and queued total", () => {
            PlayerResult native = Register(1); Stats.Publish(Defender);
            native.skater.blockedShots++; Stats.Publish(Defender);
            Check(JsonBlocks() == 2 && Stats.ReadBlocks(DefenderId) == 2 && Stats.BlockNotifications == 2, "second block lost");
        });
        Test("playing goalie retains blocks earned earlier as a skater", () => {
            Register(2); Stats.Publish(new PlayerSnapshot(DefenderId, PlayerTeam.Blue, PlayerRole.Goalie));
            Check(JsonBlocks() == 2 && Stats.ReadBlocks(DefenderId) == 2, "role switch erased blocks");
        });
        Test("exact team registry wins over a stale player-wide cache", () => {
            Register(2); var red = new PlayerResult(); red.skater.blockedShots = 5;
            MatchStatisticsRegistry.Results[(DefenderId, PlayerTeam.Red)] = red;
            Stats.SeedBlocks(DefenderId, 9);
            Check(Stats.SelectSnapshotBlocks(DefenderId, PlayerTeam.Blue) == 2 &&
                Stats.SelectSnapshotBlocks(DefenderId, PlayerTeam.Red) == 5, "cross-team block counts");
        });
        Test("missing official stats retain the mod fallback", () => {
            Stats.SeedBlocks(DefenderId, 4);
            Check(JsonBlocks() == 4, "missing registry erased tracked blocks");
            Stats.Publish(Defender);
            Check(Stats.ReadBlocks(DefenderId) == 4, "publication without a registry erased blocks");
        });
        Test("incomplete native role data retains the available fallback", () => {
            Register(0).skater = null; Stats.SeedBlocks(DefenderId, 4); Stats.Publish(Defender);
            Check(JsonBlocks() == 4 && Stats.ReadBlocks(DefenderId) == 4, "incomplete record erased blocks");
            Check(JsonBlocks(6) == 6, "offline native fallback ignored");
        });
        Test("players without block data export zero", () => Check(JsonBlocks() == 0, "missing default zero"));
        Test("client and legacy mode retain the supplied mod total", () => {
            Register(0); Stats.SeedBlocks(DefenderId, 4); Stats.ReliableShotTrackingEnabled = false;
            Check(JsonBlocks() == 4, "client/legacy total was replaced by a server-only registry");
            Check(JsonBlocks(6) == 6, "legacy offline fallback changed");
        });
        Test("blocked-shot ledger resolution reaches the production cache and JSON selector", () => {
            Register(0); var sink = new NativeRecordingSink();
            var ledger = new ShotTrackingLedger(sink, () => ++sink.NextId);
            var shooter = new ShotActor("shooter", (int)PlayerTeam.Red, false);
            var blocker = new ShotActor(DefenderId, (int)PlayerTeam.Blue, false);
            ledger.Release(shooter, true, true, 0);
            ledger.Touch(blocker, false, true, SaveSurface.Body, true, 1, 0.1);
            ledger.Step(false, false, 0.2); ledger.Step(false, false, 0.3);
            ledger.EndPlay(); ledger.EndPlay(); Stats.Publish(Defender);
            Check(JsonBlocks() == 1 && Stats.ReadBlocks(DefenderId) == 1, "production cache/export lost block");
        });
        Test("deflection continuing onto the goalie does not become a defender block", () => {
            Register(0); var sink = new NativeRecordingSink();
            var ledger = new ShotTrackingLedger(sink, () => ++sink.NextId);
            ledger.Release(new ShotActor("shooter", (int)PlayerTeam.Red, false), true, true, 0);
            ledger.Touch(new ShotActor(DefenderId, (int)PlayerTeam.Blue, false), false, true, SaveSurface.Body, true, 1, 0.1);
            ledger.Touch(new ShotActor("goalie", (int)PlayerTeam.Blue, true), false, true, SaveSurface.Pad, true, 2, 0.2);
            ledger.EndPlay(); Stats.Publish(Defender);
            Check(JsonBlocks() == 0 && Stats.ReadBlocks(DefenderId) == 0, "failed block counted as successful");
        });
        Console.WriteLine($"{passed} block publication/export scenarios passed using production counter code.");
    }
}
