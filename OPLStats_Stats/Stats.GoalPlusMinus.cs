using System;
using System.Collections.Generic;
using System.Linq;

namespace OPLStats_Stats;

public partial class Stats
{
	private static void CalculatePlusMinus()
	{
		_plusMinus.Clear();
		IEnumerable<PlayByPlayEvent> confirmedGoals = _goals.Select(g => g.GoalEvent).Where(e => e != null);
		IEnumerable<PlayByPlayEvent> legacyOwnGoals = GetOfficialOwnGoalEvents(_orderedAnalyticsEvents).Select(x => x.Event).Where(e => e.GoalId == 0);
		foreach (PlayByPlayEvent item in confirmedGoals.Concat(legacyOwnGoals))
		{
			if (item.PlayerTeam == 0 && item.EventType != PlayByPlayEventType.OwnGoal)
			{
				continue;
			}
			HashSet<string> hashSet = new HashSet<string>();
			HashSet<string> hashSet2 = new HashSet<string>();
			if (item.EventType == PlayByPlayEventType.OwnGoal)
			{
				hashSet.UnionWith(ExtractSteamIdsFromRosterField(item.OpposingTeamForwardsSteamID));
				hashSet.UnionWith(ExtractSteamIdsFromRosterField(item.OpposingTeamDefencemenSteamID));
				hashSet2.UnionWith(ExtractSteamIdsFromRosterField(item.TeamForwardsSteamID));
				hashSet2.UnionWith(ExtractSteamIdsFromRosterField(item.TeamDefencemenSteamID));
			}
			else
			{
				hashSet.UnionWith(ExtractSteamIdsFromRosterField(item.TeamForwardsSteamID));
				hashSet.UnionWith(ExtractSteamIdsFromRosterField(item.TeamDefencemenSteamID));
				hashSet2.UnionWith(ExtractSteamIdsFromRosterField(item.OpposingTeamForwardsSteamID));
				hashSet2.UnionWith(ExtractSteamIdsFromRosterField(item.OpposingTeamDefencemenSteamID));
			}
			int value;
			foreach (string item4 in hashSet)
			{
				if (!string.IsNullOrEmpty(item4))
				{
					if (!_plusMinus.TryGetValue(item4, out value))
					{
						_plusMinus.Add(item4, 0);
					}
					_plusMinus[item4]++;
				}
			}
			foreach (string item5 in hashSet2)
			{
				if (!string.IsNullOrEmpty(item5))
				{
					if (!_plusMinus.TryGetValue(item5, out value))
					{
						_plusMinus.Add(item5, 0);
					}
					_plusMinus[item5]--;
				}
			}
		}
	}

	private static List<(PlayByPlayEvent Event, int Index)> GetOfficialOwnGoalEvents(List<PlayByPlayEvent> orderedEvents)
	{
		List<(PlayByPlayEvent Event, int Index)> list = new List<(PlayByPlayEvent Event, int Index)>();
		if (orderedEvents == null)
		{
			return list;
		}
		HashSet<long> seenGoalIds = new HashSet<long>();
		float num = -999f;
		int num2 = -1;
		int num3 = int.MinValue;
		for (int i = 0; i < orderedEvents.Count; i++)
		{
			PlayByPlayEvent playByPlayEvent = orderedEvents[i];
			if (playByPlayEvent == null || playByPlayEvent.EventType != PlayByPlayEventType.OwnGoal)
			{
				continue;
			}
			if (playByPlayEvent.GoalId != 0 && !seenGoalIds.Add(playByPlayEvent.GoalId)) continue;
			if (playByPlayEvent.GoalId == 0 && playByPlayEvent.Period == num2 && playByPlayEvent.PlayerTeam == num3 && Math.Abs(playByPlayEvent.GameTime - num) <= 1.5f)
			{
				continue;
			}
			list.Add((playByPlayEvent, i));
			num = playByPlayEvent.GameTime;
			num2 = playByPlayEvent.Period;
			num3 = playByPlayEvent.PlayerTeam;
		}
		return list;
	}

}
