//-----------------------------------------------------------------------------
// Slayer preferences for the point rules that Slayer does not have.
//
// Slayer already has these settings, and the game mode (scripts/hooks.cs) only
// sets their values: "Points / Kill Player", "Kill Bot", "Suicide", "Die", and
// the "Bonus Kills" settings.
//
// Each IDRScorePrefs_add call below adds one setting to the "Points" category of
// Slayer. The value is a field of the minigame (for example,
// %mini.idr_pointsAssistPlayer). The defaults are in config/points.cs. The
// Slayer compatibility file for Gamemode_ZAPT adds its settings in the same way.
//
// If a setting already exists (this file ran again), Slayer replaces it.
//-----------------------------------------------------------------------------

// Adds one integer setting to the "Points" category of Slayer. %field is the
// field of the minigame that holds the value.
function IDRScorePrefs_add(%title, %defaultValue, %field, %minValue, %maxValue)
{
	new ScriptObject(Slayer_PrefSO : Slayer_DefaultPrefSO)
	{
		category = "Points";
		title = %title;
		defaultValue = %defaultValue;
		variable = "%mini." @ %field;
		type = "int";
		int_minValue = %minValue;
		int_maxValue = %maxValue;
		guiTag = "advanced";
	};
}

IDRScorePrefs_add("Kill Player Assist", $IDR::Points::AssistPlayer, "idr_pointsAssistPlayer", -999, 999);
IDRScorePrefs_add("Kill Bot Assist", $IDR::Points::AssistBot, "idr_pointsAssistBot", -999, 999);
IDRScorePrefs_add("Destroy Vehicle", $IDR::Points::Vehicle, "idr_pointsVehicle", -999, 999);
IDRScorePrefs_add("Segments Per Point", $IDR::Points::SegmentsPerPoint, "idr_segmentsPerPoint", 0, 999);
IDRScorePrefs_add("Kill Credit Seconds", $IDR::Points::CreditSeconds, "idr_creditSeconds", 0, 999);
