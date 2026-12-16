using System;
using System.Collections.Generic;
using System.Collections;
using System.Linq;
using Codebase;
using HarmonyLib;
using UnityEngine;

namespace OPLStats_Stats;

public partial class Stats
{
    private static long _statPlaySequence, _statPossessionSequence, _nextGoalId;
    private static bool _goalLedgerOwnsMatch;
    private static readonly Dictionary<string, GoalInfo> _confirmedGoalEpisodes = new Dictionary<string, GoalInfo>();
    private static Puck _pendingScoringPuck;
    private static MatchStatistics _pendingScoringStatistics;
    private static PlayByPlayEvent _pendingScoringShot;
    private static long _pendingScoringPlay;
    private static GoalNotification _pendingGoalNotification;
    private static readonly System.Reflection.FieldInfo NativeGoalRecordsField = AccessTools.Field(typeof(MatchStatistics), "goalRecords");

    internal sealed class NativeGoalCounterCredit
    {
        internal PlayerSnapshot Actor;
        internal int Kind, Before;
        internal bool Owned;
    }

    internal sealed class NativeGoalRecording
    {
        internal long PlaySequence;
        internal int RecordIndex = -1;
        internal object RecordValue;
        internal readonly List<NativeGoalCounterCredit> Credits = new List<NativeGoalCounterCredit>();
    }

    private static RoleStatistics NativeRoleStatistics(PlayerSnapshot actor)
    {
        PlayerResult result = MatchStatisticsRegistry.GetPlayerResult(actor.SteamId, actor.Team);
        return actor.Role == PlayerRole.Goalie ? (RoleStatistics)result?.goalie : result?.skater;
    }

    private static int ReadGoalCredit(PlayerSnapshot actor, int kind)
    {
        RoleStatistics stats = NativeRoleStatistics(actor);
        if (stats == null) return 0;
        switch (kind)
        {
            case 0: return stats.goals;
            case 1: return stats.primaryAssists;
            case 2: return stats.secondaryAssists;
            default: return (stats as GoalieStatistics)?.goalsAgainst ?? 0;
        }
    }

    private static NativeGoalRecording CaptureNativeGoalRecording(MatchStatistics statistics, PlayerTeam team,
        PlayerSnapshot? scorer, PlayerSnapshot? primary, PlayerSnapshot? secondary)
    {
        var recording = new NativeGoalRecording { PlaySequence = _statPlaySequence };
        if (NativeGoalRecordsField?.GetValue(statistics) is IList records) recording.RecordIndex = records.Count;
        void Capture(PlayerSnapshot? actor, int kind)
        {
            if (actor.HasValue) recording.Credits.Add(new NativeGoalCounterCredit
                { Actor = actor.Value, Kind = kind, Before = ReadGoalCredit(actor.Value, kind) });
        }
        Capture(scorer, 0); Capture(primary, 1); Capture(secondary, 2);
        foreach (Player player in PuckApi.GetPlayers())
            if (player && player.Team == TeamFunc.GetOtherTeam(team) && player.Role == PlayerRole.Goalie &&
                player.Phase == PlayerPhase.Play && player.IsCharacterSpawned) Capture(PlayerSnapshot.From(player), 3);
        return recording;
    }

    private static void AttachNativeGoalRecording(GoalInfo goal, NativeGoalRecording recording)
    {
        if (goal.NativeRecording != null) return;
        goal.NativeRecording = recording;
        foreach (NativeGoalCounterCredit credit in recording.Credits)
            credit.Owned = ReadGoalCredit(credit.Actor, credit.Kind) == credit.Before + 1;
        if (NativeGoalRecordsField?.GetValue(goal.NativeStatistics) is IList records &&
            recording.RecordIndex >= 0 && recording.RecordIndex < records.Count)
            recording.RecordValue = records[recording.RecordIndex];
    }

    private static void RetractNativeGoalRecording(GoalInfo goal)
    {
        NativeGoalRecording recording = goal.NativeRecording;
        if (recording == null) return;
        if (recording.RecordValue != null && NativeGoalRecordsField?.GetValue(goal.NativeStatistics) is IList records)
        {
            if (recording.RecordIndex < 0 || recording.RecordIndex >= records.Count ||
                !Equals(recording.RecordValue, records[recording.RecordIndex])) return;
            records.RemoveAt(recording.RecordIndex);
            foreach (GoalInfo other in _confirmedGoalEpisodes.Values)
                if (other.NativeRecording != null && other.NativeRecording.RecordIndex > recording.RecordIndex)
                    other.NativeRecording.RecordIndex--;
        }
        foreach (NativeGoalCounterCredit credit in recording.Credits)
        {
            if (!credit.Owned) continue;
            credit.Owned = false;
            RoleStatistics stats = NativeRoleStatistics(credit.Actor);
            if (stats == null) continue;
            switch (credit.Kind)
            {
                case 0: stats.goals = Math.Max(0, stats.goals - 1); break;
                case 1: stats.primaryAssists = Math.Max(0, stats.primaryAssists - 1); break;
                case 2: stats.secondaryAssists = Math.Max(0, stats.secondaryAssists - 1); break;
                case 3:
                    if (stats is GoalieStatistics goalie) goalie.goalsAgainst = Math.Max(0, goalie.goalsAgainst - 1);
                    break;
            }
        }
    }

    private static void PublishGoalCorrection(GoalInfo goal)
    {
        var actors = new Dictionary<string, PlayerSnapshot>();
        if (goal.NativeRecording != null)
            foreach (NativeGoalCounterCredit credit in goal.NativeRecording.Credits) actors[credit.Actor.SteamId] = credit.Actor;
        if (goal.LinkedShot != null)
        {
            PlayByPlayEvent shot = goal.LinkedShot;
            actors[shot.PlayerSteamId] = new PlayerSnapshot(shot.PlayerSteamId, (PlayerTeam)shot.PlayerTeam, shot.NativeCreditRole);
        }
        foreach (PlayerSnapshot actor in actors.Values)
        {
            if (goal.NativeStatistics != null)
                (StatisticsRecordedField?.GetValue(goal.NativeStatistics) as Action<string>)?.Invoke(actor.SteamId);
            PublishReliablePlayerCounts(actor);
        }
    }

    private sealed class GoalNotification
    {
        internal PlayerTeam Team;
        internal Player Scorer, Primary, Secondary;
        internal Puck Puck;
        internal int ScoreBefore;
        internal long PlaySequence;
        internal PlayByPlayEvent Event;
    }

    private static void BeginStatPlay()
    {
        _statPlaySequence++;
        _statPossessionSequence++;
        _recentTransfers.Clear();
        _committedTransferEpisodes.Clear();
        _pendingGoalNotification = null;
        _pendingScoringPuck = null;
        _pendingScoringStatistics = null;
        _pendingScoringShot = null;
    }

    private static void ResetGoalReconciliation()
    {
        BeginStatPlay();
        _confirmedGoalEpisodes.Clear();
        _goalLedgerOwnsMatch = false;
        // IDs stay monotonic across resets so delayed callbacks cannot reuse
        // an identity belonging to a previous match.
    }

    private static string GoalEpisodeKey(PlayerTeam team, Puck puck)
        => _statPlaySequence + ":" + (int)team + ":" + (puck ? puck.NetworkObjectId : 0);

    private static GoalInfo FindConfirmedGoal(PlayerTeam team, Puck puck)
    {
        if (_confirmedGoalEpisodes.TryGetValue(GoalEpisodeKey(team, puck), out GoalInfo goal)) return goal;
        // Some notifications lose their despawned puck reference. There is
        // still only one accepted scoring event for this team in this play.
        return _confirmedGoalEpisodes.Values.FirstOrDefault(g => g.PlaySequence == _statPlaySequence && g.Team == StatTeamLabel(team));
    }

    private static PlayByPlayEvent CaptureGoalEvent(PlayerTeam scoringTeam, PlayerSnapshot? scorer, Puck puck)
    {
        PlayerTeam eventTeam = scorer.HasValue ? scoringTeam : TeamFunc.GetOtherTeam(scoringTeam);
        Player player = scorer.HasValue ? PuckApi.GetPlayerBySteamId(scorer.Value.SteamId) : null;
        Vector3 position = puck ? puck.transform.position : Vector3.zero;
        var entry = new PlayByPlayEvent
        {
            EventId = _nextPlayByPlayEventId++, EventType = scorer.HasValue ? PlayByPlayEventType.Goal : PlayByPlayEventType.OwnGoal,
            GameTime = GetCurrentGameTime(), Period = GetCurrentPeriod(), PlayerTeam = (int)eventTeam,
            PlayerSteamId = scorer?.SteamId ?? "", PlayerName = player ? PuckApi.Username(player) : scorer?.SteamId ?? "",
            PlayerPosition = scorer.HasValue && scorer.Value.Role == PlayerRole.Goalie ? "G" : player ? GetPlayerPosition(player) : "",
            PlayerJersey = player ? PuckApi.Number(player) : 0,
            Position = position, Zone = DetermineEventZone(position, eventTeam), Outcome = "successful",
            Team = StatTeamLabel(eventTeam), TeamInPossession = StatTeamLabel(scoringTeam),
            CurrentPlayInPossession = _currentPlayInPossession.ToString(), ScoreState = GetScoreState(eventTeam),
            Timestamp = DateTime.UtcNow, PlaySequence = _statPlaySequence, PuckNetworkId = puck ? puck.NetworkObjectId : 0,
            PossessionSequence = _statPossessionSequence
        };
        CaptureTeamRosterData(entry, onlyOnIce: true);
        return entry;
    }

    private static void BeginGoalNotification(PlayerTeam team, Player scorer, Player primary, Player secondary, Puck puck)
    {
        if (!ServerFunc.IsDedicatedServer() || !_logic || _isShootoutActive || !IsTrackedStatTeam(team) ||
            FindConfirmedGoal(team, puck) != null) return;
        GameManager manager = CurrentNetworkBehaviourSingleton<GameManager>.Instance;
        if (manager == null || manager.Phase != GamePhase.Play) return;
        if (_pendingGoalNotification != null && _pendingGoalNotification.PlaySequence == _statPlaySequence &&
            _pendingGoalNotification.Team == team && _pendingGoalNotification.Puck == puck &&
            _pendingGoalNotification.Scorer == scorer && _pendingGoalNotification.Event.GameTime == GetCurrentGameTime()) return;
        _pendingGoalNotification = new GoalNotification
        {
            Team = team, Scorer = scorer, Primary = primary, Secondary = secondary, Puck = puck,
            ScoreBefore = team == PlayerTeam.Red ? manager.RedScore : manager.BlueScore,
            PlaySequence = _statPlaySequence,
            Event = CaptureGoalEvent(team, scorer ? PlayerSnapshot.From(scorer) : (PlayerSnapshot?)null, puck)
        };
    }

    private static void CompleteGoalNotification()
    {
        GoalNotification notification = _pendingGoalNotification;
        if (notification == null || notification.PlaySequence != _statPlaySequence) return;
        if (FindConfirmedGoal(notification.Team, notification.Puck) != null)
        {
            _pendingGoalNotification = null;
            return;
        }
        GameManager manager = CurrentNetworkBehaviourSingleton<GameManager>.Instance;
        if (manager == null) return;
        int scoreAfter = notification.Team == PlayerTeam.Red ? manager.RedScore : manager.BlueScore;
        // A bare notification, or a change to an aggregate player total, is
        // insufficient evidence. Custom rulesets must also accept the score.
        if (scoreAfter != notification.ScoreBefore + 1) return;
        CommitConfirmedGoal(notification.Team, notification.Scorer ? PlayerSnapshot.From(notification.Scorer) : (PlayerSnapshot?)null,
            notification.Primary ? PlayerSnapshot.From(notification.Primary) : (PlayerSnapshot?)null,
            notification.Secondary ? PlayerSnapshot.From(notification.Secondary) : (PlayerSnapshot?)null,
            notification.Puck, null, null, notification.Event, "score-transition");
        _pendingGoalNotification = null;
    }

    private static GoalInfo CommitConfirmedGoal(PlayerTeam team, PlayerSnapshot? scorer, PlayerSnapshot? primary,
        PlayerSnapshot? secondary, Puck puck, MatchStatistics statistics, PlayByPlayEvent shot,
        PlayByPlayEvent capturedEvent, string source)
    {
        GoalInfo existing = FindConfirmedGoal(team, puck);
        if (existing != null) return existing;
        PlayByPlayEvent entry = capturedEvent ?? CaptureGoalEvent(team, scorer, puck);
        var goal = new GoalInfo
        {
            GoalId = ++_nextGoalId, GameTime = entry.GameTime, Period = entry.Period, Team = StatTeamLabel(team),
            Scorer = scorer?.SteamId ?? "", ScorerPosition = entry.PlayerPosition,
            PrimaryAssist = scorer.HasValue ? primary?.SteamId : null,
            SecondaryAssist = scorer.HasValue ? secondary?.SteamId : null,
            PrimaryAssistPosition = SnapshotPosition(primary), SecondaryAssistPosition = SnapshotPosition(secondary),
            GoalEvent = entry, PlaySequence = _statPlaySequence, NativeConfirmed = source == "native",
            NativeStatistics = statistics, ConfirmationSource = source
        };
        NormalizeGoalAssistOrdering(goal);
        entry.GoalId = goal.GoalId;
        _confirmedGoalEpisodes.Add(GoalEpisodeKey(team, puck), goal);
        // Publish the confirmed goal before linking a recovered shot. An
        // analytics refresh during insertion must see the same goal authority.
        _goals.Add(goal);
        _playByPlayEvents.Add(entry);
        if (scorer.HasValue)
        {
            if (shot != null && (shot.PlayerSteamId != scorer.Value.SteamId || shot.PlayerTeam != (int)team || shot.Period != goal.Period))
                shot = null;
            if (shot == null)
                shot = _playByPlayEvents.LastOrDefault(e => e.EventType == PlayByPlayEventType.Shot && e.GoalId == 0 &&
                    e.Outcome == "goal" && e.Period == goal.Period && e.PlaySequence == goal.PlaySequence &&
                    e.PlayerSteamId == scorer.Value.SteamId && e.PlayerTeam == (int)team &&
                    (entry.PuckNetworkId == 0 || e.PuckNetworkId == entry.PuckNetworkId));
            if (shot == null && !ReliableShotTrackingEnabled)
                shot = _playByPlayEvents.LastOrDefault(e => e.EventType == PlayByPlayEventType.Shot && e.GoalId == 0 &&
                    e.Period == goal.Period && e.PlaySequence == goal.PlaySequence && e.PlayerSteamId == scorer.Value.SteamId &&
                    e.PlayerTeam == (int)team && e.GameTime <= goal.GameTime && goal.GameTime - e.GameTime <= 3);
            if (shot == null) shot = RecoverConfirmedGoalShot(goal, scorer.Value, statistics);
            if (shot.ShotId == 0) shot.ShotId = ++_nextReliableShotId;
            goal.LinkedShot = shot;
            goal.ShotId = shot.ShotId;
            entry.ShotId = shot.ShotId;
            shot.GoalId = goal.GoalId;
            shot.Outcome = "goal";
        }
        MarkAnalyticsChanged(goal.GameTime);
        return goal;
    }

    private static string SnapshotPosition(PlayerSnapshot? snapshot)
    {
        if (!snapshot.HasValue) return "";
        if (snapshot.Value.Role == PlayerRole.Goalie) return "G";
        Player player = PuckApi.GetPlayerBySteamId(snapshot.Value.SteamId);
        return player ? GetPlayerPosition(player) : "";
    }

    private static int SelectReconciledGoalCount(string steamId, int? officialCount, bool assists = false)
    {
        if (!_goalLedgerOwnsMatch && officialCount.HasValue) return officialCount.Value;
        StableBoxscoreCounts counts = GetStableBoxscoreCounts();
        return (assists ? counts.Assists : counts.Goals).TryGetValue(steamId, out int count) ? count : 0;
    }

    private static int SelectReconciledSogCount(string steamId, int officialCount)
    {
        // A confirmed, credited goal proves at least one SOG. This also covers
        // custom rulesets where no native MatchStatistics instance is supplied.
        // Additional native shots remain intact; unknown credits are not summed.
        return _goalLedgerOwnsMatch ? Math.Max(officialCount, SelectReconciledGoalCount(steamId, null)) : officialCount;
    }

    private static void RemoveLinkedGoalRecords(GoalInfo goal)
    {
        // Reset clears this ownership map before clearing the collections:
        // native reset and an explicit correction must not decrement twice.
        string key = _confirmedGoalEpisodes.FirstOrDefault(p => ReferenceEquals(p.Value, goal)).Key;
        if (key == null) return;
        _confirmedGoalEpisodes.Remove(key);
        if (goal.GoalEvent != null) _playByPlayEvents.Remove(goal.GoalEvent);
        RetractNativeGoalRecording(goal);
        try
        {
            PlayByPlayEvent shot = goal.LinkedShot;
            if (shot == null || shot.GoalId != goal.GoalId) return;
            shot.GoalId = 0;
            bool validSave = _playByPlayEvents.Any(e => e.EventType == PlayByPlayEventType.Save &&
                e.ShotId == shot.ShotId && e.Outcome == "successful");
            if (validSave) { shot.Outcome = "on net"; return; }

            // An invalidated result is unresolved, not an invented save. A real
            // release remains an attempt; a goal-only recovery has no independent
            // attempt evidence and is removed with its goal.
            shot.Outcome = "unresolved";
            PlayerTeam team = (PlayerTeam)shot.PlayerTeam;
            PlayerSnapshot actor = new PlayerSnapshot(shot.PlayerSteamId, team, shot.NativeCreditRole);
            PlayerResult result = MatchStatisticsRegistry.GetPlayerResult(actor.SteamId, team);
            RoleStatistics native = actor.Role == PlayerRole.Goalie ? (RoleStatistics)result?.goalie : result?.skater;
            if (shot.NativeSogCredited)
            {
                shot.NativeSogCredited = false;
                if (native != null) native.shotsOnGoal = Math.Max(0, native.shotsOnGoal - 1);
                AdjustTransferCounter(_teamShots, team, -1, "oomtm450_statsTEAM_SHOTS");
                if (shot.Flags.Contains("HomePlate"))
                {
                    AdjustTransferCounter(_homePlateSogs, actor.SteamId, -1, "oomtm450_statsHOME_PLATE_SOGS");
                    AdjustTransferCounter(_teamHomePlateSogs, team, -1, "oomtm450_statsTEAM_HOME_PLATE_SOGS");
                }
                if (!string.IsNullOrEmpty(shot.NativeHomePlateGoalie))
                {
                    AdjustTransferCounter(_homePlateShots, shot.NativeHomePlateGoalie, -1, "oomtm450_statsHOME_PLATE_SHOTS_FACED");
                    shot.NativeHomePlateGoalie = "";
                }
            }
            if (!shot.HasReleaseGeometry)
            {
                RoleStatistics attemptStats = NativeRoleStatistics(new PlayerSnapshot(actor.SteamId, team, shot.NativeAttemptRole));
                if (shot.NativeAttemptCredited && attemptStats != null) attemptStats.shotAttempts = Math.Max(0, attemptStats.shotAttempts - 1);
                shot.NativeAttemptCredited = false;
                AdjustTransferCounter(_shotAttempts, actor.SteamId, -1, "oomtm450_statsSHOT_ATTEMPTS");
                AdjustTransferCounter(_teamShotAttempts, team, -1, "oomtm450_statsTEAM_SHOT_ATTEMPTS");
                foreach (string playerId in GetOnIcePlayerSteamIdsForShotAttempt(team, shot))
                    AdjustTransferCounter(_onIceTeamShotAttempts, playerId, -1, "oomtm450_statsON_ICE_TEAM_SHOT_ATTEMPTS");
                _playByPlayEvents.Remove(shot);
            }
        }
        finally
        {
            PublishGoalCorrection(goal);
        }
    }

    private static PlayByPlayEvent RecoverConfirmedGoalShot(GoalInfo goal, PlayerSnapshot scorer, MatchStatistics statistics)
    {
        PlayByPlayEvent shot = ClonePlayByPlayEvent(goal.GoalEvent);
        shot.EventId = _nextPlayByPlayEventId++;
        shot.EventType = PlayByPlayEventType.Shot;
        shot.ShotId = ++_nextReliableShotId;
        shot.Outcome = "goal";
        shot.Flags = "RecoveredGoal";
        // A scoring callback proves the result, not the release location.
        // Keep it in attempts/SOG while excluding fabricated geometry from xG.
        shot.HasReleaseGeometry = false;
        shot.NativeCreditRole = scorer.Role;
        shot.NativeAttemptRole = scorer.Role;
        _playByPlayEvents.Add(shot);
        if (ReliableShotTrackingEnabled && statistics != null)
        {
            PlayerResult native = MatchStatisticsRegistry.GetPlayerResult(scorer.SteamId, scorer.Team);
            int knownSog = 0, knownAttempts = 0;
            foreach (PlayByPlayEvent e in _playByPlayEvents)
            {
                if (ReferenceEquals(e, shot) || e.EventType != PlayByPlayEventType.Shot ||
                    e.PlayerSteamId != scorer.SteamId || e.PlayerTeam != (int)scorer.Team) continue;
                if (e.NativeSogCredited) knownSog++;
                if (e.NativeAttemptCredited) knownAttempts++;
            }
            // Equality proves that all native credits are already accounted
            // for. Extra unlinked native activity is ambiguous: do not add twice.
            if (native != null && native.GetTotalShotsOnGoal() == knownSog)
            {
                statistics.RecordShotOnGoal(scorer);
                shot.NativeSogCredited = true;
                IncrementReliableTeamShot(scorer.Team, Vector3.zero, scorer.SteamId);
            }
            if (native != null && (native.skater?.shotAttempts ?? 0) + (native.goalie?.shotAttempts ?? 0) == knownAttempts)
            {
                statistics.RecordShotAttempt(scorer);
                shot.NativeAttemptCredited = true;
            }
            PublishReliablePlayerCounts(scorer);
        }
        IncrementShotAttemptForPlayer(scorer.SteamId, scorer.Team, shot);
        return shot;
    }

    [HarmonyPatch(typeof(PuckStatistics), "HandleGoal")]
    private static class CaptureScoringPuckPatch
    {
        [HarmonyPrefix]
        private static void Prefix(Puck puck, MatchStatistics ___statistics)
        {
            if (!ServerFunc.IsDedicatedServer() || !_logic || _isShootoutActive || !puck) return;
            _pendingScoringPuck = puck;
            _pendingScoringStatistics = ___statistics;
            _pendingScoringPlay = _statPlaySequence;
            _pendingScoringShot = null;
        }
    }

    [HarmonyPatch(typeof(MatchStatistics), "RecordGoal")]
    private static class ReconcileNativeGoalPatch
    {
        [HarmonyPrefix]
        private static void Prefix(MatchStatistics __instance, PlayerTeam byTeam, PlayerSnapshot? scorer,
            PlayerSnapshot? primaryAssister, PlayerSnapshot? secondaryAssister, out NativeGoalRecording __state)
        {
            __state = null;
            if (!ServerFunc.IsDedicatedServer() || !_logic || _isShootoutActive || !__instance.IsRecording) return;
            try { __state = CaptureNativeGoalRecording(__instance, byTeam, scorer, primaryAssister, secondaryAssister); }
            catch (Exception error) { Logging.LogError($"Could not capture native goal credits: {error}", ServerConfig); }
        }

        [HarmonyPostfix]
        private static void Postfix(MatchStatistics __instance, PlayerTeam byTeam, PlayerSnapshot? scorer,
            PlayerSnapshot? primaryAssister, PlayerSnapshot? secondaryAssister, NativeGoalRecording __state)
        {
            if (__state == null || __state.PlaySequence != _statPlaySequence || !IsTrackedStatTeam(byTeam)) return;
            bool matchingContext = _pendingScoringPlay == _statPlaySequence && ReferenceEquals(_pendingScoringStatistics, __instance);
            try
            {
                if (matchingContext && _pendingScoringPuck && _pendingScoringPuck.IsReplay) return;
                if (NativeGoalRecordsField?.GetValue(__instance) is IList records &&
                    __state.RecordIndex >= 0 && records.Count <= __state.RecordIndex) return;
                GoalInfo goal = CommitConfirmedGoal(byTeam, scorer, primaryAssister, secondaryAssister,
                    matchingContext ? _pendingScoringPuck : null, __instance, matchingContext ? _pendingScoringShot : null, null, "native");
                goal.NativeStatistics = __instance;
                goal.NativeConfirmed = true;
                goal.ConfirmationSource = "native";
                AttachNativeGoalRecording(goal, __state);
                MarkAnalyticsChanged(goal.GameTime);
            }
            catch (Exception error)
            {
                Logging.LogError($"Could not reconcile native goal: {error}", ServerConfig);
            }
            finally
            {
                _pendingScoringPuck = null;
                _pendingScoringStatistics = null;
                _pendingScoringShot = null;
            }
        }
    }

    [HarmonyPatch(typeof(MatchStatistics), "Clear")]
    private static class ResetNativeMatchResultsPatch
    {
        [HarmonyPrefix]
        private static void Prefix()
        {
            if (!ServerFunc.IsDedicatedServer() || !_logic || _isShootoutActive ||
                CurrentNetworkBehaviourSingleton<GameManager>.Instance == null || _playByPlayEvents.Count == 0) return;
            // Native restarts can bypass the usual Play -> PreGame path. Freeze
            // the old match while native totals still exist, then reset every
            // linked cache together, rather than trimming individual goals.
            try
            {
                EnsureGameEndEventForExport();
                if (!_exportedAtGameOver && !_exportedAtResetGameState) ExportGameStats();
                CapturePreviousGameSnapshotIfAvailable("Native match statistics reset");
            }
            catch (Exception error)
            {
                Logging.LogError($"Could not preserve stats before native match reset: {error}", ServerConfig);
            }
            finally
            {
                ResetLiveStatsForNewGameStart();
            }
        }

        [HarmonyPostfix]
        private static void Postfix()
        {
            if (ServerFunc.IsDedicatedServer() && _logic) _goalLedgerOwnsMatch = true;
        }
    }

    [HarmonyPatch(typeof(MatchStatistics), "Begin")]
    private static class BeginNativeGoalCoveragePatch
    {
        [HarmonyPostfix]
        private static void Postfix()
        {
            GameManager manager = CurrentNetworkBehaviourSingleton<GameManager>.Instance;
            if (ServerFunc.IsDedicatedServer() && _logic && manager != null && manager.RedScore == 0 && manager.BlueScore == 0 && _goals.Count == 0)
                _goalLedgerOwnsMatch = true;
        }
    }
}
