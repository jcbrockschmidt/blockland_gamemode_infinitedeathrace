//-----------------------------------------------------------------------------
// IDRGhostIcon: the animated "ghosting" icon (the client control HUD_Ghosting).
//
// In the spawn room, the icon works as in the base game. It stays so after Start
// Racing, while the player waits for ghosting. It is off from the spawn onto the
// track until the next respawn (user decision, 2026-11-28). The road always
// generates, so the icon would show all the time on the track.
//
// The server calls GameConnection::setLoadingIndicator to tell one client to
// show the icon (%val = 1) or to hide it (%val = 0). The package keeps the last
// value in %client.idrGhostIcon, also when it does not send it.
//
// %client.idrOnTrack is true from IDRVehicleSpawn::spawnClient until the next
// new player body.
//-----------------------------------------------------------------------------

function IDRGhostIcon::isHidden(%client)
{
	return %client.idrOnTrack && IDRVehicleSpawn::isMember(%client);
}

function IDRGhostIcon::setOnTrack(%client, %onTrack)
{
	%client.idrOnTrack = %onTrack;
	// The same message as GameConnection::setLoadingIndicator of the base game.
	// A direct call, so that the recorded value does not change.
	if (IDRGhostIcon::isHidden(%client))
		commandToClient(%client, 'setLoadingIndicator', 0);
	else if (%client.idrGhostIcon !$= "")
		commandToClient(%client, 'setLoadingIndicator', %client.idrGhostIcon);
}

package IDRGhostIcon
{
	function GameConnection::setLoadingIndicator(%this, %val)
	{
		%this.idrGhostIcon = %val;
		// A "hide" message always goes to the client. It also sets the "initial
		// ghost finished" flag there.
		if (%val && IDRGhostIcon::isHidden(%this))
			return;
		Parent::setLoadingIndicator(%this, %val);
	}

	// Every respawn, and also the spawn after a player leaves the minigame.
	function GameConnection::createPlayer(%this, %spawnPoint)
	{
		Parent::createPlayer(%this, %spawnPoint);
		if (%this.idrOnTrack)
			IDRGhostIcon::setOnTrack(%this, false);
	}
};
activatePackage(IDRGhostIcon);
