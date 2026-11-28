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
// The handlers of the base game still run first (for lava, a slow lavaDamage).
// This file kills before that damage becomes important.
//
// Suicide (/suicide, or the suicide key):
//   - The DRIVER of a vehicle that works: the code destroys the vehicle
//     instead. The damage state becomes "Disabled": an initial explosion
//     occurs, the vehicle burns for the burnTime of the datablock, and then it
//     does its final explosion. The player stays alive.
//   - The driver of a destroyed vehicle, a passenger, or a player who is not in
//     a vehicle: a normal suicide.
//-----------------------------------------------------------------------------

// Kills a player immediately, also through spawn protection (as in SpeedKart).
function IDRHazards::killPlayer(%player)
{
	if (!isObject(%player) || %player.getState() $= "Dead")
		return;
	%player.hasShotOnce = true;
	%player.invulnerable = false;
	%player.damage(%player, %player.getPosition(), 10000, $DamageType::Default);
}

// Explodes a vehicle immediately and kills all of its riders. The final
// explosion deletes the vehicle.
function IDRHazards::explodeVehicle(%vehicle)
{
	// finalExplosion() unmounts every rider and deletes the vehicle. Thus,
	// collect the riders first.
	%riders = 0;
	for (%i = 0; %i < %vehicle.getMountedObjectCount(); %i++)
	{
		%obj = %vehicle.getMountedObject(%i);
		if (%obj.getType() & $TypeMasks::PlayerObjectType)
		{
			%rider[%riders] = %obj;
			%riders++;
		}
	}

	echo("Infinite Deathrace: vehicle" SPC %vehicle SPC "touched liquid -- exploding, riders=" @ %riders);
	%vehicle.damage(%vehicle, %vehicle.getPosition(), 10000, $DamageType::Default);
	%vehicle.finalExplosion();

	for (%i = 0; %i < %riders; %i++)
		IDRHazards::killPlayer(%rider[%i]);
}

package IDRHazards
{
	function VehicleData::onEnterLiquid(%data, %obj, %coverage, %type)
	{
		Parent::onEnterLiquid(%data, %obj, %coverage, %type);
		if (isObject(%obj))
			IDRHazards::explodeVehicle(%obj);
	}

	function Armor::onEnterLiquid(%data, %obj, %coverage, %type)
	{
		Parent::onEnterLiquid(%data, %obj, %coverage, %type);
		IDRHazards::killPlayer(%obj);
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
				echo("Infinite Deathrace: /suicide by" SPC %client.getPlayerName() SPC "in vehicle" SPC %vehicle SPC "-- destroying the vehicle instead");
				%vehicle.damage(%player, %vehicle.getPosition(), 10000, $DamageType::Default);
				return;
			}
		}
		Parent::serverCmdSuicide(%client);
	}
};
activatePackage(IDRHazards);
