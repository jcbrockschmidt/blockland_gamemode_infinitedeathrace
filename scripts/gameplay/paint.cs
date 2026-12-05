//-----------------------------------------------------------------------------
// IDRPaint: the paint can of the base game, for fun. The minigame setting
// "Enable Painting" (slayer.mgame.csv) turns it on. These rules apply to members
// of the gamemode minigame:
//   - In the spawn room, painting is disabled: the paint selector does not
//     open, and the paint key shows a message. Thus, nobody can paint the room
//     (the vehicle color panels read their brick colors).
//   - The FX cans are off. Their code in the base game does its own trust check,
//     which always fails for the public track bricks.
//   - On the track, paint works on bricks, vehicles, bots and players. The paint
//     on a racer goes away after a short time (base game).
//-----------------------------------------------------------------------------

// Returns true if %client is a member who is in the spawn room.
function IDRPaint::isBlocked(%client)
{
	return IDRMinigame::isMember(%client) && isObject(%client.player) && %client.player.inSpawnRoom;
}

// Tells the client of a member if painting is disabled. Call after each change
// of %player.inSpawnRoom. The standard client then keeps the paint selector
// closed, and its paint key sends only serverCmdActivateStuff.
function IDRPaint::update(%client)
{
	if (!IDRMinigame::isMember(%client))
		return;
	%client.idrPaintBlocked = IDRPaint::isBlocked(%client);
	commandToClient(%client, 'SetPaintingDisabled', %client.idrPaintBlocked || !%client.miniGame.enablePainting);
}

package IDRPaint
{
	function serverCmdUseSprayCan(%client, %index)
	{
		if (IDRPaint::isBlocked(%client))
			return;
		Parent::serverCmdUseSprayCan(%client, %index);
	}

	function serverCmdUseFXCan(%client, %index)
	{
		if (IDRMinigame::isMember(%client))
			return;
		Parent::serverCmdUseFXCan(%client, %index);
	}

	// The standard client sends this when the player presses the paint key while
	// painting is disabled.
	function serverCmdActivateStuff(%client)
	{
		if (IDRPaint::isBlocked(%client))
			commandToClient(%client, 'centerPrint', $IDR::Paint::DisabledMessage, $IDR::Paint::MessageSeconds);
		Parent::serverCmdActivateStuff(%client);
	}

	// The base game sends this to all members, also to those in the spawn room.
	function MiniGameSO::updateEnablePainting(%miniGame)
	{
		Parent::updateEnablePainting(%miniGame);
		%count = ClientGroup.getCount();
		for (%i = 0; %i < %count; %i++)
		{
			%client = ClientGroup.getObject(%i);
			if (%client.miniGame == %miniGame)
				IDRPaint::update(%client);
		}
	}

	// A player who left the minigame while in the spawn room can paint again.
	function GameConnection::createPlayer(%client, %spawnPoint)
	{
		Parent::createPlayer(%client, %spawnPoint);
		if (%client.idrPaintBlocked && !IDRMinigame::isMember(%client))
		{
			%client.idrPaintBlocked = false;
			%miniGame = %client.miniGame;
			commandToClient(%client, 'SetPaintingDisabled', isObject(%miniGame) && !%miniGame.enablePainting);
		}
	}

	// The base game refuses two targets that members must be able to paint:
	//   - Public bricks (the road, bot jeeps, walkers): players have no trust in
	//     BrickGroup_888888. The group is public domain during this call only,
	//     so players get no other rights on these bricks.
	//   - Vehicles with no spawnBrick (the jeeps of racers): they get the public
	//     owner brick during this call only.
	function paintProjectile::onCollision(%this, %obj, %col, %fade, %pos, %normal)
	{
		if (!IDRMinigame::isMember(%obj.client))
		{
			Parent::onCollision(%this, %obj, %col, %fade, %pos, %normal);
			return;
		}

		%wasPublic = BrickGroup_888888.isPublicDomain;
		BrickGroup_888888.isPublicDomain = true;
		%lend = (%col.getType() & $TypeMasks::VehicleObjectType) && !isObject(%col.spawnBrick);
		if (%lend)
			%col.spawnBrick = IDRVehicle::publicOwnerBrick();

		Parent::onCollision(%this, %obj, %col, %fade, %pos, %normal);

		if (%lend && isObject(%col))
			%col.spawnBrick = "";
		BrickGroup_888888.isPublicDomain = %wasPublic;
	}
};
activatePackage(IDRPaint);
