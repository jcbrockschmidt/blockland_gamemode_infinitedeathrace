//-----------------------------------------------------------------------------
// IDRMinigame: the minigame that runs the game mode of this add-on.
//
// The game mode methods in hooks.cs set $IDR::MiniGame. Slayer runs the
// minigame (see hooks.cs).
//-----------------------------------------------------------------------------

// Returns the minigame that runs the game mode of this add-on, or 0. isObject()
// is false for a minigame of an earlier server, because object ids are not used
// again.
function IDRMinigame()
{
	if (isObject($IDR::MiniGame))
		return $IDR::MiniGame;
	return 0;
}

// Returns true if %client is in the gamemode minigame.
function IDRMinigame::isMember(%client)
{
	%mg = IDRMinigame();
	return isObject(%mg) && %client.miniGame == %mg;
}

// Returns true if the gamemode minigame has a member.
function IDRMinigame::hasMembers()
{
	%mg = IDRMinigame();
	return isObject(%mg) && %mg.numMembers > 0;
}
