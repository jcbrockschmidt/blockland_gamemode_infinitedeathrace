//-----------------------------------------------------------------------------
// Hazards: rules for deadly water and suicide. Adapted from the server.cs of
// GameMode_SpeedKart (VehicleData/Armor::onEnterLiquid, serverCmdSuicide).
//
// The water is the environment water that gamemode.txt sets. ANY liquid is
// deadly, for every liquid type (plain water is type 0, lava is type 8). Thus,
// gamemode.txt can change the look of the water without a change to this file:
//   - A vehicle that touches the liquid explodes immediately, and its riders
//     die.
//   - A player who touches the liquid dies immediately.
//   - An item that touches the liquid is deleted (ammo piles also). An item of
//     an item brick stays, because the brick owns it.
// Exception: the liquid does not kill a player who is not in the default
// minigame. A vehicle does not explode if it carries such a player and no
// member. An empty vehicle always explodes. If a vehicle carries members and
// non-members, it explodes and only the members die.
// The handlers of the base game still run first (for lava, a slow lavaDamage).
// This file kills before that damage becomes important. A non-member gets only
// the damage of the base game. Thus, lava can still kill a non-member slowly.
//
// Suicide (/suicide, or the suicide key):
//   - The DRIVER of a vehicle that works: the code destroys the vehicle
//     instead. The damage state becomes "Disabled": an initial explosion
//     occurs, the vehicle burns for the burnTime of the datablock, and then it
//     does its final explosion. The player stays alive.
//   - The driver of a destroyed vehicle, a passenger, or a player who is not in
//     a vehicle: a normal suicide.
//-----------------------------------------------------------------------------

// Returns true if the liquid must not kill %player: the player has a client
// that is not in the gamemode minigame. A body with no client (a bot) is not
// safe.
// Do not use getMiniGameFromObject() here. If an object has no minigame, that
// function can still return a minigame.
function IDRHazards::isSafe(%player)
{
	return isObject(%player.client) && !IDRMinigame::isMember(%player.client);
}

// Returns true if %vehicle carries at least one safe player and no member of
// the gamemode minigame.
function IDRHazards::isVehicleSafe(%vehicle)
{
	%safe = false;
	for (%i = 0; %i < %vehicle.getMountedObjectCount(); %i++)
	{
		%client = %vehicle.getMountedObject(%i).client;
		if (!isObject(%client))
			continue;
		if (IDRMinigame::isMember(%client))
			return false;
		%safe = true;
	}
	return %safe;
}

// Kills a player immediately, also through spawn protection (as in SpeedKart).
function IDRHazards::killPlayer(%player)
{
	if (!isObject(%player) || %player.getState() $= "Dead")
		return;
	%player.hasShotOnce = true;
	%player.invulnerable = false;
	%player.damage(%player, %player.getPosition(), 10000, $DamageType::Default);
}

// Explodes a vehicle immediately and kills all of its riders that are not safe
// and not bots.
// The final explosion deletes the vehicle.
function IDRHazards::explodeVehicle(%vehicle)
{
	// finalExplosion() unmounts every rider and deletes the vehicle. Thus,
	// collect the riders first.
	%riders = IDRVehicle::riders(%vehicle);
	%count = getWordCount(%riders);

	echo("Infinite Death Race: vehicle" SPC %vehicle SPC "touched liquid -- exploding, riders=" @ %count);
	%vehicle.damage(%vehicle, %vehicle.getPosition(), 10000, $DamageType::Default);
	%vehicle.finalExplosion();

	for (%i = 0; %i < %count; %i++)
	{
		%rider = getWord(%riders, %i);
		// A bot does not die with its jeep (bots.cs). Water still kills the bot
		// if the bot itself gets into it.
		if (isObject(%rider) && !%rider.isIDRBot && !IDRHazards::isSafe(%rider))
			IDRHazards::killPlayer(%rider);
	}
}

package IDRHazards
{
	function VehicleData::onEnterLiquid(%data, %obj, %coverage, %type)
	{
		Parent::onEnterLiquid(%data, %obj, %coverage, %type);
		if (isObject(%obj) && !IDRHazards::isVehicleSafe(%obj))
			IDRHazards::explodeVehicle(%obj);
	}

	function Armor::onEnterLiquid(%data, %obj, %coverage, %type)
	{
		Parent::onEnterLiquid(%data, %obj, %coverage, %type);
		if (isObject(%obj) && !IDRHazards::isSafe(%obj))
			IDRHazards::killPlayer(%obj);
	}

	// The base game has no ItemData::onEnterLiquid, so there is no parent call.
	// The delete waits one tick: the engine still uses the item after this call.
	function ItemData::onEnterLiquid(%data, %obj, %coverage, %type)
	{
		if (!isObject(%obj) || isObject(%obj.spawnBrick))
			return;
		%obj.canPickup = false;
		%obj.schedule(0, delete);
	}

	function serverCmdSuicide(%client)
	{
		%player = %client.player;
		if (isObject(%player))
		{
			%vehicle = %player.getObjectMount();
			if (isObject(%vehicle)
				&& (%vehicle.getType() & $TypeMasks::VehicleObjectType)
				&& %vehicle.getMountNodeObject(0) == %player
				&& %vehicle.getDamageState() $= "Enabled")
			{
				// The source is the player, so the vehicle records this client
				// as lastDamageClient. The type is $DamageType::Default, as in
				// SpeedKart: a $Damage::VehicleDamageScale for a specific type
				// could decrease the damage of other types.
				echo("Infinite Death Race: /suicide by" SPC %client.getPlayerName() SPC "in vehicle" SPC %vehicle SPC "-- destroying the vehicle instead");
				%vehicle.damage(%player, %vehicle.getPosition(), 10000, $DamageType::Default);
				return;
			}
		}
		Parent::serverCmdSuicide(%client);
	}
};
activatePackage(IDRHazards);
