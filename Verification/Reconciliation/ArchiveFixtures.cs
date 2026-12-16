using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using Codebase;

namespace OPLStats_Stats;

public partial class Stats
{
    private static List<string> CsvFields(string line)
    {
        var fields = new List<string>();
        var value = new StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char c = line[i];
            if (c == '"' && (quoted || value.Length == 0))
            {
                if (quoted && i + 1 < line.Length && line[i + 1] == '"') { value.Append('"'); i++; }
                else quoted = !quoted;
            }
            else if (c == ',' && !quoted) { fields.Add(value.ToString()); value.Clear(); }
            else value.Append(c);
        }
        fields.Add(value.ToString()); return fields;
    }

    private static void VerifyArchiveFixtures(string directory)
    {
        int games = 0, acceptedGoals = 0, recoveredShots = 0, changedPlusMinus = 0;
        foreach (string jsonFile in Directory.GetFiles(directory, "*_stats.json").OrderBy(x => x))
        {
            ResetTest(); PuckApi.Players.Clear();
            using JsonDocument json = JsonDocument.Parse(File.ReadAllText(jsonFile));
            JsonElement[] players = json.RootElement.GetProperty("players").EnumerateArray().ToArray();
            var teams = new Dictionary<string, PlayerTeam>();
            foreach (JsonElement player in players)
            {
                string id = player.GetProperty("steamId").GetString();
                string teamName = player.GetProperty("team").GetString();
                if (!Enum.TryParse(teamName, true, out PlayerTeam team)) continue;
                string position = player.GetProperty("position").GetString();
                AddPlayer(id, team, position == "G").Position = position;
                teams[id] = team;
            }
            string csvFile = jsonFile.Replace("_stats.json", "_playbyplay.csv");
            string[] lines = File.ReadAllLines(csvFile);
            string[] header = CsvFields(lines[1]).ToArray();
            var events = new List<PlayByPlayEvent>();
            foreach (string line in lines.Skip(2))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                List<string> values = CsvFields(line);
                Check(values.Count == header.Length, "CSV field count: " + csvFile);
                string Value(string key) => values[Array.IndexOf(header, key)];
                string id = Value("playerReferenceSteamID").Replace("=", "").Trim('"');
                var entry = new PlayByPlayEvent
                {
                    EventId = int.Parse(Value("id")), EventType = Enum.Parse<PlayByPlayEventType>(Value("name"), true),
                    Period = int.Parse(Value("period")), GameTime = float.Parse(Value("gameTime"), CultureInfo.InvariantCulture),
                    PlayerSteamId = id, PlayerName = Value("playerName"), PlayerPosition = Value("playerPosition"),
                    PlayerTeam = teams.TryGetValue(id, out var team) ? (int)team : 0,
                    ShotId = long.Parse(Value("shotId")), Outcome = Value("outcome"), Flags = Value("flags"),
                    TeamForwardsSteamID = Value("teamForwardsSteamID"), TeamDefencemenSteamID = Value("teamDefencemenSteamID"),
                    TeamGoalieSteamID = Value("teamGoalieSteamID"), OpposingTeamForwardsSteamID = Value("opposingTeamForwardsSteamID"),
                    OpposingTeamDefencemenSteamID = Value("opposingTeamDefencemenSteamID"), OpposingTeamGoalieSteamID = Value("opposingTeamGoalieSteamID")
                };
                events.Add(entry);
                if (entry.EventType == PlayByPlayEventType.Shot || entry.EventType == PlayByPlayEventType.Save) _playByPlayEvents.Add(entry);
            }
            _nextPlayByPlayEventId = events.Max(e => e.EventId) + 1;
            _nextReliableShotId = events.Max(e => e.ShotId);
            foreach (JsonElement goal in json.RootElement.GetProperty("teamStats").GetProperty("goals").EnumerateArray())
            {
                string id = goal.GetProperty("scorer").GetString();
                int period = goal.GetProperty("period").GetInt32();
                float time = goal.GetProperty("gameTime").GetSingle();
                PlayByPlayEvent captured = events.Single(e => e.EventType == PlayByPlayEventType.Goal && e.PlayerSteamId == id && e.Period == period && e.GameTime == time);
                PlayByPlayEvent shot = events.LastOrDefault(e => e.EventType == PlayByPlayEventType.Shot && e.Outcome == "goal" && e.GoalId == 0 &&
                    e.PlayerSteamId == id && e.Period == period && e.GameTime <= time + 1 && time - e.GameTime <= 15);
                BeginStatPlay(); captured.PlaySequence = _statPlaySequence;
                var scorer = new PlayerSnapshot(id, teams[id], captured.PlayerPosition == "G" ? PlayerRole.Goalie : PlayerRole.Attacker);
                GoalInfo accepted = CommitConfirmedGoal(teams[id], scorer, null, null, null, null, shot, captured, "native");
                Check(accepted.GoalEvent.GoalId == accepted.GoalId && accepted.LinkedShot.GoalId == accepted.GoalId, "fixture linkage");
                if (!accepted.LinkedShot.HasReleaseGeometry) recoveredShots++;
                acceptedGoals++;
            }
            CalculatePlusMinus();
            foreach (JsonElement player in players.Where(p => p.TryGetProperty("plusMinus", out _)))
            {
                string id = player.GetProperty("steamId").GetString();
                int before = player.GetProperty("plusMinus").GetInt32(), after = Counter(_plusMinus, id);
                if (before != after)
                {
                    Check(Path.GetFileName(jsonFile).Contains("20261210_190212") && Math.Abs(after - before) == 1, "unexpected plus/minus fixture change");
                    changedPlusMinus++;
                }
            }
            games++;
        }
        Check(games == 15 && acceptedGoals == 85 && recoveredShots == 1 && changedPlusMinus == 8, "archive regression totals");
        Console.WriteLine($"PASS archive fixtures: {games} games, {acceptedGoals} accepted goals; one missing shot recovered; eight affected skater +/- values corrected; other +/- values preserved.");
    }
}
