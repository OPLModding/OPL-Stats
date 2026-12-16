using System.Collections.Generic;
using System.Text.Json;
using Codebase;

// Only the game's external storage/recording API is simulated. The counter
// publication and boxscore selection under test are linked production code.
public enum PlayerTeam { None, Red, Blue }
public enum PlayerRole { Attacker, Goalie }
public readonly record struct PlayerSnapshot(string SteamId, PlayerTeam Team, PlayerRole Role);
public sealed class SkaterStatistics { public int blockedShots; }
public sealed class GoalieStatistics { public int saves, goalsAgainst; }
public sealed class PlayerResult
{
    public SkaterStatistics skater = new SkaterStatistics();
    public GoalieStatistics goalie = new GoalieStatistics();
    public int ShotsOnGoal;
    public int GetTotalShotsOnGoal() => ShotsOnGoal;
}

public static class MatchStatisticsRegistry
{
    public static readonly Dictionary<(string, PlayerTeam), PlayerResult> Results = new();
    public static PlayerResult GetPlayerResult(string steamId, PlayerTeam team)
        => Results.TryGetValue((steamId, team), out PlayerResult result) ? result : null;
}

namespace OPLStats_Stats
{
    public partial class Stats
    {
        private static readonly LockDictionary<string, int> _blocks = new();
        private static readonly LockDictionary<string, int> _sog = new();
        private static readonly LockDictionary<string, (int Saves, int Shots)> _savePerc = new();
        internal static readonly Dictionary<string, string> QueuedUpdates = new();
        internal static int BlockNotifications;
        internal static bool ReliableShotTrackingEnabled = true;

        private static void QueueStatUpdate(string name, string value)
        {
            QueuedUpdates[name] = value;
            if (name.StartsWith("oomtm450_statsBLOCK")) BlockNotifications++;
        }

        internal static void Publish(PlayerSnapshot actor) => PublishReliablePlayerCounts(actor);
        internal static int ReadBlocks(string id) => _blocks.TryGetValue(id, out int value) ? value : 0;
        internal static void SeedBlocks(string id, int value) => _blocks[id] = value;
        internal static int SelectSnapshotBlocks(string id, PlayerTeam team, int? offlineFallback = null)
            => GetBoxscoreBlockCount(id, team, offlineFallback);
        internal static string SerializePlayerStats(string id, PlayerTeam team, int? offlineFallback = null)
            => JsonSerializer.Serialize(new Dictionary<string, object>
                { ["steamId"] = id, ["blocks"] = GetBoxscoreBlockCount(id, team, offlineFallback) });
        internal static void Reset()
        {
            MatchStatisticsRegistry.Results.Clear();
            _blocks.Clear(); _sog.Clear(); _savePerc.Clear();
            QueuedUpdates.Clear(); BlockNotifications = 0;
            ReliableShotTrackingEnabled = true;
        }
    }
}
