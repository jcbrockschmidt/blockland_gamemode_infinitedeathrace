//-----------------------------------------------------------------------------
// Connects the add-on to the minigame, which Slayer runs.
//
// Slayer (Gamemode_Slayer) makes the minigame when the mission loads, from
// slayer.mgame.csv in the root folder of this add-on. That file selects the
// "Infinite Deathrace" game mode below. Slayer calls the methods of the game
// mode (Slayer_InfiniteDeathrace::*) for the events of the minigame. See
// doc/gamemode-callbacks.cs in Slayer.
//
// The minigame never ends: it has no point, time or life limit. Admins can
// reset it with /resetMiniGame (the "Reset Rights" setting). Each reset clears
// the old bricks and builds a new track.
//
// The track is made when the first player spawns, NOT when Slayer starts the
// minigame. In the direct experience of the user with Blockland, some engine
// and minigame state is not ready until a player is connected. A reset before
// that spawn (Slayer does one when it makes the minigame) builds nothing.
//
// The heavy work is IDRPipeline::resetAndRegenerate(), which can plant a large
// number of bricks synchronously. The code delays it by one tick with
// schedule(0, ...) and does not run it inline. Thus, it does not block the tick
// loop that runs at the time of the reset or spawn call.
//-----------------------------------------------------------------------------

// Global variables stay after a server stop and start in the same game process,
// and this file runs again at every server start. Without this reset, the first
// spawn on the second server would find $IDR::Initialized still true from the
// first server. The code would never build a road, and the player would stay on
// the bare ground (in the deadly water).
$IDR::Initialized = false;
$IDR::ResetPending = false;

// Returns the minigame that runs the game mode of this add-on, or 0. The game
// mode methods below set $IDR::MiniGame. isObject() is false for a minigame of
// an earlier server, because object ids are not used again.
function IDRMinigame()
{
	if (isObject($IDR::MiniGame))
		return $IDR::MiniGame;
	return 0;
}

// A plain wrapper (no namespace) for the scheduled calls below. Real uses in
// the reference material of this project confirm only that schedule() can call
// a plain global function by its name string. No test confirmed that it can
// also resolve a "Namespace::Function" name string, as the parser does for
// source code. This wrapper avoids the question.
//
// A reset also deletes every spawned vehicle and every bot, because they belong
// to the old track. After the new road exists, the reset puts every minigame
// member on that road in a new vehicle. While this call is still in the queue,
// $IDR::ResetPending prevents onPlayerSpawn (below) from making vehicles on the
// old road.
function IDRScheduledReset()
{
	echo("Infinite Deathrace: IDRScheduledReset firing, calling IDRPipeline::resetAndRegenerate()...");
	IDRVehicleSpawn::clearAll();
	IDRBots::clearAll();
	IDRPipeline::resetAndRegenerate();
	echo("Infinite Deathrace: IDRPipeline::resetAndRegenerate() returned. Main chain object:" SPC $IDR::Road::Main SPC "placedNodes:" SPC (isObject($IDR::Road::Main) ? $IDR::Road::Main.placedCount() : "N/A"));
	$IDR::ResetPending = false;
	IDRVehicleSpawn::placeAllMembers();
}

//-----------------------------------------------------------------------------
// The Slayer game mode
//-----------------------------------------------------------------------------

// Slayer keeps one template for each game mode. The "default_" fields are the
// start values of Slayer settings (the field name after "default_" is the
// minigame variable of the setting). All point values are in config/points.cs. All
// other settings of the minigame are in slayer.mgame.csv.
//
// The template stays when this file runs again on the same server, because the
// minigame refers to it. Only its values change then. They apply to the next
// minigame.
if (!isObject(IDR_GameModeTemplateSG))
{
	new ScriptGroup(IDR_GameModeTemplateSG)
	{
		class = "Slayer_GameModeTemplateSG";
		className = "Slayer_InfiniteDeathrace";
		uiName = "Infinite Deathrace";
		useTeams = false;
	};
}
IDR_GameModeTemplateSG.default_points_killPlayer = $IDR::Points::KillPlayer;
IDR_GameModeTemplateSG.default_points_killBot = $IDR::Points::KillBot;
IDR_GameModeTemplateSG.default_points_killSelf = $IDR::Points::Suicide;
IDR_GameModeTemplateSG.default_points_die = $IDR::Points::Death;
IDR_GameModeTemplateSG.default_bKills_enable = 1;
IDR_GameModeTemplateSG.default_bKills_kSpree = $IDR::Points::SpreeStart;
IDR_GameModeTemplateSG.default_bKills_pointsKillSpree = $IDR::Points::SpreeBonus;
IDR_GameModeTemplateSG.default_bKills_pointsMultiKill = $IDR::Points::MultiKillBonus;

function Slayer_InfiniteDeathrace::onGameModeStart(%this)
{
	if (isObject($IDR::MiniGame) && $IDR::MiniGame != %this.miniGame)
	{
		error("Infinite Deathrace: a second minigame uses this game mode. Only minigame" SPC $IDR::MiniGame SPC "gets the track.");
		return;
	}
	$IDR::MiniGame = %this.miniGame;
	echo("Infinite Deathrace: game mode started in minigame" SPC %this.miniGame);
}

function Slayer_InfiniteDeathrace::onGameModeEnd(%this)
{
	if ($IDR::MiniGame == %this.miniGame)
		$IDR::MiniGame = 0;
}

// Slayer calls this before the base game respawns the members. Thus, set
// $IDR::ResetPending here, so that onPlayerSpawn makes no vehicles on the old
// road.
function Slayer_InfiniteDeathrace::preMiniGameReset(%this, %client)
{
	if (%this.miniGame == IDRMinigame() && $IDR::Initialized)
		$IDR::ResetPending = true;
}

function Slayer_InfiniteDeathrace::onMiniGameReset(%this, %client)
{
	if (%this.miniGame != IDRMinigame() || !$IDR::Initialized)
		return;
	echo("Infinite Deathrace: minigame reset, scheduling IDRScheduledReset...");
	schedule(0, 0, "IDRScheduledReset");
}

// Runs once for each player spawn, respawns included. The very first spawn
// builds the track, and that step puts every player in a vehicle. Every later
// spawn puts the player directly in a vehicle on the track.
function Slayer_InfiniteDeathrace::onPlayerSpawn(%this, %client)
{
	if (%this.miniGame != IDRMinigame())
		return;
	IDRSegments::onTeleport(%client);

	if (!$IDR::Initialized)
	{
		$IDR::Initialized = true;
		$IDR::ResetPending = true;
		echo("Infinite Deathrace: first player spawned, building the track...");
		schedule(0, 0, "IDRScheduledReset");
		return;
	}
	if ($IDR::ResetPending)
		return;  // IDRScheduledReset places all players after the new road exists
	if (isObject(%client.player) && IDRVehicleSpawn::isTrackReady())
		IDRVehicleSpawn::spawnClient(%client);
}

package IDRHooks
{
	// Hides the animated "ghosting" icon (the client control HUD_Ghosting)
	// after a player joins. The server calls this function to tell one client
	// to show the icon (%val = 1) or to hide it (%val = 0).
	//
	// The code blocks nothing until the first %val = 0 for this client. That
	// message ends the icon of the join sequence, and it also sets the
	// "initial ghost finished" flag on the client. After that message, the code
	// drops every %val = 1.
	function GameConnection::setLoadingIndicator(%this, %val)
	{
		if (%val && %this.idrJoinGhostDone)
			return;
		if (!%val)
			%this.idrJoinGhostDone = true;

		Parent::setLoadingIndicator(%this, %val);
	}
};
activatePackage(IDRHooks);
