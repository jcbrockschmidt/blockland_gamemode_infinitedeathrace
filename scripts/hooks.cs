//-----------------------------------------------------------------------------
// Triggers the pipeline via the first player actually connecting/spawning --
// NOT at raw mission load. Per direct user experience with Blockland: some
// engine/minigame state genuinely isn't ready until a player has connected,
// so rather than fight that, this add-on waits for it and explicitly
// triggers the gamemode reset from there.
//
// GameConnection::spawnPlayer(%this) fires once per player spawn (including
// respawns) -- guarded so only the very first one actually does anything.
// On that first spawn, this explicitly calls $DefaultMiniGame.reset()
// itself (rather than hoping the engine calls it automatically at boot,
// which testing showed it does NOT do for a locally-hosted server with no
// players yet) -- which in turn fires the packaged MinigameSO::reset() hook
// below. That hook is UNCONDITIONAL every time it fires (matching real
// gamemodes, e.g. Gamemode_Crumbling_Arena's MinigameSO::reset
// unconditionally clearing and rebuilding its arena every time) -- so
// "resetting the gamemode" (ours via /dreset, or any future admin/engine
// trigger of reset()) always clears every old brick first, not just on the
// very first run.
//
// The actual heavy work (IDRPipeline::resetAndRegenerate(), which can plant
// a large number of bricks synchronously) is still deferred one tick via
// schedule(0, ...) rather than run inline, so it doesn't block whatever
// tick loop is running when reset() is called.
//-----------------------------------------------------------------------------

// Global variables survive a server stop/start in the same game process, and
// this file runs again on every server start. Without this reset, the second
// server's first spawn would see $IDR::Initialized still true from the first
// server, never build a road, and leave the player on the bare ground (in the
// deadly water).
$IDR::Initialized = false;
$IDR::ResetPending = false;

// Plain (non-namespaced) wrapper for the scheduled call below -- schedule()
// is only confirmed, in real usage found across this project's reference
// material, to dispatch plain global function names by string. Whether its
// string dispatch also resolves a "Namespace::Function" name the way the
// parser does for literal source code was never confirmed, so this
// sidesteps the question entirely.
//
// A reset also deletes every spawned vehicle (they belong to the minigame
// round) and, once the new road exists, puts every minigame member back on
// it in a new vehicle. $IDR::ResetPending stops GameConnection::spawnPlayer
// below from making vehicles on the old road while this is still queued.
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
	// Unconditional every time it fires -- matches real gamemode convention
	// (e.g. Gamemode_Crumbling_Arena's MinigameSO::reset unconditionally
	// clears and rebuilds its arena every time, no first-run-only guard) and
	// satisfies "resetting the gamemode should clear all the old bricks
	// first, regardless." $IDR::Initialized still guards the FIRST trigger
	// below (GameConnection::spawnPlayer), so a normal player respawn never
	// causes this; only an actual reset() call (ours, on first spawn, or an
	// admin's later) does.
	function MinigameSO::reset(%a, %b, %c, %d, %e, %f, %g)
	{
		echo("Infinite Deathrace: MinigameSO::reset fired, scheduling IDRScheduledReset...");
		$IDR::ResetPending = true;
		schedule(0, 0, "IDRScheduledReset");

		Parent::reset(%a, %b, %c, %d, %e, %f, %g);
	}

	// Fires once per player spawn (including respawns). The very first
	// spawn ever triggers $DefaultMiniGame.reset() (guarded -- without the
	// guard every respawn would wipe and regenerate the whole track); that
	// reset then places everyone in a vehicle. Every later spawn puts the
	// player in a vehicle on the track directly. spawnClient ignores players
	// outside the default minigame.
	function GameConnection::spawnPlayer(%this)
	{
		Parent::spawnPlayer(%this);

		if ($IDR::Initialized)
		{
			if ($IDR::ResetPending)
				return;  // IDRScheduledReset places everyone once the new road exists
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
