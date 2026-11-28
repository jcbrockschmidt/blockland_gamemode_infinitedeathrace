//-----------------------------------------------------------------------------
// Hazards -- deadly water and suicide rules. Adapted from GameMode_SpeedKart's
// server.cs (VehicleData/Armor::onEnterLiquid, serverCmdSuicide).
//
// The water is the environment water, set in gamemode.txt. ANY liquid is
// deadly, whatever its type (plain water is type 0, lava type 8), so
// gamemode.txt can change the water's look without changing this:
//   - a vehicle that touches it explodes at once, and its riders die;
//   - a player who touches it dies at once.
// The base game's own handlers still run first (for lava, slow lavaDamage);
// this kills before that matters.
//
// Suicide (/suicide, or the suicide key):
//   - the DRIVER of a working vehicle: the vehicle is destroyed instead
//     (damage state "Disabled": initial explosion, then it burns for the
//     datablock's burnTime and does its final explosion). The player lives.
//   - the driver of a vehicle that is already destroyed, a passenger, or a
//     player not in a vehicle: normal suicide.
//-----------------------------------------------------------------------------

// Kills a player at once, also through spawn protection (same as SpeedKart).
function IDRHazards::killPlayer(%player)
{
	if (!isObject(%player) || %player.getState() $= "Dead")
		return;
	%player.hasShotOnce = true;
	%player.invulnerable = false;
	%player.damage(%player, %player.getPosition(), 10000, $DamageType::Default);
}

// Explodes a vehicle at once (final explosion, which deletes it) and kills
// everyone who was in it.
function IDRHazards::explodeVehicle(%vehicle)
{
	// finalExplosion() unmounts every rider and deletes the vehicle, so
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
				// Source = the player, so the vehicle records this client
				// as lastDamageClient. $DamageType::Default as in SpeedKart:
				// a per-type $Damage::VehicleDamageScale could shrink other
				// types.
				echo("Infinite Deathrace: /suicide by" SPC %client.getPlayerName() SPC "in vehicle" SPC %vehicle SPC "-- destroying the vehicle instead");
				%vehicle.damage(%player, %vehicle.getPosition(), 10000, $DamageType::Default);
				return;
			}
		}
		Parent::serverCmdSuicide(%client);
	}
};
activatePackage(IDRHazards);
