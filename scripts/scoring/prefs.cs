//-----------------------------------------------------------------------------
// Slayer preferences for the point rules that Slayer does not have.
//
// Slayer already has these settings, and the game mode (scripts/hooks.cs) only
// sets their values: "Points / Kill Player", "Suicide", "Die", and
// the "Bonus Kills" settings.
//
// Each IDRScorePrefs_add... call below adds settings to the "Points" category of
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

// Adds one slider setting, for a value with decimals. %field is as above.
function IDRScorePrefs_addSlider(%title, %defaultValue, %field, %minValue, %maxValue)
{
	new ScriptObject(Slayer_PrefSO : Slayer_DefaultPrefSO)
	{
		category = "Points";
		title = %title;
		defaultValue = %defaultValue;
		variable = "%mini." @ %field;
		type = "slide";
		slide_minValue = %minValue;
		slide_maxValue = %maxValue;
		slide_numTicks = %maxValue - %minValue - 1;
		slide_snapToTicks = false;
		guiTag = "advanced";
	};
}

// Adds the point settings of the bot type %type (the .idrBotType of its bots).
// The minigame fields are idr_pointsKillBot<Type>, idr_pointsAssistBot<Type> and
// idr_spreeBot<Type>.
function IDRScorePrefs_addBotType(%type, %kill, %assist, %spree)
{
	IDRScorePrefs_add("Kill " @ %type @ " Bot", %kill, "idr_pointsKillBot" @ %type, -999, 999);
	IDRScorePrefs_add("Kill " @ %type @ " Bot Assist", %assist, "idr_pointsAssistBot" @ %type, -999, 999);
	IDRScorePrefs_add(%type @ " Bot Counts for Sprees", %spree, "idr_spreeBot" @ %type, 0, 1);
}

IDRScorePrefs_addBotType("Driver", $IDR::Points::Bot::Driver::Kill, $IDR::Points::Bot::Driver::Assist, $IDR::Points::Bot::Driver::Spree);
IDRScorePrefs_addBotType("Gunner", $IDR::Points::Bot::Gunner::Kill, $IDR::Points::Bot::Gunner::Assist, $IDR::Points::Bot::Gunner::Spree);
IDRScorePrefs_addBotType("Walker", $IDR::Points::Bot::Walker::Kill, $IDR::Points::Bot::Walker::Assist, $IDR::Points::Bot::Walker::Spree);
IDRScorePrefs_add("Kill Player Assist", $IDR::Points::AssistPlayer, "idr_pointsAssistPlayer", -999, 999);
IDRScorePrefs_add("Destroy Vehicle", $IDR::Points::Vehicle, "idr_pointsVehicle", -999, 999);
IDRScorePrefs_add("Track Progress Reward", $IDR::Points::TrackReward, "idr_pointsTrackReward", 0, 999);
IDRScorePrefs_add("Segments Per Track Reward", $IDR::Points::SegmentsPerReward, "idr_segmentsPerReward", 0, 999);
IDRScorePrefs_add("Kill Credit Seconds", $IDR::Points::CreditSeconds, "idr_creditSeconds", 0, 999);
IDRScorePrefs_addSlider("1st Place Points Multiplier", $IDR::Points::LeaderMultiplier, "idr_leaderMultiplier", 1, 5);
