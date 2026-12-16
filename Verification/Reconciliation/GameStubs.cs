using System;
using System.Collections.Generic;
using System.Linq;
using Codebase;

// The real production models, bookkeeping, native publication, snapshots and
// team export mapping are compiled into this executable. Only engine APIs and
// unrelated host services are simulated; Unity callback order still needs a
// dedicated-server smoke test.
namespace HarmonyLib
{
    public static class AccessTools { public static System.Reflection.FieldInfo Field(Type type, string name) => type.GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic); }
    [AttributeUsage(AttributeTargets.Class)] public sealed class HarmonyPatch : Attribute { public HarmonyPatch(Type type, string method) { } }
    [AttributeUsage(AttributeTargets.Method)] public sealed class HarmonyPrefix : Attribute { }
    [AttributeUsage(AttributeTargets.Method)] public sealed class HarmonyPostfix : Attribute { }
}
namespace UnityEngine
{
    public class Object { public static implicit operator bool(Object value) => value != null; }
    public struct Vector3 { public float x, y, z; public float magnitude => 0; public static Vector3 zero => default; }
    public class Transform { public Vector3 position; }
    public class Rigidbody { public Vector3 linearVelocity; }
}
public enum PlayerTeam { None, Red, Blue }
public enum PlayerRole { Attacker, Goalie }
public enum PlayerPhase { Play, Spectate }
public enum GamePhase { Play, FaceOff, GameOver, Warmup }
public sealed class Player : UnityEngine.Object
{
    public string SteamId, Username, Position = "C";
    public PlayerTeam Team;
    public PlayerRole Role;
    public PlayerPhase Phase = PlayerPhase.Play;
    public bool IsCharacterSpawned = true;
}
public sealed class Puck : UnityEngine.Object
{
    public ulong NetworkObjectId = 17;
    public bool IsReplay;
    public UnityEngine.Transform transform = new();
    public T GetComponent<T>() where T : class => null;
}
public readonly record struct PlayerSnapshot(string SteamId, PlayerTeam Team, PlayerRole Role)
{ public static PlayerSnapshot From(Player player) => new(player.SteamId, player.Team, player.Role); }
public class RoleStatistics { public int goals, primaryAssists, secondaryAssists, shotsOnGoal, shotAttempts; }
public sealed class SkaterStatistics : RoleStatistics { public int blockedShots; }
public sealed class GoalieStatistics : RoleStatistics { public int saves, goalsAgainst; }
public sealed class PlayerResult
{
    public SkaterStatistics skater = new(); public GoalieStatistics goalie = new();
    public int GetTotalShotsOnGoal() => skater.shotsOnGoal + goalie.shotsOnGoal;
}
public static class MatchStatisticsRegistry
{
    public static readonly Dictionary<(string, PlayerTeam), PlayerResult> Results = new();
    public static PlayerResult GetPlayerResult(string id, PlayerTeam team) => Results.TryGetValue((id, team), out var result) ? result : null;
    public static PlayerResult Add(PlayerSnapshot player)
    {
        if (!Results.TryGetValue((player.SteamId, player.Team), out var result)) Results.Add((player.SteamId, player.Team), result = new());
        return result;
    }
}
public sealed class MatchStatistics
{
    public Action<string> Recorded;
    public readonly List<object> goalRecords = new();
    public bool IsRecording = true;
    public void RecordShotOnGoal(PlayerSnapshot player)
    {
        var result = MatchStatisticsRegistry.Add(player);
        if (player.Role == PlayerRole.Goalie) result.goalie.shotsOnGoal++; else result.skater.shotsOnGoal++;
    }
    public void RecordShotAttempt(PlayerSnapshot player)
    {
        var result = MatchStatisticsRegistry.Add(player);
        if (player.Role == PlayerRole.Goalie) result.goalie.shotAttempts++; else result.skater.shotAttempts++;
    }
}
public sealed class PuckStatistics { }
public sealed class GameManager { public GamePhase Phase = GamePhase.Play; public int RedScore, BlueScore; }
public static class CurrentNetworkBehaviourSingleton<T> where T : new() { public static T Instance = new(); }
public static class ServerFunc { public static bool IsDedicatedServer() => true; }
public static class TeamFunc { public static PlayerTeam GetOtherTeam(PlayerTeam team) => team == PlayerTeam.Red ? PlayerTeam.Blue : PlayerTeam.Red; }
namespace Codebase
{
    public static class Logging { public static void LogError(string message, object config) => throw new InvalidOperationException(message); }
    public static class PuckApi
    {
        public static readonly List<Player> Players = new();
        public static Puck ActivePuck = new();
        public static string SteamId(Player player) => player?.SteamId ?? "";
        public static string Username(Player player) => player?.Username ?? "";
        public static int Number(Player player) => 0;
        public static Player GetPlayerBySteamId(string id) => Players.Find(p => p.SteamId == id);
        public static List<Player> GetPlayers() => Players;
        public static Puck GetPuck() => ActivePuck;
    }
}
namespace OPLStats_Stats
{
    public partial class Stats
    {
        private static bool _logic = true, _paused, _isShootoutActive, ReliableShotTrackingEnabled = true;
        private static bool _exportedAtGameOver, _exportedAtResetGameState;
        private static long _nextReliableShotId;
        private static int _nextPlayByPlayEventId;
        private static int _currentPlayInPossession = 0;
        private static readonly object ServerConfig = new();
        private static readonly System.Reflection.FieldInfo StatisticsRecordedField = typeof(MatchStatistics).GetField(nameof(MatchStatistics.Recorded));
        private static PlayByPlayEvent _lastEvent;
        private static float Now;
        private static long _analyticsRevision;
        private static int Period = 1;
        private static readonly LockDictionary<string, int> _takeaways = new(), _turnovers = new(), _sog = new(), _blocks = new(), _homePlateSogs = new(), _homePlateShots = new(), _shotAttempts = new(), _onIceTeamShotAttempts = new(), _plusMinus = new();
        private static readonly LockDictionary<PlayerTeam, int> _teamTakeaways = new(), _teamTurnovers = new(), _teamShots = new(), _teamHomePlateSogs = new(), _teamShotAttempts = new();
        private static readonly LockDictionary<string, (int, int)> _savePerc = new();
        private static readonly TrackedList<PlayByPlayEvent> _playByPlayEvents = new((e, added) => { e.IsTracked = added; });
        private static readonly TrackedList<GoalInfo> _goals = new((g, added) => { g.IsTracked = added; if (!added) RemoveLinkedGoalRecords(g); });
        private static List<PlayByPlayEvent> _orderedAnalyticsEvents => _playByPlayEvents.OrderBy(e => e.GameTime).ToList();
        internal static int Notifications, AnalyticsChanges, EventFailureCall, EventCalls, Exports, Resets;
        internal static readonly List<string> Lifecycle = new();

        private static void MarkAnalyticsChanged(float time) { AnalyticsChanges++; _analyticsRevision++; }
        private static void EventDataChanged(PlayByPlayEvent entry, float time, bool ordering) { AnalyticsChanges++; _analyticsRevision++; }
        private static void QueueStatUpdate(string name, string value) => Notifications++;
        private static string GetPlayerPosition(Player player) => player.Position;
        private static float GetCurrentGameTime() => Now;
        private static int GetCurrentPeriod() => Period;
        private static EventZone DetermineEventZone(UnityEngine.Vector3 position, PlayerTeam team) => EventZone.Offensive;
        private static string GetScoreState(PlayerTeam team) => "0-0";
        private static void NormalizeGoalAssistOrdering(GoalInfo goal)
        { if (goal.PrimaryAssist == goal.Scorer) goal.PrimaryAssist = null; if (goal.SecondaryAssist == goal.Scorer || goal.SecondaryAssist == goal.PrimaryAssist) goal.SecondaryAssist = null; }
        private static HashSet<string> ExtractSteamIdsFromRosterField(string field) => new((field ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Replace("=", "").Trim('"')));
        private static void CaptureTeamRosterData(PlayByPlayEvent entry, bool onlyOnIce = false)
        {
            var own = PuckApi.Players.Where(p => p.Team == (PlayerTeam)entry.PlayerTeam && (!onlyOnIce || (p.Phase == PlayerPhase.Play && p.IsCharacterSpawned))).ToList();
            var opp = PuckApi.Players.Where(p => p.Team != (PlayerTeam)entry.PlayerTeam && (!onlyOnIce || (p.Phase == PlayerPhase.Play && p.IsCharacterSpawned))).ToList();
            entry.TeamForwardsSteamID = string.Join(';', own.Where(p => p.Role != PlayerRole.Goalie).Select(p => p.SteamId));
            entry.TeamGoalieSteamID = string.Join(';', own.Where(p => p.Role == PlayerRole.Goalie).Select(p => p.SteamId));
            entry.OpposingTeamForwardsSteamID = string.Join(';', opp.Where(p => p.Role != PlayerRole.Goalie).Select(p => p.SteamId));
            entry.OpposingTeamGoalieSteamID = string.Join(';', opp.Where(p => p.Role == PlayerRole.Goalie).Select(p => p.SteamId));
        }
        private static PlayByPlayEvent RecordPlayByPlayEventInternal(PlayByPlayEventType type, Player player, UnityEngine.Vector3 position, UnityEngine.Vector3 velocity,
            string outcome, string flags, bool skipPossessionReset, float gameTimeOverride, string teamInPossessionOverride)
        {
            if (++EventCalls == EventFailureCall) return null;
            var entry = new PlayByPlayEvent { EventId = _nextPlayByPlayEventId++, EventType = type, PlayerSteamId = player.SteamId, PlayerTeam = (int)player.Team,
                GameTime = gameTimeOverride, Period = Period, PlaySequence = _statPlaySequence, Outcome = outcome, Team = StatTeamLabel(player.Team) };
            int index = _playByPlayEvents.TakeWhile(e => e.GameTime < gameTimeOverride).Count();
            _playByPlayEvents.Insert(index, entry); _lastEvent = entry; return entry;
        }
        private static void IncrementReliableTeamShot(PlayerTeam team, UnityEngine.Vector3 position, string id)
        { _teamShots.TryGetValue(team, out int count); _teamShots[team] = count + 1; }
        private static void EnsureGameEndEventForExport() { }
        private static void ExportGameStats() { Exports++; Lifecycle.Add("export"); }
        private static void CapturePreviousGameSnapshotIfAvailable(string reason) => Lifecycle.Add("freeze");
        private static void ResetLiveStatsForNewGameStart() { Resets++; Lifecycle.Add("reset"); ResetGoalReconciliation(); _goals.Clear(); _playByPlayEvents.Clear(); }

        internal sealed class BoxscoreTeamSnapshot
        {
            public int ShotsOnGoal, Passes, FaceoffWins, FaceoffTotal, Takeaways, Giveaways, Blocks, ZoneExits, ZoneEntries;
            public double PossessionTimeSeconds;
        }
    }
}
