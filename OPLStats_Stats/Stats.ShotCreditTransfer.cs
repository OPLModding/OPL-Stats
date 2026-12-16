using System;

namespace OPLStats_Stats;

public partial class Stats
{
    private static void TransferReliableShotCredit(MatchStatistics statistics, PlayByPlayEvent shot, PlayerSnapshot scorer)
    {
        if (shot == null || shot.PlayerSteamId == scorer.SteamId || shot.PlayerTeam != (int)scorer.Team) return;
        string previousId = shot.PlayerSteamId;
        if (shot.NativeAttemptCredited)
        {
            RoleStatistics previous = NativeRoleStatistics(new PlayerSnapshot(previousId, scorer.Team, shot.NativeAttemptRole));
            if (previous != null) previous.shotAttempts = Math.Max(0, previous.shotAttempts - 1);
            statistics.RecordShotAttempt(scorer);
            shot.NativeAttemptRole = scorer.Role;
            AdjustTransferCounter(_shotAttempts, previousId, -1, "oomtm450_statsSHOT_ATTEMPTS");
            AdjustTransferCounter(_shotAttempts, scorer.SteamId, 1, "oomtm450_statsSHOT_ATTEMPTS");
        }
        if (shot.NativeSogCredited)
        {
            RoleStatistics previous = NativeRoleStatistics(new PlayerSnapshot(previousId, scorer.Team, shot.NativeCreditRole));
            if (previous != null) previous.shotsOnGoal = Math.Max(0, previous.shotsOnGoal - 1);
            statistics.RecordShotOnGoal(scorer);
            shot.NativeCreditRole = scorer.Role;
            if (shot.Flags.Contains("HomePlate"))
            {
                AdjustTransferCounter(_homePlateSogs, previousId, -1, "oomtm450_statsHOME_PLATE_SOGS");
                AdjustTransferCounter(_homePlateSogs, scorer.SteamId, 1, "oomtm450_statsHOME_PLATE_SOGS");
            }
        }
        Player player = Codebase.PuckApi.GetPlayerBySteamId(scorer.SteamId);
        shot.PlayerSteamId = scorer.SteamId;
        shot.PlayerName = player ? Codebase.PuckApi.Username(player) : scorer.SteamId;
        shot.PlayerPosition = scorer.Role == PlayerRole.Goalie ? "G" : player ? GetPlayerPosition(player) : "";
        shot.PlayerJersey = player ? Codebase.PuckApi.Number(player) : 0;
        (StatisticsRecordedField?.GetValue(statistics) as Action<string>)?.Invoke(previousId);
        PublishReliablePlayerCounts(new PlayerSnapshot(previousId, scorer.Team, PlayerRole.Attacker));
        PublishReliablePlayerCounts(scorer);
    }
}
