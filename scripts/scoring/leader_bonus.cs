//-----------------------------------------------------------------------------
// IDRLeaderBonus: the player in 1st place gets more points.
//
// When 2 or more players are online, each gain of points of a member in 1st place
// (see gameplay/placement.cs) is multiplied by "1st Place Points Multiplier" and
// rounded. The default is in config/points.cs. A value of 1 or less turns this
// off.
//
// All gains go through GameConnection::incScore, also those that the base game
// and Slayer give (player kills, killing sprees). Penalties do not change.
//
// Players with the same distance can share 1st place. Then each of them gets the
// bonus. A player who is dead or in the spawn room has no placement and gets no
// bonus.
//-----------------------------------------------------------------------------

// Returns true if 2 or more real players are on the server.
function IDRLeaderBonus::hasOtherPlayer()
{
	%players = 0;
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		if (!ClientGroup.getObject(%i).isAIControlled())
			%players++;
	}
	return %players >= 2;
}

// Returns the multiplier that applies to the gains of %client now, or 1. The HUD
// also reads it.
function IDRLeaderBonus::multiplier(%client)
{
	if (!IDRMinigame::isMember(%client) || %client.idrPlace !$= "1")
		return 1;
	%multiplier = IDRMinigame().idr_leaderMultiplier;
	if (%multiplier <= 1 || !IDRLeaderBonus::hasOtherPlayer())
		return 1;
	return %multiplier;
}

// Returns the points that %client gets for a gain of %points.
function IDRLeaderBonus::apply(%client, %points)
{
	if (%points <= 0)
		return %points;
	return mFloor(%points * IDRLeaderBonus::multiplier(%client) + 0.5);
}

package IDRLeaderBonus
{
	function GameConnection::incScore(%client, %points)
	{
		Parent::incScore(%client, IDRLeaderBonus::apply(%client, %points));
	}
};
activatePackage(IDRLeaderBonus);
