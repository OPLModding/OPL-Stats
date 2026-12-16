using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

namespace OPLStats_Stats;

public partial class Stats
{
	internal class GoalInfo
	{
		public long GoalId { get; set; }
		public long ShotId { get; set; }
		internal PlayByPlayEvent GoalEvent;
		internal PlayByPlayEvent LinkedShot;
		internal long PlaySequence;
		internal bool NativeConfirmed;
		internal MatchStatistics NativeStatistics;
		internal NativeGoalRecording NativeRecording;
		internal string ConfirmationSource = "";

		[JsonIgnore]
		internal bool IsTracked;

		private void SetTrackedValue<T>(ref T field, T value)
		{
			if (EqualityComparer<T>.Default.Equals(field, value)) return;
			field = value;
			if (IsTracked) MarkAnalyticsChanged(float.NegativeInfinity);
		}

		private float _gameTime;
		public float GameTime { get => _gameTime; set => SetTrackedValue(ref _gameTime, value); }

		private int _period;
		public int Period { get => _period; set => SetTrackedValue(ref _period, value); }

		private string _team = "";
		public string Team { get => _team; set => SetTrackedValue(ref _team, value); }

		private string _scorer = "";
		public string Scorer { get => _scorer; set => SetTrackedValue(ref _scorer, value); }

		private string _scorerPosition = "";
		public string ScorerPosition { get => _scorerPosition; set => SetTrackedValue(ref _scorerPosition, value); }

		private string _primaryAssist;
		public string PrimaryAssist { get => _primaryAssist; set => SetTrackedValue(ref _primaryAssist, value); }

		private string _primaryAssistPosition = "";
		public string PrimaryAssistPosition { get => _primaryAssistPosition; set => SetTrackedValue(ref _primaryAssistPosition, value); }

		private string _secondaryAssist;
		public string SecondaryAssist { get => _secondaryAssist; set => SetTrackedValue(ref _secondaryAssist, value); }

		private string _secondaryAssistPosition = "";
		public string SecondaryAssistPosition { get => _secondaryAssistPosition; set => SetTrackedValue(ref _secondaryAssistPosition, value); }

		private bool _gWG;
		public bool GWG { get => _gWG; set => SetTrackedValue(ref _gWG, value); }
	}

	internal class PlayByPlayEvent
	{
		private long _shotId, _goalId;
		public long ShotId { get => _shotId; set => SetTrackedValue(ref _shotId, value, false); }
		public long GoalId { get => _goalId; set => SetTrackedValue(ref _goalId, value, false); }
		private bool _hasReleaseGeometry = true;
		public bool HasReleaseGeometry { get => _hasReleaseGeometry; set => SetTrackedValue(ref _hasReleaseGeometry, value, false); }
		internal long PlaySequence;
		internal ulong PuckNetworkId;
		internal long PossessionSequence;
		internal bool NativeSogCredited, NativeAttemptCredited;
		internal PlayerRole NativeCreditRole;
		internal PlayerRole NativeAttemptRole;
		internal string NativeHomePlateGoalie = "";

		[JsonIgnore]
		internal bool IsTracked;

		private void SetTrackedValue<T>(ref T field, T value, bool orderingChanged)
		{
			if (EqualityComparer<T>.Default.Equals(field, value)) return;
			float previousTime = GameTime;
			field = value;
			if (IsTracked) EventDataChanged(this, previousTime, orderingChanged);
		}

		private int _eventId;
		public int EventId { get => _eventId; set => SetTrackedValue(ref _eventId, value, true); }

		private PlayByPlayEventType _eventType;
		public PlayByPlayEventType EventType { get => _eventType; set => SetTrackedValue(ref _eventType, value, false); }

		private float _gameTime;
		public float GameTime { get => _gameTime; set => SetTrackedValue(ref _gameTime, value, true); }

		private int _period;
		public int Period { get => _period; set => SetTrackedValue(ref _period, value, false); }

		private string _playerSteamId = "";
		public string PlayerSteamId { get => _playerSteamId; set => SetTrackedValue(ref _playerSteamId, value, false); }

		private string _playerName = "";
		public string PlayerName { get => _playerName; set => SetTrackedValue(ref _playerName, value, false); }

		private int _playerTeam;
		public int PlayerTeam { get => _playerTeam; set => SetTrackedValue(ref _playerTeam, value, false); }

		private string _playerPosition = "";
		public string PlayerPosition { get => _playerPosition; set => SetTrackedValue(ref _playerPosition, value, false); }

		private int _playerJersey;
		public int PlayerJersey { get => _playerJersey; set => SetTrackedValue(ref _playerJersey, value, false); }

		private float _playerSpeed;
		public float PlayerSpeed { get => _playerSpeed; set => SetTrackedValue(ref _playerSpeed, value, false); }

		private EventZone _zone;
		public EventZone Zone { get => _zone; set => SetTrackedValue(ref _zone, value, false); }

		private Vector3 _position;
		public Vector3 Position { get => _position; set => SetTrackedValue(ref _position, value, false); }

		private Vector3 _velocity;
		public Vector3 Velocity { get => _velocity; set => SetTrackedValue(ref _velocity, value, false); }

		private float _forceMagnitude;
		public float ForceMagnitude { get => _forceMagnitude; set => SetTrackedValue(ref _forceMagnitude, value, false); }

		private string _outcome = "successful";
		public string Outcome { get => _outcome; set => SetTrackedValue(ref _outcome, value, false); }

		private string _flags = "";
		public string Flags { get => _flags; set => SetTrackedValue(ref _flags, value, false); }

		private string _team = "";
		public string Team { get => _team; set => SetTrackedValue(ref _team, value, false); }

		private string _teamInPossession = "";
		public string TeamInPossession { get => _teamInPossession; set => SetTrackedValue(ref _teamInPossession, value, false); }

		private string _currentPlayInPossession = "";
		public string CurrentPlayInPossession { get => _currentPlayInPossession; set => SetTrackedValue(ref _currentPlayInPossession, value, false); }

		private string _scoreState = "";
		public string ScoreState { get => _scoreState; set => SetTrackedValue(ref _scoreState, value, false); }

		private string _teamForwardsSteamID = "";
		public string TeamForwardsSteamID { get => _teamForwardsSteamID; set => SetTrackedValue(ref _teamForwardsSteamID, value, false); }

		private string _teamDefencemenSteamID = "";
		public string TeamDefencemenSteamID { get => _teamDefencemenSteamID; set => SetTrackedValue(ref _teamDefencemenSteamID, value, false); }

		private string _teamGoalieSteamID = "";
		public string TeamGoalieSteamID { get => _teamGoalieSteamID; set => SetTrackedValue(ref _teamGoalieSteamID, value, false); }

		private string _opposingTeamForwardsSteamID = "";
		public string OpposingTeamForwardsSteamID { get => _opposingTeamForwardsSteamID; set => SetTrackedValue(ref _opposingTeamForwardsSteamID, value, false); }

		private string _opposingTeamDefencemenSteamID = "";
		public string OpposingTeamDefencemenSteamID { get => _opposingTeamDefencemenSteamID; set => SetTrackedValue(ref _opposingTeamDefencemenSteamID, value, false); }

		private string _opposingTeamGoalieSteamID = "";
		public string OpposingTeamGoalieSteamID { get => _opposingTeamGoalieSteamID; set => SetTrackedValue(ref _opposingTeamGoalieSteamID, value, false); }

		private DateTime _timestamp;
		public DateTime Timestamp { get => _timestamp; set => SetTrackedValue(ref _timestamp, value, false); }

		public double Xg { get; set; }
	}

	internal enum PlayByPlayEventType
	{
		Touch,
		Takeaway,
		Turnover,
		Pass,
		Reception,
		Shot,
		Save,
		Goal,
		OwnGoal,
		Hit,
		Block,
		PuckBattle,
		Faceoff,
		FaceoffOutcome,
		DZExit,
		OZEntry,
		PostHit,
		GameEnd
	}
	internal enum EventZone
	{
		Defensive,
		Neutral,
		Offensive
	}
}
