using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Codebase;
using HarmonyLib;
using Newtonsoft.Json;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using OPLStats_Stats.Configs;

namespace OPLStats_Stats;

public partial class Stats
{
	internal abstract class Check
	{
		internal bool HasToCheck { get; set; }

		internal int FramesChecked { get; set; }
	}

	internal class SaveCheck : Check
	{
		internal string ShooterSteamId { get; set; } = "";

		internal PlayerTeam ShooterTeam { get; set; } = PlayerTeam.Blue;

		internal bool HitStick { get; set; }

		internal string SaveSurface { get; set; } = "Body";
	}

	internal class BlockCheck : Check
	{
		internal string BlockerSteamId { get; set; } = "";

		internal PlayerTeam ShooterTeam { get; set; } = PlayerTeam.Blue;

		internal bool ShotWasOnNet { get; set; }

		internal float BlockGameTime { get; set; }
	}

	internal class Possession
	{
		internal string SteamId { get; set; } = "";

		internal PlayerTeam Team { get; set; }

		internal DateTime Date { get; set; } = DateTime.MinValue;
	}

	internal class PostHitPosition
	{
		public float X { get; set; }

		public float Y { get; set; }

		public float Z { get; set; }

		public float GameTimeSeconds { get; set; }
	}

	internal class ExpectedGoalsExportData
	{
		public bool Enabled { get; set; }

		public string ModelVersion { get; set; } = "";

		public string TrainedThrough { get; set; } = "";

		public string ModelType { get; set; } = "";

		public int ShotsEvaluated { get; set; }

		public Dictionary<string, double> ShooterXgBySteamId { get; } = new Dictionary<string, double>();

		public Dictionary<string, double> GoalieXgaBySteamId { get; } = new Dictionary<string, double>();
	}

	internal class ResolvedPlayByPlaySummary
	{
		public Dictionary<string, int> GoalsBySteamId { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

		public Dictionary<string, int> SogBySteamId { get; } = new Dictionary<string, int>(StringComparer.Ordinal);

		public Dictionary<string, (int ShotsFaced, int GoalsAllowed)> GoalieSummary { get; } = new Dictionary<string, (int ShotsFaced, int GoalsAllowed)>(StringComparer.Ordinal);

		public HashSet<int> OfficialGoalShotEventIds { get; } = new HashSet<int>();

		public HashSet<int> OwnGoalShotEventIds { get; } = new HashSet<int>();
	}

	internal class BoxscoreOverlayView : CurrentUIView
	{
		public override void Awake()
		{
			base.Awake();
			InputCapture = CurrentUIInputCapture.WhileVisible;
		}

		protected override bool ShouldBeVisible => _boxscoreVisible && GlobalStateManager.UIPhase == UIPhase.Playing;

		public override bool BlocksGameInput => _boxscoreVisible;

		public override bool ClaimsClick => _boxscoreVisible;

		protected override VisualElement ResolveView(VisualElement root)
		{
			if (_boxscoreOverlay != null && _boxscoreOverlay.parent != root)
			{
				root.Add(_boxscoreOverlay);
			}
			return _boxscoreOverlay;
		}

		protected override bool HandleCancel()
		{
			if (!_boxscoreVisible)
			{
				return false;
			}
			HideBoxscorePanel(setPauseSuppression: true);
			return true;
		}

		protected override void HandleHidden()
		{
			if (_boxscoreVisible)
			{
				HideBoxscorePanel();
			}
		}

		public override void OnDestroy()
		{
			CurrentUIManager.UnregisterView(this);
			base.OnDestroy();
		}
	}

	internal class BoxscoreSnapshotBase
	{
		public string RequestedTab { get; set; } = "";

		public string Summary { get; set; } = "";

		public string Error { get; set; } = "";

		public List<string> AvailableTabs { get; set; } = new List<string>();
	}

	internal class BoxscoreStarSnapshot
	{
		public int Rank { get; set; }

		public string Name { get; set; } = "";

		public string Team { get; set; } = "";

		public string Position { get; set; } = "";

		public string Summary { get; set; } = "";

		public double Score { get; set; }
	}

	internal class BoxscoreLeaderRowSnapshot
	{
		public string Category { get; set; } = "";

		public string Name { get; set; } = "";

		public string Team { get; set; } = "";

		public string Position { get; set; } = "";

		public string Value { get; set; } = "";

		public string Detail { get; set; } = "";
	}

	internal class BoxscoreLeadersSnapshot : BoxscoreSnapshotBase
	{
		public List<BoxscoreStarSnapshot> Stars { get; set; } = new List<BoxscoreStarSnapshot>();

		public List<BoxscoreLeaderRowSnapshot> Leaders { get; set; } = new List<BoxscoreLeaderRowSnapshot>();
	}

	internal class BoxscoreTeamStatRowSnapshot
	{
		public string Label { get; set; } = "";

		public string RedValue { get; set; } = "";

		public string BlueValue { get; set; } = "";

		public bool HighlightRed { get; set; }

		public bool HighlightBlue { get; set; }
	}

	internal class BoxscoreGameStatsSnapshot : BoxscoreSnapshotBase
	{
		public int RedScore { get; set; }

		public int BlueScore { get; set; }

		public List<BoxscoreTeamStatRowSnapshot> Rows { get; set; } = new List<BoxscoreTeamStatRowSnapshot>();
	}

	internal class BoxscorePlayerStatsRowSnapshot
	{
		public string SteamId { get; set; } = "";

		public string Team { get; set; } = "";

		public bool IsGoalie { get; set; }

		public List<string> Cells { get; set; } = new List<string>();
	}

	internal class BoxscorePlayerStatsSnapshot : BoxscoreSnapshotBase
	{
		public List<string> SkaterColumns { get; set; } = new List<string>();

		public List<BoxscorePlayerStatsRowSnapshot> SkaterRows { get; set; } = new List<BoxscorePlayerStatsRowSnapshot>();

		public List<string> GoalieColumns { get; set; } = new List<string>();

		public List<BoxscorePlayerStatsRowSnapshot> GoalieRows { get; set; } = new List<BoxscorePlayerStatsRowSnapshot>();
	}

	internal class BoxscorePlayerSnapshot
	{
		public string SteamId { get; set; } = "";

		public string Name { get; set; } = "";

		public PlayerTeam Team { get; set; } = PlayerTeam.None;

		public string TeamLabel { get; set; } = "spectator";

		public string Position { get; set; } = "";

		public bool IsGoalie { get; set; }

		public int Goals { get; set; }

		public int Assists { get; set; }

		public int Sog { get; set; }

		public int IndividualCorsiFor { get; set; }

		public int OnIceTeamShotAttempts { get; set; }

		public double IndividualCorsiForPercentage { get; set; }

		public int Blocks { get; set; }

		public int Passes { get; set; }

		public int Exits { get; set; }

		public int Entries { get; set; }

		public int Hits { get; set; }

		public int HitsTaken { get; set; }

		public int Turnovers { get; set; }

		public int Takeaways { get; set; }

		public int PuckTouches { get; set; }

		public double PossessionTimeSeconds { get; set; }

		public double TimeOnIceSeconds { get; set; }

		public double DefensiveZonePossessionTimeSeconds { get; set; }

		public double NeutralZonePossessionTimeSeconds { get; set; }

		public double OffensiveZonePossessionTimeSeconds { get; set; }

		public double DefensiveZoneTimeOnIceSeconds { get; set; }

		public double NeutralZoneTimeOnIceSeconds { get; set; }

		public double OffensiveZoneTimeOnIceSeconds { get; set; }

		public int PostHits { get; set; }

		public int FaceoffWins { get; set; }

		public int FaceoffLosses { get; set; }

		public double Xg { get; set; }

		public int PlusMinus { get; set; }

		public int ShotsFaced { get; set; }

		public int Saves { get; set; }

		public int GoalsAllowed { get; set; }

		public double SavePercentage { get; set; }

		public int BodySaves { get; set; }

		public int PadSaves { get; set; }

		public int StickSaves { get; set; }

		public double Xga { get; set; }

		public double Gsax { get; set; }

		// Share of the team's influence pool (see ApplyInfluence).
		public double Influence { get; set; }

		public int Points => Goals + Assists;
	}

	internal class BoxscoreTeamSnapshot
	{
		public PlayerTeam Team { get; set; }

		public string Label { get; set; } = "";

		public int Goals { get; set; }

		public int Assists { get; set; }

		public int ShotsOnGoal { get; set; }

		public double ExpectedGoals { get; set; }

		public int Saves { get; set; }

		public double ExpectedGoalsAgainst { get; set; }

	public int FaceoffWins { get; set; }

	public int FaceoffTotal { get; set; }

	public int Passes { get; set; }

	public int Hits { get; set; }

		public int Blocks { get; set; }

		public int Giveaways { get; set; }

		public int Takeaways { get; set; }

		public int ZoneEntries { get; set; }

	public int ZoneExits { get; set; }

	public double PossessionTimeSeconds { get; set; }

	public double DefensiveZonePossessionTimeSeconds { get; set; }

		public double NeutralZonePossessionTimeSeconds { get; set; }

		public double OffensiveZonePossessionTimeSeconds { get; set; }
	}

	internal class LiveBoxscoreData
	{
		public List<BoxscorePlayerSnapshot> Players { get; set; } = new List<BoxscorePlayerSnapshot>();

		public BoxscoreTeamSnapshot RedTeam { get; set; } = new BoxscoreTeamSnapshot
		{
			Team = PlayerTeam.Red,
			Label = "Red"
		};

		public BoxscoreTeamSnapshot BlueTeam { get; set; } = new BoxscoreTeamSnapshot
		{
			Team = PlayerTeam.Blue,
			Label = "Blue"
		};

		public ExpectedGoalsExportData ExpectedGoals { get; set; } = new ExpectedGoalsExportData();
	}

	internal class FrozenGameExportSnapshot
	{
		public string GameReferenceId { get; set; } = "";

		public DateTime FrozenAtUtc { get; set; } = DateTime.UtcNow;

		public int SourceEventCount { get; set; }

		public int SourceGoalCount { get; set; }

		public int SourceShootoutAttemptCount { get; set; }

		public bool SourceShootoutCompleted { get; set; }

		public int RedScore { get; set; }

		public int BlueScore { get; set; }

		public bool WasOvertime { get; set; }

		public string WinningGoalScorerSteamId { get; set; } = "";

		public PlayerTeam WinningTeam { get; set; } = PlayerTeam.None;

		public List<GoalInfo> Goals { get; set; } = new List<GoalInfo>();

		public List<BoxscoreShootoutAttemptRecord> ShootoutAttempts { get; set; } = new List<BoxscoreShootoutAttemptRecord>();

		public List<PlayByPlayEvent> PlayByPlayEvents { get; set; } = new List<PlayByPlayEvent>();

		public ExpectedGoalsExportData ExpectedGoals { get; set; } = new ExpectedGoalsExportData();

		public ResolvedPlayByPlaySummary ResolvedPlayByPlaySummary { get; set; } = new ResolvedPlayByPlaySummary();

		public LiveBoxscoreData LiveData { get; set; } = new LiveBoxscoreData();

		public Dictionary<int, string> Stars { get; set; } = new Dictionary<int, string>();

		public Dictionary<string, PlayerRoleParticipationSnapshot> PlayerRoleParticipation { get; set; } = new Dictionary<string, PlayerRoleParticipationSnapshot>(StringComparer.Ordinal);
	}

	internal class PlayerRoleParticipationSnapshot
	{
		public bool PlayedSkater { get; set; }

		public bool PlayedGoalie { get; set; }

		public string LastSkaterPosition { get; set; } = "";

		public double SkaterTimeOnIceSeconds { get; set; }

		public double GoalieTimeOnIceSeconds { get; set; }

		public double[] SkaterTimeOnIceByZone { get; set; } = new double[3];

		public double[] GoalieTimeOnIceByZone { get; set; } = new double[3];
	}





	private static readonly string MOD_VERSION = "1.0";

	private static readonly string SERVER_SIGNATURE_TOKEN = "domastatsbranch";
}
