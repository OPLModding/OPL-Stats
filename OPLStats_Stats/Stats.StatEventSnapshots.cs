namespace OPLStats_Stats;

public partial class Stats
{
	private static GoalInfo CloneGoalInfo(GoalInfo source)
	{
		if (source == null)
		{
			return null;
		}
		return new GoalInfo
		{
			GoalId = source.GoalId,
			ShotId = source.ShotId,
			GoalEvent = ClonePlayByPlayEvent(source.GoalEvent),
			LinkedShot = ClonePlayByPlayEvent(source.LinkedShot),
			PlaySequence = source.PlaySequence,
			NativeConfirmed = source.NativeConfirmed,
			ConfirmationSource = source.ConfirmationSource,
			GameTime = source.GameTime,
			Period = source.Period,
			Team = source.Team ?? "",
			Scorer = source.Scorer ?? "",
			ScorerPosition = source.ScorerPosition ?? "",
			PrimaryAssist = source.PrimaryAssist,
			PrimaryAssistPosition = source.PrimaryAssistPosition ?? "",
			SecondaryAssist = source.SecondaryAssist,
			SecondaryAssistPosition = source.SecondaryAssistPosition ?? "",
			GWG = source.GWG
		};
	}

	private static PlayByPlayEvent ClonePlayByPlayEvent(PlayByPlayEvent source)
	{
		if (source == null)
		{
			return null;
		}
		return new PlayByPlayEvent
		{
			EventId = source.EventId,
			ShotId = source.ShotId,
			GoalId = source.GoalId,
			HasReleaseGeometry = source.HasReleaseGeometry,
			PlaySequence = source.PlaySequence,
			PuckNetworkId = source.PuckNetworkId,
			PossessionSequence = source.PossessionSequence,
			NativeSogCredited = source.NativeSogCredited,
			NativeAttemptCredited = source.NativeAttemptCredited,
			NativeCreditRole = source.NativeCreditRole,
			NativeAttemptRole = source.NativeAttemptRole,
			NativeHomePlateGoalie = source.NativeHomePlateGoalie,
			EventType = source.EventType,
			GameTime = source.GameTime,
			Period = source.Period,
			PlayerSteamId = source.PlayerSteamId ?? "",
			PlayerName = source.PlayerName ?? "",
			PlayerTeam = source.PlayerTeam,
			PlayerPosition = source.PlayerPosition ?? "",
			PlayerJersey = source.PlayerJersey,
			PlayerSpeed = source.PlayerSpeed,
			Zone = source.Zone,
			Position = source.Position,
			Velocity = source.Velocity,
			ForceMagnitude = source.ForceMagnitude,
			Outcome = source.Outcome ?? "",
			Flags = source.Flags ?? "",
			Team = source.Team ?? "",
			TeamInPossession = source.TeamInPossession ?? "",
			CurrentPlayInPossession = source.CurrentPlayInPossession ?? "",
			ScoreState = source.ScoreState ?? "",
			TeamForwardsSteamID = source.TeamForwardsSteamID ?? "",
			TeamDefencemenSteamID = source.TeamDefencemenSteamID ?? "",
			TeamGoalieSteamID = source.TeamGoalieSteamID ?? "",
			OpposingTeamForwardsSteamID = source.OpposingTeamForwardsSteamID ?? "",
			OpposingTeamDefencemenSteamID = source.OpposingTeamDefencemenSteamID ?? "",
			OpposingTeamGoalieSteamID = source.OpposingTeamGoalieSteamID ?? "",
			Timestamp = source.Timestamp,
			Xg = source.Xg
		};
	}

}
