//-----------------------------------------------------------------------------
// Slayer preferences for the point rules that Slayer does not have.
//
// Slayer already has these settings, and the game mode (scripts/hooks.cs) only
// sets their values: "Points / Kill Player", "Kill Bot", "Suicide", "Die", and
// the "Bonus Kills" settings.
//
// Each object below adds one setting to the "Points" category of Slayer. The
// value is a field of the minigame (for example, %mini.idr_pointsAssistPlayer).
// The defaults are in the "Points" section of config.cs. The Slayer
// compatibility file for Gamemode_ZAPT adds its settings in the same way.
//
// If a setting already exists (this file ran again), Slayer replaces it.
//-----------------------------------------------------------------------------

new ScriptObject(Slayer_PrefSO : Slayer_DefaultPrefSO)
{
	category = "Points";
	title = "Kill Player Assist";
	defaultValue = $IDR::Points::AssistPlayer;
	variable = "%mini.idr_pointsAssistPlayer";
	type = "int";
	int_minValue = -999;
	int_maxValue = 999;
	guiTag = "advanced";
};

new ScriptObject(Slayer_PrefSO : Slayer_DefaultPrefSO)
{
	category = "Points";
	title = "Kill Bot Assist";
	defaultValue = $IDR::Points::AssistBot;
	variable = "%mini.idr_pointsAssistBot";
	type = "int";
	int_minValue = -999;
	int_maxValue = 999;
	guiTag = "advanced";
};

new ScriptObject(Slayer_PrefSO : Slayer_DefaultPrefSO)
{
	category = "Points";
	title = "Destroy Vehicle";
	defaultValue = $IDR::Points::Vehicle;
	variable = "%mini.idr_pointsVehicle";
	type = "int";
	int_minValue = -999;
	int_maxValue = 999;
	guiTag = "advanced";
};

new ScriptObject(Slayer_PrefSO : Slayer_DefaultPrefSO)
{
	category = "Points";
	title = "Segments Per Point";
	defaultValue = $IDR::Points::SegmentsPerPoint;
	variable = "%mini.idr_segmentsPerPoint";
	type = "int";
	int_minValue = 0;
	int_maxValue = 999;
	guiTag = "advanced";
};

new ScriptObject(Slayer_PrefSO : Slayer_DefaultPrefSO)
{
	category = "Points";
	title = "Kill Credit Seconds";
	defaultValue = $IDR::Points::CreditSeconds;
	variable = "%mini.idr_creditSeconds";
	type = "int";
	int_minValue = 0;
	int_maxValue = 999;
	guiTag = "advanced";
};
