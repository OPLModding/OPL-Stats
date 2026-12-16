namespace OPLStats_Stats;

public partial class Stats
{
    // Version 2 fixes the historical Red/Blue inversion. ScoreState retains
    // its existing numeric convention (opponent first; neutral events Blue-Red)
    // so model features and final-score readers keep the same inputs.
    private const int ExportSchemaVersion = 2;

    private static string StatTeamLabel(PlayerTeam team) => team == PlayerTeam.Red ? "Red" :
        team == PlayerTeam.Blue ? "Blue" : "";
}
