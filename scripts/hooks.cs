//-----------------------------------------------------------------------------
// Starts the pipeline when the first player connects and spawns, NOT at the raw
// mission load. In the direct experience of the user with Blockland, some
// engine and minigame state is not ready until a player is connected. Thus,
// this add-on waits for that moment, and then starts the gamemode reset.
//
// GameConnection::spawnPlayer(%this) runs once for each player spawn, respawns
// included. A guard lets only the very first spawn start the reset. Later
// spawns only put the player in a vehicle (see the hook below). On that first
// spawn, the code calls $DefaultMiniGame.reset(0) itself. It does not expect
// the engine to make this call at boot. Tests showed that the engine does NOT
// do this for a local server that has no players yet. The call then runs the
// packaged MinigameSO::reset() hook below.
//
// Each reset of the default minigame clears every old brick and builds a new
// track, not only the first reset. The base game rejects some calls: a call
// with no argument, a call from a client that is not a member, and a call less
// than 5 seconds after the last reset. A rejected call does not change the
// track. A reset of a different minigame also does not change the track.
//
// The base game permits only the owner of a minigame to use /resetMiniGame.
// The default minigame has no owner. Thus, this file also lets an admin reset
// it with that command.
//
// The heavy work is IDRPipeline::resetAndRegenerate(), which can plant a large
// number of bricks synchronously. The code delays it by one tick with
// schedule(0, ...) and does not run it inline. Thus, it does not block the tick
// loop that runs at the time of the reset() call.
//-----------------------------------------------------------------------------

// Global variables stay after a server stop and start in the same game process,
// and this file runs again at every server start. Without this reset, the first
// spawn on the second server would find $IDR::Initialized still true from the
// first server. The code would never build a road, and the player would stay on
// the bare ground (in the deadly water).
$IDR::Initialized = false;
$IDR::ResetPending = false;

// A plain wrapper (no namespace) for the scheduled call below. Real uses in the
// reference material of this project confirm only that schedule() can call a
// plain global function by its name string. No test confirmed that it can also
// resolve a "Namespace::Function" name string, as the parser does for source
// code. This wrapper avoids the question.
//
// A reset also deletes every spawned vehicle and every bot, because they belong
// to the minigame round. After the new road exists, the reset puts every minigame
// member on that road in a new vehicle. While this call is still in the queue,
// $IDR::ResetPending prevents GameConnection::spawnPlayer (below) from making
// vehicles on the old road.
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

package IDRHooks
{
	// Builds a new track each time the base game accepts a reset of the default
	// minigame. The base game sets lastResetTime only for an accepted reset.
	// Parent::reset respawns every member. Thus, $IDR::ResetPending must be
	// true before that call, so that spawnPlayer (below) makes no vehicles on
	// the old road.
	function MinigameSO::reset(%this, %client)
	{
		if (%this != $DefaultMiniGame)
		{
			Parent::reset(%this, %client);
			return;
		}

		%lastResetTime = %this.lastResetTime;
		%wasPending = $IDR::ResetPending;
		$IDR::ResetPending = true;

		Parent::reset(%this, %client);

		if (%this.lastResetTime $= %lastResetTime)
		{
			$IDR::ResetPending = %wasPending;
			return;
		}

		echo("Infinite Deathrace: default minigame reset, scheduling IDRScheduledReset...");
		schedule(0, 0, "IDRScheduledReset");
	}

	// /resetMiniGame. The default minigame has no owner, so the base game
	// ignores this command for it. An admin can reset it here.
	function serverCmdResetMiniGame(%client)
	{
		if (isObject($DefaultMiniGame) && %client.miniGame == $DefaultMiniGame)
		{
			if (%client.isAdmin)
				$DefaultMiniGame.reset(%client);
			return;
		}
		Parent::serverCmdResetMiniGame(%client);
	}

	// Runs once for each player spawn, respawns included. The very first spawn
	// calls $DefaultMiniGame.reset(0). A guard is necessary: without it, every
	// respawn would delete and regenerate the whole track. That reset then puts
	// every player in a vehicle. Every later spawn puts the player directly in
	// a vehicle on the track. spawnClient ignores players who are not in the
	// default minigame.
	function GameConnection::spawnPlayer(%this)
	{
		Parent::spawnPlayer(%this);

		if ($IDR::Initialized)
		{
			if ($IDR::ResetPending)
				return;  // IDRScheduledReset places all players after the new road exists
			if (isObject(%this.player) && IDRVehicleSpawn::isTrackReady())
				IDRVehicleSpawn::spawnClient(%this);
			return;
		}
		$IDR::Initialized = true;

		if (!isObject($DefaultMiniGame))
		{
			error("Infinite Deathrace: first player spawned but $DefaultMiniGame doesn't exist -- can't trigger reset(). Check $MiniGame::Enabled in gamemode.txt.");
			return;
		}

		echo("Infinite Deathrace: first player spawned, triggering $DefaultMiniGame.reset(0)...");
		$DefaultMiniGame.reset(0);  // the base game ignores a reset with no argument
	}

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
