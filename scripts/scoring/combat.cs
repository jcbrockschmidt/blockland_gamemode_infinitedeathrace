//-----------------------------------------------------------------------------
// IDRScore: points for kills, assists and destroyed vehicles. All points go to
// the normal Slayer score of a player (GameConnection::incScore).
//
// Player kills: the base game and Slayer give "Points / Kill Player" in
// GameConnection::onDeath. This file does not give those points. It only
// corrects the killer: if a player dies with no enemy as the cause (water,
// suicide, crash, own vehicle), the player with the latest damage becomes the
// killer (see credit.cs). Then Slayer scores the kill, and its killing sprees
// count it. This file also gives the assists.
//
// Bot kills: bots have no client, so the base game and Slayer give nothing.
// This file gives "Points / Kill Bot" and the assists, and calls the killing
// spree function of Slayer (isSpecialKill_Slayer_BK, server/modules/BK.cs).
//
// Vehicles: when an enemy destroys a vehicle, the points are in proportion to
// the health that the vehicle had when it spawned (see config/points.cs). A
// vehicle that its own driver destroys, or that goes into the water, counts for
// the enemy with the latest damage. The owner and the riders of a vehicle never
// get points for it.
//
// Not counted: a push that does no damage (for example, a ram that pushes a
// jeep into the water).
//
// This file also increases the stat counters of /stats (see
// persistence/commands.cs).
//-----------------------------------------------------------------------------

function IDRScore::give(%client, %points, %reason)
{
	if (!isObject(%client) || %points == 0)
		return;
	%client.incScore(%points);
	echo("Infinite Deathrace: score" SPC %client.getPlayerName() SPC "+" @ %points SPC "(" @ %reason @ ") total=" @ %client.score);
}

// Gives %points to each player with credit for %target, but not to %killer or
// %victim (a client, or "" for a bot).
function IDRScore::giveAssists(%target, %killer, %victim, %points, %reason)
{
	%list = IDRCredit::recent(%target, %killer SPC %victim);
	%count = getWordCount(%list);
	for (%i = 0; %i < %count; %i++)
		IDRScore::give(getWord(%list, %i), %points, %reason);
}

function IDRScore::botKill(%bot, %sourceObject, %killer)
{
	%mg = IDRMinigame();
	IDRStats::count(%killer, "botKills");
	IDRScore::give(%killer, %mg.points_killBot, "bot kill");
	IDRScore::giveAssists(%bot, %killer, "", %mg.idr_pointsAssistBot, "bot assist");

	// The killing spree of Slayer. It keeps its count on the body of the killer,
	// gives the bonus points itself, and returns "2 TAB message" if there is a
	// bonus. For player kills, SpecialKills calls it. A bot death does not
	// reach SpecialKills, so call it here.
	if (!isObject(%killer.player) || !isFunction("isSpecialKill_Slayer_BK"))
		return;
	%special = isSpecialKill_Slayer_BK(%bot, %sourceObject, %killer, %mg);
	IDRStats::recordSpree(%killer);
	if (getFieldCount(%special) > 1)
		%mg.messageAll('', "\c3" @ %killer.getPlayerName() SPC getField(%special, 1));
}

// Returns the player and bot bodies on %vehicle (space-separated).
function IDRScore::riders(%vehicle)
{
	%riders = "";
	%count = %vehicle.getMountedObjectCount();
	for (%i = 0; %i < %count; %i++)
	{
		%obj = %vehicle.getMountedObject(%i);
		if (%obj.getType() & $TypeMasks::PlayerObjectType)
			%riders = trim(%riders SPC %obj);
	}
	return %riders;
}

// Called after the base game applied damage to a vehicle that was not destroyed
// before the damage. %riders and %levelBefore are from before the damage,
// because a destroyed bot jeep loses its rider during the damage call.
function IDRScore::vehicleDamaged(%vehicle, %attacker, %riders, %levelBefore)
{
	if (!isObject(%vehicle) || %vehicle.getDamageLevel() <= %levelBefore)
		return;

	// The owner and the riders get no points for this vehicle.
	%own = %vehicle.idrOwner;
	%count = getWordCount(%riders);
	for (%i = 0; %i < %count; %i++)
	{
		%rider = getWord(%riders, %i);
		%own = trim(%own SPC %rider.client);
	}

	if (isObject(%attacker))
	{
		// Damage to a vehicle also gives credit for the death of its riders.
		for (%i = 0; %i < %count; %i++)
		{
			%rider = getWord(%riders, %i);
			if (%rider.client != %attacker)
				IDRCredit::record(%rider, %attacker);
		}
		if (!IDRCredit::isIn(%own, %attacker))
			IDRCredit::record(%vehicle, %attacker);
	}

	if (%vehicle.getDamageState() $= "Enabled")
		return;

	if (isObject(%attacker) && !IDRCredit::isIn(%own, %attacker))
		%killer = %attacker;
	else
		%killer = IDRCredit::latest(%vehicle, %own);

	if (!isObject(%killer))
		return;
	IDRStats::count(%killer, "vehiclesDestroyed");

	%mg = IDRMinigame();
	%reference = $IDR::Points::VehicleReference;
	if (!isObject(%mg) || !isObject(%reference))
		return;
	%points = mFloor(%mg.idr_pointsVehicle * %vehicle.idrStartHealth / %reference.maxDamage + 0.5);
	IDRScore::give(%killer, %points, "destroyed vehicle" SPC %vehicle SPC "startHealth=" @ %vehicle.idrStartHealth);
}

package IDRScoring
{
	function GameConnection::onDeath(%client, %sourceObject, %sourceClient, %damageType, %damLoc)
	{
		// The base game clears %client.player in this call. Read it first.
		%body = %client.player;
		%counts = IDRVehicleSpawn::isMember(%client) && isObject(%body);
		if (%counts)
		{
			if (!isObject(%sourceClient) || %sourceClient == %client)
			{
				%credit = IDRCredit::latest(%body, %client);
				if (isObject(%credit))
				{
					echo("Infinite Deathrace: kill credit for" SPC %client.getPlayerName() SPC "goes to" SPC %credit.getPlayerName());
					%sourceClient = %credit;
					// A suicide damage type has no message for a kill.
					%damageType = $DamageType::Default;
				}
			}
			if (isObject(%sourceClient) && %sourceClient != %client)
			{
				%mg = IDRMinigame();
				IDRScore::giveAssists(%body, %sourceClient, %client, %mg.idr_pointsAssistPlayer, "player assist");
			}
		}

		// The player who gets the kill. The base game gives the kill of a fall
		// to the player who pushed less than 1 second before.
		%killer = %sourceClient;
		if (%counts && %damageType == $DamageType::Impact && isObject(%body.lastPusher) && getSimTime() - %body.lastPushTime <= 1000)
			%killer = %body.lastPusher;

		Parent::onDeath(%client, %sourceObject, %sourceClient, %damageType, %damLoc);

		if (!%counts)
			return;
		IDRStats::count(%client, "deaths");
		if (isObject(%killer) && %killer != %client && IDRVehicleSpawn::isMember(%killer))
		{
			IDRStats::count(%killer, "playerKills");
			// After the parent, because Slayer counts the spree in it.
			IDRStats::recordSpree(%killer);
		}
	}

	function Armor::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType)
	{
		if (!isObject(%obj) || %obj.getState() $= "Dead" || (!isObject(%obj.client) && !%obj.isIDRBot))
		{
			Parent::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType);
			return;
		}

		%attacker = IDRCredit::attackerFrom(%sourceObject, %obj);
		if (%attacker == %obj.client)
			%attacker = 0;
		%levelBefore = %obj.getDamageLevel();

		Parent::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType);

		if (!isObject(%obj))
			return;
		// The base game can reject damage (spawn protection, a protected
		// passenger). Only real damage gives credit.
		if (isObject(%attacker) && %obj.getDamageLevel() > %levelBefore)
			IDRCredit::record(%obj, %attacker);

		if (%obj.isIDRBot && !%obj.idrKillScored && %obj.getState() $= "Dead")
		{
			%obj.idrKillScored = true;
			if (isObject(%attacker))
				%killer = %attacker;
			else
				%killer = IDRCredit::latest(%obj, "");
			if (isObject(%killer))
				IDRScore::botKill(%obj, %sourceObject, %killer);
		}
	}

	function WheeledVehicleData::Damage(%this, %obj, %sourceObject, %position, %damage, %damageType)
	{
		if (!isObject(%obj) || %obj.getDamageState() !$= "Enabled")
		{
			Parent::Damage(%this, %obj, %sourceObject, %position, %damage, %damageType);
			return;
		}
		%levelBefore = %obj.getDamageLevel();
		// The first damage call sees the health that the vehicle spawned with.
		if (%obj.idrStartHealth $= "")
			%obj.idrStartHealth = %this.maxDamage - %levelBefore;
		%riders = IDRScore::riders(%obj);
		%attacker = IDRCredit::attackerFrom(%sourceObject, %obj);

		Parent::Damage(%this, %obj, %sourceObject, %position, %damage, %damageType);

		IDRScore::vehicleDamaged(%obj, %attacker, %riders, %levelBefore);
	}

	function FlyingVehicleData::Damage(%this, %obj, %sourceObject, %position, %damage, %damageType)
	{
		if (!isObject(%obj) || %obj.getDamageState() !$= "Enabled")
		{
			Parent::Damage(%this, %obj, %sourceObject, %position, %damage, %damageType);
			return;
		}
		%levelBefore = %obj.getDamageLevel();
		if (%obj.idrStartHealth $= "")
			%obj.idrStartHealth = %this.maxDamage - %levelBefore;
		%riders = IDRScore::riders(%obj);
		%attacker = IDRCredit::attackerFrom(%sourceObject, %obj);

		Parent::Damage(%this, %obj, %sourceObject, %position, %damage, %damageType);

		IDRScore::vehicleDamaged(%obj, %attacker, %riders, %levelBefore);
	}
};
activatePackage(IDRScoring);
