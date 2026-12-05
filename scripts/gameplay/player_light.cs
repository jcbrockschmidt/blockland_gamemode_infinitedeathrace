//-----------------------------------------------------------------------------
// Player light: slayer.mgame.csv turns off player lights ("Enable Lights").
// Slayer then answers /light with the chat message "Lights are disabled in
// this minigame." This file removes that message: it drops the command before
// Slayer gets it.
//
// In all other cases, the command goes to Slayer as before. Thus, the Slayer
// setting still decides if lights are on, and the light key of a spectator
// still changes the spectate mode.
//-----------------------------------------------------------------------------

package IDRPlayerLight
{
	function serverCmdLight(%client)
	{
		if (IDRMinigame::isMember(%client) && !%client.isSpectator
			&& !IDRMinigame().enablePlayerLights)
			return;
		Parent::serverCmdLight(%client);
	}
};
activatePackage(IDRPlayerLight);
