//-----------------------------------------------------------------------------
// Starts the pipeline when the first player connects and spawns, NOT at the raw
// mission load. In the direct experience of the user with Blockland, some
// engine and minigame state is not ready until a player is connected. Thus,
// this add-on waits for that moment, and then starts the gamemode reset.
//
// GameConnection::spawnPlayer(%this) runs once for each player spawn, respawns
// included. A guard lets only the very first spawn start the reset. Later
// spawns only put the player in a vehicle (see the hook below). On that first
// spawn, the code calls $DefaultMiniGame.reset() itself. It does not expect
// the engine to make this call at boot. Tests showed that the engine does NOT
// do this for a local server that has no players yet. The call then runs the
// packaged MinigameSO::reset() hook below.
//
// That hook has NO CONDITION: it acts every time that it runs. Real gamemodes
// do the same. For example, MinigameSO::reset in Gamemode_Crumbling_Arena
// always clears its arena and builds it again. Thus, a "reset of the gamemode"
// always clears every old brick first, not only on the first run. This applies
// to /dreset and to any future reset() call from an admin or the engine.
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
// A reset also deletes every spawned vehicle, because the vehicles belong to
// the minigame round. After the new road exists, the reset puts every minigame
// member on that road in a new vehicle. While this call is still in the queue,
// $IDR::ResetPending prevents GameConnection::spawnPlayer (below) from making
// vehicles on the old road.
function IDRScheduledReset()
{
	echo("Infinite Deathrace: IDRScheduledReset firing, calling IDRPipeline::resetAndRegenerate()...");
	IDRVehicleSpawn::clearAll();
	IDRPipeline::resetAndRegenerate();
	echo("Infinite Deathrace: IDRPipeline::resetAndRegenerate() returned. Main chain object:" SPC $IDR::Road::Main SPC "placedNodes:" SPC (isObject($IDR::Road::Main) ? $IDR::Road::Main.placedCount() : "N/A"));
	$IDR::ResetPending = false;
	IDRVehicleSpawn::placeAllMembers();
}

package IDRHooks
{
	// This hook acts every time that it runs. This follows the convention of
	// real gamemodes (for example, MinigameSO::reset in
	// Gamemode_Crumbling_Arena clears and builds its arena again every time,
	// with no first-run guard). It also meets the requirement "resetting the
	// gamemode should clear all the old bricks first, regardless."
	// $IDR::Initialized still guards the FIRST trigger below
	// (GameConnection::spawnPlayer). Thus, a normal respawn never causes a
	// reset. Only a real reset() call causes it: the call from this add-on on
	// the first spawn, or a later call from an admin.
	function MinigameSO::reset(%a, %b, %c, %d, %e, %f, %g)
	{
		echo("Infinite Deathrace: MinigameSO::reset fired, scheduling IDRScheduledReset...");
		$IDR::ResetPending = true;
		schedule(0, 0, "IDRScheduledReset");

		Parent::reset(%a, %b, %c, %d, %e, %f, %g);
	}

	// Runs once for each player spawn, respawns included. The very first spawn
	// calls $DefaultMiniGame.reset(). A guard is necessary: without it, every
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

		echo("Infinite Deathrace: first player spawned, triggering $DefaultMiniGame.reset()...");
		$DefaultMiniGame.reset();
	}
};
activatePackage(IDRHooks);
