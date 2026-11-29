//-----------------------------------------------------------------------------
// The Start Racing output event: puts the player on the track in a jeep.
//
// The portal of the spawn room uses it: onPlayerTouch -> Client -> StartRacing.
// The event has no check for the spawn room, because only bricks in the room
// have it (user decision, 2026-11-28).
//
// While a player touches the portal, the game calls the event about 4 times each
// second. Thus, the cooldown starts at each attempt, also at a refused one.
//
// The base game ignores all brick touches of a player for
// $Game::OnTouchImmuneTime (2000 ms) after a spawn. The package at the end of
// this file turns that time off for players in the spawn room, so that the portal
// works at once.
//-----------------------------------------------------------------------------

// The last argument: the engine adds the client that caused the event.
registerOutputEvent("GameConnection", "StartRacing", "", 1);

// Returns "" if %client can start racing now, else the reason.
function IDRStartRacing::refusal(%client)
{
	if (!IDRVehicleSpawn::isMember(%client))
		return "Join the minigame to race.";
	if (!isObject(%client.player) || %client.player.getState() $= "Dead")
		return "You must be alive to race.";
	if ($IDR::ResetPending || !IDRVehicleSpawn::isTrackReady())
		return "The track is not ready. Try again.";
	return "";
}

function GameConnection::StartRacing(%client)
{
	// A second activation directly after the first does nothing.
	if (%client.idrStartRacingTime !$= "" && getSimTime() - %client.idrStartRacingTime < $IDR::StartRacing::CooldownMS)
		return;
	%client.idrStartRacingTime = getSimTime();

	%reason = IDRStartRacing::refusal(%client);
	if (%reason $= "")
	{
		// Stage 4.4: save the loadout of the player here.
		if (!isObject(IDRVehicleSpawn::spawnClient(%client)))
			%reason = "There is no clear road now. Try again.";
	}
	if (%reason !$= "")
	{
		echo("Infinite Deathrace: Start Racing refused for" SPC %client.getPlayerName() @ ":" SPC %reason);
		commandToClient(%client, 'centerPrint', "\c6" @ %reason, 3);
	}
}

package IDRStartRacing
{
	// The base function reads the global on each call. Change it only for this
	// call, so that touches on the track keep the time of the base game.
	function fxDTSBrickData::onPlayerTouch(%data, %obj, %player)
	{
		if (!%player.inSpawnRoom)
		{
			Parent::onPlayerTouch(%data, %obj, %player);
			return;
		}
		%immuneTime = $Game::OnTouchImmuneTime;
		$Game::OnTouchImmuneTime = 0;
		Parent::onPlayerTouch(%data, %obj, %player);
		$Game::OnTouchImmuneTime = %immuneTime;
	}
};
activatePackage(IDRStartRacing);
