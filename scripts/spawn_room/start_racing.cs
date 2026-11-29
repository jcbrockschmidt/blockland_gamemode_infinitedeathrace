//-----------------------------------------------------------------------------
// The Start Racing output event: puts the player on the track in a jeep.
//
// Use it on a brick in the spawn room: OnActivate -> Client -> StartRacing.
// The event has no check for the spawn room, because only bricks in the room
// have it (user decision, 2026-11-28).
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
		return;
	}
	%client.idrStartRacingTime = getSimTime();
}
