using System;
using System.Collections.Generic;
using Codebase;
using UnityEngine;

namespace OPLStats_Stats;

public partial class Stats
{
    private sealed class PossessionTransfer
    {
        internal string Winner, Loser;
        internal PlayerTeam WinnerTeam, LoserTeam;
        internal int Period;
        internal ulong PuckId;
        internal long PlaySequence;
        internal long LostPossessionSequence;
        internal float GameTime;
        internal PlayByPlayEvent Takeaway, Turnover;
        internal bool Cancelled;
    }

    private static readonly LockDictionary<string, DateTime> _lastTakeawayTime = new LockDictionary<string, DateTime>();
    private static readonly LockDictionary<string, DateTime> _lastTurnoverTime = new LockDictionary<string, DateTime>();
    private static readonly Dictionary<string, List<PossessionTransfer>> _recentTransfers = new Dictionary<string, List<PossessionTransfer>>();
    private static readonly HashSet<string> _committedTransferEpisodes = new HashSet<string>();

    private static void ResetPossessionTransfers()
    {
        _recentTransfers.Clear();
        _committedTransferEpisodes.Clear();
        _lastTakeawayTime.Clear();
        _lastTurnoverTime.Clear();
    }

    private static bool TryCommitPossessionTransfer(Player winner, Player loser, Puck puck, float gameTime, long lostPossessionSequence = 0)
    {
        if (!winner || !loser || !puck || _isShootoutActive || _paused || !_logic ||
            winner.Team == loser.Team || !IsTrackedStatTeam(winner.Team) || !IsTrackedStatTeam(loser.Team) ||
            CurrentNetworkBehaviourSingleton<GameManager>.Instance == null ||
            CurrentNetworkBehaviourSingleton<GameManager>.Instance.Phase != GamePhase.Play) return false;

        string winnerId = PuckApi.SteamId(winner), loserId = PuckApi.SteamId(loser);
        if (string.IsNullOrEmpty(winnerId) || string.IsNullOrEmpty(loserId) || winnerId == loserId) return false;
        if (lostPossessionSequence == 0) lostPossessionSequence = _statPossessionSequence;
        string episode = puck.NetworkObjectId + ":" + lostPossessionSequence + ":" + loserId;
        if (_committedTransferEpisodes.Contains(episode)) return false;
        DateTime now = DateTime.UtcNow;
        // The existing one-second cooldown is a single decision for the pair.
        // No counter/event/cooldown is changed if either participant is blocked.
        if ((_lastTakeawayTime.TryGetValue(winnerId, out DateTime lastTakeaway) && (now - lastTakeaway).TotalSeconds < 1) ||
            (_lastTurnoverTime.TryGetValue(loserId, out DateTime lastTurnover) && (now - lastTurnover).TotalSeconds < 1)) return false;

        var transfer = new PossessionTransfer
        {
            Winner = winnerId, Loser = loserId, WinnerTeam = winner.Team, LoserTeam = loser.Team,
            Period = GetCurrentPeriod(), PlaySequence = _statPlaySequence, PuckId = puck.NetworkObjectId, GameTime = gameTime,
            LostPossessionSequence = lostPossessionSequence
        };
        PlayByPlayEvent previousLastEvent = _lastEvent;
        Vector3 position = puck.transform.position;
        Vector3 velocity = puck.GetComponent<Rigidbody>()?.linearVelocity ?? Vector3.zero;
        try
        {
            transfer.Takeaway = RecordPlayByPlayEventInternal(PlayByPlayEventType.Takeaway, winner, position, velocity,
                "successful", "", skipPossessionReset: true, gameTimeOverride: gameTime,
                teamInPossessionOverride: StatTeamLabel(transfer.WinnerTeam));
            transfer.Turnover = RecordPlayByPlayEventInternal(PlayByPlayEventType.Turnover, loser, position, velocity,
                "failed", "", skipPossessionReset: true, gameTimeOverride: gameTime,
                teamInPossessionOverride: StatTeamLabel(transfer.LoserTeam));
            if (transfer.Takeaway == null || transfer.Turnover == null) return false;
            if (transfer.PlaySequence != _statPlaySequence || transfer.Period != GetCurrentPeriod())
            {
                _playByPlayEvents.Remove(transfer.Takeaway);
                _playByPlayEvents.Remove(transfer.Turnover);
                transfer.Takeaway = transfer.Turnover = null;
                return false;
            }

            // Use the returned references: backdated events are inserted into
            // the middle of the collection, and CSV row numbers are not IDs.
            transfer.Takeaway.PlaySequence = transfer.Turnover.PlaySequence = transfer.PlaySequence;
            transfer.Takeaway.PuckNetworkId = transfer.Turnover.PuckNetworkId = transfer.PuckId;
            if (!_recentTransfers.TryGetValue(loserId, out List<PossessionTransfer> recent))
                _recentTransfers.Add(loserId, recent = new List<PossessionTransfer>());
            recent.Add(transfer);
            _committedTransferEpisodes.Add(episode);
            // Keep the current play's records, including all five seconds of
            // the cancellation window. A delayed shot may be backdated.
            _lastTakeawayTime[winnerId] = _lastTurnoverTime[loserId] = now;
            AdjustTransferCounts(transfer, 1);
            return true;
        }
        finally
        {
            if (transfer.Takeaway == null || transfer.Turnover == null)
            {
                if (transfer.Takeaway != null) _playByPlayEvents.Remove(transfer.Takeaway);
                if (transfer.Turnover != null) _playByPlayEvents.Remove(transfer.Turnover);
                _lastEvent = transfer.PlaySequence == _statPlaySequence ? previousLastEvent : null;
            }
        }
    }

    private static void AdjustTransferCounts(PossessionTransfer transfer, int delta)
    {
        AdjustTransferCounter(_takeaways, transfer.Winner, delta, "oomtm450_statsTAKEAWAY");
        AdjustTransferCounter(_turnovers, transfer.Loser, delta, "oomtm450_statsTURNOVER");
        AdjustTransferCounter(_teamTakeaways, transfer.WinnerTeam, delta, "oomtm450_statsTEAM_TAKEAWAYS");
        AdjustTransferCounter(_teamTurnovers, transfer.LoserTeam, delta, "oomtm450_statsTEAM_TURNOVERS");
    }

    private static void AdjustTransferCounter<TKey>(LockDictionary<TKey, int> counters, TKey key, int delta, string message)
    {
        counters.TryGetValue(key, out int count);
        counters[key] = Math.Max(0, count + delta);
        QueueStatUpdate(message + key, counters[key].ToString());
    }

    private static void CancelTurnoverIfShotOccurred(PlayByPlayEvent shot)
    {
        if (shot == null || string.IsNullOrEmpty(shot.PlayerSteamId) ||
            !_recentTransfers.TryGetValue(shot.PlayerSteamId, out List<PossessionTransfer> recent)) return;
        for (int i = recent.Count - 1; i >= 0; i--)
        {
            PossessionTransfer transfer = recent[i];
            if (transfer.Cancelled || transfer.Period != shot.Period || transfer.PlaySequence != shot.PlaySequence ||
                transfer.PuckId != shot.PuckNetworkId || transfer.LostPossessionSequence != shot.PossessionSequence ||
                transfer.LoserTeam != (PlayerTeam)shot.PlayerTeam || Math.Abs(shot.GameTime - transfer.GameTime) > 5) continue;
            transfer.Cancelled = true;
            _playByPlayEvents.Remove(transfer.Takeaway);
            _playByPlayEvents.Remove(transfer.Turnover);
            if (ReferenceEquals(_lastEvent, transfer.Takeaway) || ReferenceEquals(_lastEvent, transfer.Turnover)) _lastEvent = shot;
            AdjustTransferCounts(transfer, -1);
            recent.RemoveAt(i);
        }
    }
}
