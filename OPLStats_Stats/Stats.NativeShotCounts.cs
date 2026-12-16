using System;

namespace OPLStats_Stats;

public partial class Stats
{
    // Keep native shot results, the mod's live caches and network consumers in
    // sync. Copy totals rather than incrementing: the tracker already recorded
    // the event in MatchStatistics, and publication can happen more than once.
    private static void PublishReliablePlayerCounts(PlayerSnapshot actor)
    {
        PlayerResult result = MatchStatisticsRegistry.GetPlayerResult(actor.SteamId, actor.Team);
        if (result == null) return;
        int sog = result.GetTotalShotsOnGoal();
        _sog[actor.SteamId] = sog;
        QueueStatUpdate("oomtm450_statsSOG" + actor.SteamId, sog.ToString());

        if (result.skater != null)
        {
            int blocks = Math.Max(0, result.skater.blockedShots);
            if (!_blocks.TryGetValue(actor.SteamId, out int previousBlocks) || previousBlocks != blocks)
            {
                _blocks[actor.SteamId] = blocks;
                // QueueStatUpdate also invalidates live/frozen export caches.
                QueueStatUpdate("oomtm450_statsBLOCK" + actor.SteamId, blocks.ToString());
            }
        }

        if (actor.Role != PlayerRole.Goalie) return;
        var values = (result.goalie.saves, result.goalie.saves + result.goalie.goalsAgainst);
        _savePerc[actor.SteamId] = values;
        QueueStatUpdate("oomtm450_statsSAVEPERC" + actor.SteamId, values.ToString());
    }

    private static int GetBoxscoreBlockCount(string steamId, PlayerTeam team, int? fallbackOfficialBlocks = null)
    {
        _blocks.TryGetValue(steamId, out int trackedBlocks);
        // Clients use server-supplied totals; keep the legacy tracking option's
        // existing source selection when native reconciliation is disabled.
        if (!ReliableShotTrackingEnabled) return Math.Max(0, fallbackOfficialBlocks ?? trackedBlocks);
        // Live Player exposes SOG/saves but not blockedShots. Read the same
        // registry for connected and disconnected players instead of selecting
        // the stale mod cache just because a live Player still exists.
        PlayerResult result = MatchStatisticsRegistry.GetPlayerResult(steamId, team);
        int? nativeBlocks = result?.skater?.blockedShots ?? fallbackOfficialBlocks;
        if (nativeBlocks.HasValue) return Math.Max(0, nativeBlocks.Value);
        return Math.Max(0, trackedBlocks);
    }
}
