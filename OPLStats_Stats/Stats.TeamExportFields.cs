using System;
using System.Collections.Generic;

namespace OPLStats_Stats;

public partial class Stats
{
    private static Dictionary<string, object> BuildTeamStatFields(BoxscoreTeamSnapshot redTeam, BoxscoreTeamSnapshot blueTeam)
        => new Dictionary<string, object>
        {
					{ "blueTeamSogs", blueTeam.ShotsOnGoal },
					{ "blueTeamSogsAg", redTeam.ShotsOnGoal },
					{ "blueTeamPasses", blueTeam.Passes },
					{ "blueTeamPassesAg", redTeam.Passes },
					{ "blueFaceoffsWon", blueTeam.FaceoffWins },
					{ "blueFaceoffsLost", Math.Max(0, blueTeam.FaceoffTotal - blueTeam.FaceoffWins) },
					{ "blueTakeaways", blueTeam.Takeaways },
					{ "blueTurnovers", blueTeam.Giveaways },
					{ "blueTeamBlocks", blueTeam.Blocks },
					{ "blueTeamBlocksAg", redTeam.Blocks },
					{ "blueDZExits", blueTeam.ZoneExits },
					{ "blueDZExitsAllowed", redTeam.ZoneExits },
					{ "blueOZEntries", blueTeam.ZoneEntries },
					{ "blueOZEntriesAllowed", redTeam.ZoneEntries },
					{ "blueTeamPossessionTime", blueTeam.PossessionTimeSeconds },
					{ "blueTeamPossessionTimeAg", redTeam.PossessionTimeSeconds },
					{ "redTeamSogs", redTeam.ShotsOnGoal },
					{ "redTeamSogsAg", blueTeam.ShotsOnGoal },
					{ "redTeamPasses", redTeam.Passes },
					{ "redTeamPassesAg", blueTeam.Passes },
					{ "redFaceoffsWon", redTeam.FaceoffWins },
					{ "redFaceoffsLost", Math.Max(0, redTeam.FaceoffTotal - redTeam.FaceoffWins) },
					{ "redTakeaways", redTeam.Takeaways },
					{ "redTurnovers", redTeam.Giveaways },
					{ "redTeamBlocks", redTeam.Blocks },
					{ "redTeamBlocksAg", blueTeam.Blocks },
					{ "redDZExits", redTeam.ZoneExits },
					{ "redDZExitsAllowed", blueTeam.ZoneExits },
					{ "redOZEntries", redTeam.ZoneEntries },
					{ "redOZEntriesAllowed", blueTeam.ZoneEntries },
					{ "redTeamPossessionTime", redTeam.PossessionTimeSeconds },
					{ "redTeamPossessionTimeAg", blueTeam.PossessionTimeSeconds },
        };
}
