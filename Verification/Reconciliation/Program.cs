using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Codebase;
using UnityEngine;

internal static class Program
{
    public static void Main(string[] args) => OPLStats_Stats.Stats.RunVerification(args.FirstOrDefault());
}

namespace OPLStats_Stats
{
    public partial class Stats
    {
        private static int passed;
        private static Player Red, Blue, RedMate;
        private static readonly MatchStatistics Native = new();

        private static void Check(bool value, string message)
        { if (!value) throw new InvalidOperationException(message); }

        private static void Test(string name, Action action)
        { ResetTest(); action(); passed++; Console.WriteLine("PASS " + name); }

        private static void ResetTest()
        {
            ResetGoalReconciliation(); ResetPossessionTransfers();
            _stableBoxscoreCounts = null;
            _goals.Clear(); _playByPlayEvents.Clear(); MatchStatisticsRegistry.Results.Clear();
            Native.goalRecords.Clear(); Native.Recorded = null;
            _takeaways.Clear(); _turnovers.Clear(); _sog.Clear(); _blocks.Clear(); _homePlateSogs.Clear(); _shotAttempts.Clear();
            _homePlateShots.Clear();
            _onIceTeamShotAttempts.Clear(); _plusMinus.Clear(); _teamTakeaways.Clear(); _teamTurnovers.Clear();
            _teamShots.Clear(); _teamHomePlateSogs.Clear(); _teamShotAttempts.Clear(); _savePerc.Clear();
            _lastEvent = null; _nextPlayByPlayEventId = 0; Now = 10; Period = 1;
            _logic = true; _paused = _isShootoutActive = false; ReliableShotTrackingEnabled = true; _goalLedgerOwnsMatch = true;
            EventCalls = EventFailureCall = Notifications = AnalyticsChanges = Exports = Resets = 0;
            _exportedAtGameOver = _exportedAtResetGameState = false; Lifecycle.Clear();
            CurrentNetworkBehaviourSingleton<GameManager>.Instance = new();
            PuckApi.Players.Clear(); PuckApi.ActivePuck = new();
            Red = AddPlayer("red", PlayerTeam.Red); Blue = AddPlayer("blue", PlayerTeam.Blue); RedMate = AddPlayer("mate", PlayerTeam.Red);
            foreach (Player player in PuckApi.Players) MatchStatisticsRegistry.Add(PlayerSnapshot.From(player));
        }

        private static Player AddPlayer(string id, PlayerTeam team, bool goalie = false)
        {
            var player = new Player { SteamId = id, Username = id, Team = team, Role = goalie ? PlayerRole.Goalie : PlayerRole.Attacker, Position = goalie ? "G" : "C" };
            PuckApi.Players.Add(player); return player;
        }

        private static GoalInfo Goal(PlayerSnapshot? scorer = null, PlayByPlayEvent shot = null, bool ownGoal = false)
            => CommitConfirmedGoal(PlayerTeam.Red, ownGoal ? null : scorer ?? PlayerSnapshot.From(Red), null, null,
                PuckApi.ActivePuck, Native, shot, null, "native");

        private static GoalInfo RecordedNativeGoal(bool own = false)
        {
            PlayerSnapshot? scorer = own ? null : PlayerSnapshot.From(Red);
            var recording = CaptureNativeGoalRecording(Native, PlayerTeam.Red, scorer, PlayerSnapshot.From(RedMate), null);
            Native.goalRecords.Add(new object());
            if (scorer.HasValue) MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red).skater.goals++;
            MatchStatisticsRegistry.GetPlayerResult("mate", PlayerTeam.Red).skater.primaryAssists++;
            foreach (Player goalie in PuckApi.Players.Where(p => p.Team == PlayerTeam.Blue && p.Role == PlayerRole.Goalie))
                MatchStatisticsRegistry.Add(PlayerSnapshot.From(goalie)).goalie.goalsAgainst++;
            GoalInfo goal = CommitConfirmedGoal(PlayerTeam.Red, scorer, PlayerSnapshot.From(RedMate), null,
                PuckApi.ActivePuck, Native, null, null, "native");
            AttachNativeGoalRecording(goal, recording);
            return goal;
        }

        private static PlayByPlayEvent KnownShot(string id = "red", bool sog = true)
        {
            var shot = new PlayByPlayEvent { EventId = _nextPlayByPlayEventId++, EventType = PlayByPlayEventType.Shot,
                ShotId = ++_nextReliableShotId, PlayerSteamId = id, PlayerTeam = (int)PlayerTeam.Red, Outcome = sog ? "goal" : "missed",
                Period = Period, PlaySequence = _statPlaySequence, PuckNetworkId = PuckApi.ActivePuck.NetworkObjectId,
                GameTime = Now, NativeSogCredited = sog, NativeAttemptCredited = true };
            _playByPlayEvents.Add(shot);
            return shot;
        }

        private static int Counter<TKey>(LockDictionary<TKey, int> counters, TKey key)
            => counters.TryGetValue(key, out int count) ? count : 0;

        private static PlayByPlayEvent CancellationShot(float time = 10, int period = 1, ulong puck = 17)
            => new PlayByPlayEvent { EventType = PlayByPlayEventType.Shot, PlayerSteamId = Blue.SteamId,
                PlayerTeam = (int)PlayerTeam.Blue, Period = period, PlaySequence = _statPlaySequence, PossessionSequence = _statPossessionSequence, PuckNetworkId = puck, GameTime = time };

        internal static void RunVerification(string fixtureDirectory)
        {
            Test("body-redirect goal transfers owned shot credits without changing team totals", () => {
                Native.RecordShotOnGoal(PlayerSnapshot.From(Red)); Native.RecordShotAttempt(PlayerSnapshot.From(Red));
                var shot = KnownShot(); shot.Flags = "HomePlate";
                _shotAttempts[Red.SteamId] = 1; _teamShotAttempts[PlayerTeam.Red] = 1;
                _teamShots[PlayerTeam.Red] = 1; _homePlateSogs[Red.SteamId] = 1; _teamHomePlateSogs[PlayerTeam.Red] = 1;
                TransferReliableShotCredit(Native, shot, PlayerSnapshot.From(RedMate));
                Check(NativeRoleStatistics(PlayerSnapshot.From(Red)).shotsOnGoal == 0 &&
                    NativeRoleStatistics(PlayerSnapshot.From(Red)).shotAttempts == 0, "old credits retained");
                Check(NativeRoleStatistics(PlayerSnapshot.From(RedMate)).shotsOnGoal == 1 &&
                    NativeRoleStatistics(PlayerSnapshot.From(RedMate)).shotAttempts == 1, "scorer credits missing");
                Check(Counter(_teamShots, PlayerTeam.Red) == 1 && Counter(_teamShotAttempts, PlayerTeam.Red) == 1 &&
                    Counter(_teamHomePlateSogs, PlayerTeam.Red) == 1, "team credits doubled");
                Check(Counter(_shotAttempts, Red.SteamId) == 0 && Counter(_shotAttempts, RedMate.SteamId) == 1 &&
                    Counter(_homePlateSogs, Red.SteamId) == 0 && Counter(_homePlateSogs, RedMate.SteamId) == 1, "individual cache mismatch");
                var goal = CommitConfirmedGoal(PlayerTeam.Red, PlayerSnapshot.From(RedMate), null, null,
                    PuckApi.ActivePuck, Native, shot, null, "native");
                Check(ReferenceEquals(goal.LinkedShot, shot) && _playByPlayEvents.Count(e => e.EventType == PlayByPlayEventType.Shot) == 1,
                    "goal linking invented another SOG");
                TransferReliableShotCredit(Native, shot, PlayerSnapshot.From(RedMate));
                Check(NativeRoleStatistics(PlayerSnapshot.From(RedMate)).shotsOnGoal == 1, "transfer not idempotent");
                _goals.Remove(goal);
                Check(NativeRoleStatistics(PlayerSnapshot.From(RedMate)).shotsOnGoal == 0 &&
                    NativeRoleStatistics(PlayerSnapshot.From(RedMate)).shotAttempts == 1 &&
                    NativeRoleStatistics(PlayerSnapshot.From(Red)).shotsOnGoal == 0 && Counter(_teamShots, PlayerTeam.Red) == 0,
                    "goal correction removed the wrong player's transferred credits");
            });
            Test("redirect credit transfer preserves unowned native shots and original role provenance", () => {
                var shot = KnownShot();
                shot.NativeCreditRole = shot.NativeAttemptRole = PlayerRole.Goalie;
                var previous = MatchStatisticsRegistry.GetPlayerResult(Red.SteamId, PlayerTeam.Red);
                previous.goalie.shotsOnGoal = 1; previous.goalie.shotAttempts = 1;
                previous.skater.shotsOnGoal = 3; previous.skater.shotAttempts = 4;
                _shotAttempts[Red.SteamId] = 1;
                TransferReliableShotCredit(Native, shot, PlayerSnapshot.From(RedMate));
                Check(previous.goalie.shotsOnGoal == 0 && previous.goalie.shotAttempts == 0 &&
                    previous.skater.shotsOnGoal == 3 && previous.skater.shotAttempts == 4, "unrelated native credits changed");
                Check(shot.NativeCreditRole == PlayerRole.Attacker && shot.NativeAttemptRole == PlayerRole.Attacker, "new provenance missing");
            });
            Test("native team labels and neutral label", () => {
                Check(StatTeamLabel(PlayerTeam.Red) == "Red" && StatTeamLabel(PlayerTeam.Blue) == "Blue" && StatTeamLabel(PlayerTeam.None) == "", "labels");
                Check(ExportSchemaVersion == 2, "export version");
            });
            Test("team JSON maps for/against to the correct team", () => {
                var red = new BoxscoreTeamSnapshot { ShotsOnGoal = 13, Passes = 31, FaceoffWins = 2, FaceoffTotal = 3, Takeaways = 5, Giveaways = 7, Blocks = 11, ZoneExits = 17, ZoneEntries = 19, PossessionTimeSeconds = 23 };
                var blue = new BoxscoreTeamSnapshot { ShotsOnGoal = 6, Passes = 37, FaceoffWins = 1, FaceoffTotal = 3, Takeaways = 41, Giveaways = 43, Blocks = 47, ZoneExits = 53, ZoneEntries = 59, PossessionTimeSeconds = 61 };
                var fields = BuildTeamStatFields(red, blue);
                Check((int)fields["redTeamSogs"] == 13 && (int)fields["blueTeamSogs"] == 6 && (int)fields["redTeamSogsAg"] == 6, "SOG mapping");
                Check((int)fields["redTakeaways"] == 5 && (int)fields["blueTurnovers"] == 43 && (int)fields["redTeamBlocks"] == 11, "counter mapping");
                Check((int)fields["redDZExits"] == 17 && (int)fields["blueOZEntriesAllowed"] == 19 && (double)fields["redTeamPossessionTime"] == 23, "zone mapping");
                Check((int)fields["redTeamPasses"] == 31 && (int)fields["blueTeamPassesAg"] == 31 && (int)fields["blueFaceoffsWon"] == 1, "other mapping");
            });
            Test("linking IDs invalidates derived caches", () => {
                var shot = KnownShot(); int before = AnalyticsChanges; shot.GoalId = 4; shot.ShotId = 22;
                Check(AnalyticsChanges == before + 2, "tracked linkage");
            });
            Test("existing shot reused without double native credits", () => {
                Native.RecordShotOnGoal(PlayerSnapshot.From(Red)); Native.RecordShotAttempt(PlayerSnapshot.From(Red));
                var shot = KnownShot(); var goal = Goal(shot: shot);
                Check(ReferenceEquals(goal.LinkedShot, shot) && goal.ShotId == shot.ShotId && shot.GoalId == goal.GoalId, "linkage");
                Check(MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red).GetTotalShotsOnGoal() == 1 && _playByPlayEvents.Count(e => e.EventType == PlayByPlayEventType.Shot) == 1, "double count");
            });
            Test("duplicate native/RPC callbacks reuse one confirmed goal", () => {
                var first = Goal(); var second = Goal(); BeginGoalNotification(PlayerTeam.Red, Red, null, null, PuckApi.ActivePuck);
                CurrentNetworkBehaviourSingleton<GameManager>.Instance.RedScore++; CompleteGoalNotification();
                Check(ReferenceEquals(first, second) && _goals.Count == 1 && _playByPlayEvents.Count == 2, "duplicate goal");
            });
            Test("missing shot and native SOG recovered exactly once", () => {
                var goal = Goal(); var result = MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red);
                Check(result.skater.shotsOnGoal == 1 && result.skater.shotAttempts == 1 && Counter(_shotAttempts, "red") == 1, "recovered counters");
                Check(!goal.LinkedShot.HasReleaseGeometry && goal.LinkedShot.Flags == "RecoveredGoal" && goal.GoalEvent.ShotId == goal.ShotId, "provenance");
                Check(Counter(_onIceTeamShotAttempts, "mate") == 1 && Counter(_sog, "red") == 1, "live publication");
            });
            Test("unlinked native credits preserved instead of added twice", () => {
                Native.RecordShotOnGoal(PlayerSnapshot.From(Red)); Native.RecordShotAttempt(PlayerSnapshot.From(Red));
                var goal = Goal(); var result = MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red);
                Check(result.skater.shotsOnGoal == 1 && result.skater.shotAttempts == 1, "ambiguous native credit");
                Check(!goal.LinkedShot.NativeSogCredited && !goal.LinkedShot.NativeAttemptCredited, "credit ownership");
            });
            Test("prior accounted native credits allow one new goal SOG", () => {
                for (int i = 0; i < 2; i++) { KnownShot().Outcome = "on net"; Native.RecordShotOnGoal(PlayerSnapshot.From(Red)); Native.RecordShotAttempt(PlayerSnapshot.From(Red)); }
                Goal(); Check(MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red).skater.shotsOnGoal == 3, "new credit");
            });
            Test("own goal has no fabricated shooter or SOG", () => {
                var goal = Goal(ownGoal: true); CalculatePlusMinus();
                Check(goal.Scorer == "" && goal.LinkedShot == null && goal.GoalEvent.EventType == PlayByPlayEventType.OwnGoal, "own-goal identity");
                Check(Counter(_plusMinus, "red") == 1 && Counter(_plusMinus, "blue") == -1 && Counter(_sog, "red") == 0, "own-goal stats");
            });
            Test("separate own goals within one clock second retain distinct identities", () => {
                Goal(ownGoal: true); BeginStatPlay(); Goal(ownGoal: true);
                Check(GetOfficialOwnGoalEvents(_orderedAnalyticsEvents).Count == 2, "own-goal identities");
            });
            Test("empty-net goal does not invent a save or goalie", () => {
                var goal = Goal(); Check(goal.GoalEvent.OpposingTeamGoalieSteamID == "" && !_playByPlayEvents.Any(e => e.EventType == PlayByPlayEventType.Save), "empty net");
            });
            Test("plus/minus uses goal roster even without a shot link", () => {
                var goal = Goal(); _playByPlayEvents.Remove(goal.LinkedShot); goal.LinkedShot = null; goal.ShotId = 0;
                CalculatePlusMinus(); Check(Counter(_plusMinus, "red") == 1 && Counter(_plusMinus, "mate") == 1 && Counter(_plusMinus, "blue") == -1, "goal-only plus/minus");
            });
            Test("later goalie role does not rewrite earlier skater plus/minus", () => {
                Goal(); Red.Role = PlayerRole.Goalie; Red.Position = "G"; PuckApi.Players.Remove(Blue); CalculatePlusMinus();
                Check(Counter(_plusMinus, "red") == 1 && Counter(_plusMinus, "blue") == -1, "event-time roster");
            });
            Test("goal roster excludes benched players", () => {
                RedMate.Phase = PlayerPhase.Spectate; Goal(); CalculatePlusMinus(); Check(Counter(_plusMinus, "mate") == 0, "bench exclusion");
            });
            Test("disabled reliable tracking leaves native shot counters alone", () => {
                ReliableShotTrackingEnabled = false; Goal(); Check(MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red).skater.shotsOnGoal == 0, "legacy guard");
            });
            Test("legacy pending shot is linked without adding another attempt", () => {
                ReliableShotTrackingEnabled = false; var shot = KnownShot(); shot.ShotId = 0; shot.Outcome = "attempt";
                var goal = Goal(); Check(ReferenceEquals(goal.LinkedShot, shot) && shot.ShotId != 0 && _playByPlayEvents.Count == 2, "legacy shot reuse");
            });
            Test("unaccepted notification creates no phantom goal or shot", () => {
                BeginGoalNotification(PlayerTeam.Red, Red, null, null, PuckApi.ActivePuck); CompleteGoalNotification();
                Check(_goals.Count == 0 && _playByPlayEvents.Count == 0, "unconfirmed notification");
            });
            Test("later accepted custom notification replaces an earlier unaccepted candidate", () => {
                BeginGoalNotification(PlayerTeam.Red, Red, null, null, PuckApi.ActivePuck); Now++;
                BeginGoalNotification(PlayerTeam.Red, RedMate, null, null, PuckApi.ActivePuck);
                CurrentNetworkBehaviourSingleton<GameManager>.Instance.RedScore++; CompleteGoalNotification();
                Check(_goals.Count == 1 && _goals[0].Scorer == "mate", "stale inferred scorer");
            });
            Test("custom ruleset goal requires the corresponding score transition", () => {
                BeginGoalNotification(PlayerTeam.Red, Red, null, null, PuckApi.ActivePuck);
                CurrentNetworkBehaviourSingleton<GameManager>.Instance.RedScore = 1; CompleteGoalNotification(); CompleteGoalNotification();
                Check(_goals.Count == 1 && _goals[0].ConfirmationSource == "score-transition" && SelectReconciledGoalCount("red", 0) == 1, "custom goal");
            });
            Test("new play discards an unconfirmed old notification", () => {
                BeginGoalNotification(PlayerTeam.Red, Red, null, null, PuckApi.ActivePuck); BeginStatPlay();
                CurrentNetworkBehaviourSingleton<GameManager>.Instance.RedScore = 1; CompleteGoalNotification(); Check(_goals.Count == 0, "stale notification");
            });
            Test("exact goal removal retracts linked recovery credits once", () => {
                var goal = Goal(); _goals.Remove(goal); _goals.Remove(goal);
                var result = MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red);
                Check(_playByPlayEvents.Count == 0 && result.skater.shotsOnGoal == 0 && result.skater.shotAttempts == 0, "native rollback");
                Check(Counter(_shotAttempts, "red") == 0 && Counter(_onIceTeamShotAttempts, "mate") == 0 && SelectReconciledGoalCount("red", 99) == 0, "mod rollback");
            });
            Test("goal removal preserves independent release attempt", () => {
                var shot = KnownShot(); Native.RecordShotOnGoal(PlayerSnapshot.From(Red)); Native.RecordShotAttempt(PlayerSnapshot.From(Red));
                var goal = Goal(shot: shot); _goals.Remove(goal);
                Check(_playByPlayEvents.Contains(shot) && shot.Outcome == "unresolved" && shot.GoalId == 0, "independent attempt");
                Check(MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red).skater.shotAttempts == 1, "native attempt retained");
            });
            Test("correction preserves the original roles of attempt and SOG credits", () => {
                var goal = Goal(); var shot = goal.LinkedShot;
                var result = MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red);
                result.skater.shotsOnGoal = 0; result.goalie.shotsOnGoal = 1;
                shot.NativeCreditRole = PlayerRole.Goalie; shot.NativeAttemptRole = PlayerRole.Attacker;
                _goals.Remove(goal);
                Check(result.goalie.shotsOnGoal == 0 && result.skater.shotAttempts == 0, "role-specific rollback");
            });
            Test("goal correction also retracts its home-plate credits", () => {
                var shot = KnownShot(); shot.Flags = "HomePlate"; shot.NativeHomePlateGoalie = "keeper";
                _homePlateSogs["red"] = 1; _teamHomePlateSogs[PlayerTeam.Red] = 1; _homePlateShots["keeper"] = 1;
                var goal = Goal(shot: shot); _goals.Remove(goal);
                Check(Counter(_homePlateSogs, "red") == 0 && Counter(_teamHomePlateSogs, PlayerTeam.Red) == 0 && Counter(_homePlateShots, "keeper") == 0, "home-plate rollback");
            });
            Test("goal removal preserves a separately evidenced successful save", () => {
                var goal = Goal(); _playByPlayEvents.Add(new PlayByPlayEvent { EventType = PlayByPlayEventType.Save, ShotId = goal.ShotId, Outcome = "successful" });
                _goals.Remove(goal); Check(goal.LinkedShot.Outcome == "on net" && MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red).skater.shotsOnGoal == 1, "valid saved shot");
            });
            Test("frozen event and goal snapshots preserve provenance and IDs", () => {
                var goal = Goal(); var clone = CloneGoalInfo(goal); var shotClone = ClonePlayByPlayEvent(goal.LinkedShot);
                Check(clone.GoalId == goal.GoalId && clone.ShotId == goal.ShotId && clone.ConfirmationSource == "native", "goal snapshot");
                Check(!shotClone.HasReleaseGeometry && shotClone.NativeSogCredited && shotClone.GoalId == goal.GoalId, "shot snapshot");
                goal.GoalEvent.TeamForwardsSteamID = "changed"; Check(clone.GoalEvent.TeamForwardsSteamID != "changed", "snapshot isolation");
            });
            Test("joining midmatch preserves existing official goal totals", () => {
                _goalLedgerOwnsMatch = false; Goal(); Check(SelectReconciledGoalCount("red", 7) == 7, "partial coverage");
            });
            Test("goal correction retracts exact native goal, assist and goalie credits", () => {
                AddPlayer("goalie", PlayerTeam.Blue, goalie: true);
                var goal = RecordedNativeGoal(); var notified = new HashSet<string>(); Native.Recorded = id => notified.Add(id);
                _goals.Remove(goal);
                Check(MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red).skater.goals == 0 && MatchStatisticsRegistry.GetPlayerResult("mate", PlayerTeam.Red).skater.primaryAssists == 0, "goal/assist credits");
                Check(MatchStatisticsRegistry.GetPlayerResult("goalie", PlayerTeam.Blue).goalie.goalsAgainst == 0 && Native.goalRecords.Count == 0, "goalie/native records");
                Check(notified.SetEquals(new[] { "red", "mate", "goalie" }), "native live counter notifications");
            });
            Test("removing an earlier goal updates later native record indices", () => {
                var first = RecordedNativeGoal(); BeginStatPlay(); var second = RecordedNativeGoal();
                _goals.Remove(first); _goals.Remove(second);
                Check(Native.goalRecords.Count == 0 && MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red).skater.goals == 0, "native record identities");
            });
            Test("already removed native record is not decremented twice", () => {
                var goal = RecordedNativeGoal(); Native.goalRecords.Clear();
                MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red).skater.goals = 0;
                _goals.Remove(goal); Check(MatchStatisticsRegistry.GetPlayerResult("red", PlayerTeam.Red).skater.goals == 0, "external correction");
            });
            Test("turnover and takeaway commit together", () => {
                Check(TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10), "accepted");
                Check(Counter(_takeaways, "red") == 1 && Counter(_turnovers, "blue") == 1 && _playByPlayEvents.Count == 2, "pair counts");
            });
            Test("duplicate callbacks create no extra pair", () => {
                TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10);
                Check(!TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10) && _playByPlayEvents.Count == 2 && Counter(_takeaways, "red") == 1, "duplicate transfer");
            });
            Test("same possession cannot be counted again after cooldown expires", () => {
                TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10);
                _lastTakeawayTime["red"] = _lastTurnoverTime["blue"] = DateTime.UtcNow.AddSeconds(-2);
                Check(!TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 12) && Counter(_turnovers, "blue") == 1, "possession identity deduplication");
            });
            Test("takeaway cooldown rejects both counters and events", () => {
                _lastTakeawayTime["red"] = DateTime.UtcNow;
                Check(!TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10) && _playByPlayEvents.Count == 0 && Counter(_turnovers, "blue") == 0, "takeaway debounce");
            });
            Test("turnover cooldown rejects both counters and events", () => {
                _lastTurnoverTime["blue"] = DateTime.UtcNow;
                Check(!TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10) && _playByPlayEvents.Count == 0 && Counter(_takeaways, "red") == 0, "turnover debounce");
            });
            Test("failed second event rolls back first event without consuming cooldown", () => {
                EventFailureCall = 2; Check(!TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10), "failed pair");
                Check(_playByPlayEvents.Count == 0 && Counter(_takeaways, "red") == 0 && !_lastTakeawayTime.ContainsKey("red"), "partial commit");
                EventFailureCall = 0; Check(TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10), "retry");
            });
            Test("backdated pair cancellation uses actual references", () => {
                var later = new PlayByPlayEvent { EventType = PlayByPlayEventType.Touch, GameTime = 20, EventId = 77 };
                _playByPlayEvents.Add(later); TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10); CancelTurnoverIfShotOccurred(CancellationShot());
                Check(_playByPlayEvents.Count == 1 && ReferenceEquals(_playByPlayEvents[0], later) && Counter(_turnovers, "blue") == 0, "wrong rows cancelled");
            });
            Test("cancellation is idempotent after disconnect or team change", () => {
                TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10); PuckApi.Players.Clear(); Red.Team = PlayerTeam.Blue;
                var shot = CancellationShot(); CancelTurnoverIfShotOccurred(shot); CancelTurnoverIfShotOccurred(shot);
                Check(Counter(_teamTakeaways, PlayerTeam.Red) == 0 && Counter(_teamTurnovers, PlayerTeam.Blue) == 0 && Counter(_takeaways, "red") == 0, "captured teams");
            });
            Test("cancellation history covers the full five-second window", () => {
                TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10);
                _lastTakeawayTime["red"] = _lastTurnoverTime["blue"] = DateTime.UtcNow.AddSeconds(-2);
                TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 12, _statPossessionSequence + 1);
                CancelTurnoverIfShotOccurred(CancellationShot(7));
                Check(Counter(_turnovers, "blue") == 1 && _playByPlayEvents.Count == 2, "history retention and separate possession");
            });
            Test("other period or puck cannot cancel a transfer", () => {
                TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10);
                CancelTurnoverIfShotOccurred(CancellationShot(period: 2)); CancelTurnoverIfShotOccurred(CancellationShot(puck: 99));
                CancelTurnoverIfShotOccurred(CancellationShot(puck: 0));
                Check(Counter(_turnovers, "blue") == 1 && _playByPlayEvents.Count == 2, "cross-play cancellation");
            });
            Test("a different possession within five seconds cannot cancel a transfer", () => {
                TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10);
                var shot = CancellationShot(); shot.PossessionSequence++; CancelTurnoverIfShotOccurred(shot);
                Check(Counter(_turnovers, "blue") == 1, "possession boundary");
            });
            Test("outside cancellation window retains transfer", () => {
                TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10); CancelTurnoverIfShotOccurred(CancellationShot(15.01f));
                Check(Counter(_turnovers, "blue") == 1, "window bound");
            });
            Test("zero-second shot can cancel an early transfer", () => {
                TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 0); CancelTurnoverIfShotOccurred(CancellationShot(0));
                Check(Counter(_turnovers, "blue") == 0, "zero time");
            });
            Test("match reset clears both cooldowns", () => {
                TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10); ResetPossessionTransfers();
                Check(TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 11), "stale match cooldown");
            });
            Test("shootout and inactive phase do not create transfers", () => {
                _isShootoutActive = true; Check(!TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10), "shootout");
                _isShootoutActive = false; CurrentNetworkBehaviourSingleton<GameManager>.Instance.Phase = GamePhase.FaceOff;
                Check(!TryCommitPossessionTransfer(Red, Blue, PuckApi.ActivePuck, 10), "phase");
            });
            Test("native reset freezes old results before clearing linked records", () => {
                Goal(); typeof(Stats).GetNestedType("ResetNativeMatchResultsPatch", BindingFlags.NonPublic).GetMethod("Prefix", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, null);
                Check(string.Join(',', Lifecycle) == "export,freeze,reset" && _goals.Count == 0 && _playByPlayEvents.Count == 0, "reset ordering");
            });
            Test("native callback captured before reset cannot add an old goal to the new match", () => {
                var recording = CaptureNativeGoalRecording(Native, PlayerTeam.Red, PlayerSnapshot.From(Red), null, null);
                ResetGoalReconciliation();
                typeof(Stats).GetNestedType("ReconcileNativeGoalPatch", BindingFlags.NonPublic).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { Native, PlayerTeam.Red, PlayerSnapshot.From(Red), null, null, recording });
                Check(_goals.Count == 0 && _playByPlayEvents.Count == 0, "stale callback");
            });
            Test("a native goal method skipped by another prefix is not confirmed", () => {
                var recording = CaptureNativeGoalRecording(Native, PlayerTeam.Red, PlayerSnapshot.From(Red), null, null);
                typeof(Stats).GetNestedType("ReconcileNativeGoalPatch", BindingFlags.NonPublic).GetMethod("Postfix", BindingFlags.Static | BindingFlags.NonPublic)
                    .Invoke(null, new object[] { Native, PlayerTeam.Red, PlayerSnapshot.From(Red), null, null, recording });
                Check(_goals.Count == 0 && _playByPlayEvents.Count == 0, "skipped native original");
            });
            Console.WriteLine($"{passed} reconciliation scenarios passed.");
            if (!string.IsNullOrEmpty(fixtureDirectory)) VerifyArchiveFixtures(fixtureDirectory);
        }
    }
}
