//-----------------------------------------------------------------------------
// IDRCredit: records which players damaged or rammed an object, and when.
//
// A target is a player body, a bot body, or a vehicle. The record is in fields
// of the target:
//   %target.idrHitList          the clients that hit it (space-separated)
//   %target.idrHitTime[client]  the sim time of the latest hit by a client
//   %target.idrHitOver[client]  true when the credit of that hit has ended
//   %target.idrHitByVehicle[client]  true if the latest hit by a client was a
//                                    ram or a run-over
// A new body or vehicle has an empty record. Thus, a respawn clears it, and no
// cleanup is necessary.
//
// A client has "credit" for a target if it is still a member of the minigame, and:
//   - its latest hit is not older than the "Kill Credit Seconds" setting of the
//     minigame, or
//   - the hit is older, but the target did not get back to the ground since that
//     time ended.
// A credit that ended comes back only with a new hit.
//
// A loop (IDRCreditTick) examines the targets that have credit. "Ground" is a
// brick or a vehicle below the target and above the water. The water is never
// ground. The loop also records the velocity of each vehicle, because the ram
// test needs the velocity from before the impact (see combat.cs).
//-----------------------------------------------------------------------------

// Returns true if %item is one of the words of %list.
function IDRCredit::isIn(%list, %item)
{
	%count = getWordCount(%list);
	for (%i = 0; %i < %count; %i++)
	{
		if (getWord(%list, %i) $= %item)
			return true;
	}
	return false;
}

// Returns the client of the minigame member who caused damage with
// %sourceObject, or 0. Damage that an object does to itself (water, a suicide,
// a crash) has no attacker. The rules are the same as in Armor::Damage of the
// base game: the source is a client, or an object with a client (a projectile),
// or a vehicle with a driver.
function IDRCredit::attackerFrom(%sourceObject, %target)
{
	if (!isObject(%sourceObject) || %sourceObject == %target)
		return 0;

	%className = %sourceObject.getClassName();
	if (%className $= "GameConnection")
		%client = %sourceObject;
	else
	{
		%client = %sourceObject.client;
		if (%className $= "WheeledVehicle" || %className $= "FlyingVehicle")
		{
			%driver = %sourceObject.getControllingClient();
			if (isObject(%driver))
				%client = %driver;
		}
	}

	if (!isObject(%client) || %client.getClassName() !$= "GameConnection")
		return 0;
	if (!IDRMinigame::isMember(%client))
		return 0;
	return %client;
}

// %byVehicle is true for a ram or a run-over. It can be omitted.
function IDRCredit::record(%target, %client, %byVehicle)
{
	%target.idrHitByVehicle[%client] = %byVehicle;
	if (%target.idrHitTime[%client] $= "")
		%target.idrHitList = trim(%target.idrHitList SPC %client);
	%target.idrHitTime[%client] = getSimTime();
	%target.idrHitOver[%client] = false;

	if (!%target.idrWatched)
	{
		%target.idrWatched = true;
		%target.idrGroundSince = "";
		if (!isObject($IDR::Credit::Targets))
			$IDR::Credit::Targets = new SimSet();
		$IDR::Credit::Targets.add(%target);
	}
	IDRCredit::startLoop();
}

// Returns the clients with credit for %target (space-separated), without the
// clients in %excludeList.
function IDRCredit::recent(%target, %excludeList)
{
	%mg = IDRMinigame();
	if (!isObject(%mg))
		return "";
	%oldest = getSimTime() - %mg.idr_creditSeconds * 1000;

	%result = "";
	%count = getWordCount(%target.idrHitList);
	for (%i = 0; %i < %count; %i++)
	{
		%client = getWord(%target.idrHitList, %i);
		if (!isObject(%client) || !IDRMinigame::isMember(%client))
			continue;
		if (%target.idrHitOver[%client])
			continue;
		// A watched target holds an old hit until the loop ends it.
		if (%target.idrHitTime[%client] < %oldest && !%target.idrWatched)
			continue;
		if (IDRCredit::isIn(%excludeList, %client))
			continue;
		%result = trim(%result SPC %client);
	}
	return %result;
}

// Returns the client with credit for %target who hit it last, or 0.
function IDRCredit::latest(%target, %excludeList)
{
	%list = IDRCredit::recent(%target, %excludeList);
	%best = 0;
	%bestTime = -1;
	%count = getWordCount(%list);
	for (%i = 0; %i < %count; %i++)
	{
		%client = getWord(%list, %i);
		if (%target.idrHitTime[%client] > %bestTime)
		{
			%best = %client;
			%bestTime = %target.idrHitTime[%client];
		}
	}
	return %best;
}

//-----------------------------------------------------------------------------
// Ground test and loop
//-----------------------------------------------------------------------------

// Returns true if a ray from "%x %y %top" down to %bottom hits a brick or a
// vehicle (not %exempt) above the water.
function IDRCredit::groundBelow(%x, %y, %top, %bottom, %exempt)
{
	%mask = $TypeMasks::FxBrickObjectType | $TypeMasks::VehicleObjectType;
	%hit = containerRayCast(%x SPC %y SPC %top, %x SPC %y SPC %bottom, %mask, %exempt);
	if (!isObject(firstWord(%hit)))
		return false;
	return getWord(%hit, 3) > $EnvGuiServer::WaterHeight;
}

// Returns true if %target (a body or a vehicle) is on the ground. A mounted body
// is on the ground if its vehicle is.
function IDRCredit::isGrounded(%target)
{
	if (%target.getType() & $TypeMasks::PlayerObjectType)
	{
		%mount = %target.getObjectMount();
		if (isObject(%mount))
			return IDRCredit::isGrounded(%mount);
		%pos = %target.getPosition();
		%z = getWord(%pos, 2);
		return IDRCredit::groundBelow(getWord(%pos, 0), getWord(%pos, 1), %z + 0.5, %z - $IDR::Credit::GroundTolerance, %target);
	}

	// Rays at the center and the four corners of the box of the vehicle.
	%box = %target.getWorldBox();
	%center = %target.getWorldBoxCenter();
	%top = getWord(%center, 2);
	%bottom = getWord(%box, 2) - $IDR::Credit::GroundTolerance;
	if (IDRCredit::groundBelow(getWord(%center, 0), getWord(%center, 1), %top, %bottom, %target))
		return true;
	for (%i = 0; %i < 4; %i++)
	{
		%x = getWord(%box, (%i & 1) ? 3 : 0);
		%y = getWord(%box, (%i & 2) ? 4 : 1);
		if (IDRCredit::groundBelow(%x, %y, %top, %bottom, %target))
			return true;
	}
	return false;
}

// Ends the old credits of %target that must end. Returns true if a credit is left.
function IDRCredit::update(%target)
{
	%mg = IDRMinigame();
	if (!isObject(%mg))
		return false;
	if (%target.getType() & $TypeMasks::PlayerObjectType)
	{
		if (%target.getState() $= "Dead")
			return false;
	}
	else if (%target.getDamageState() !$= "Enabled")
		return false;

	%now = getSimTime();
	if (!IDRCredit::isGrounded(%target))
		%target.idrGroundSince = "";
	else if (%target.idrGroundSince $= "")
		%target.idrGroundSince = %now;
	%settled = %target.idrGroundSince !$= "" && %now - %target.idrGroundSince >= $IDR::Credit::SettleMS;

	%window = %mg.idr_creditSeconds * 1000;
	%limit = %window + $IDR::Credit::MaxHoldSeconds * 1000;
	%left = false;
	%count = getWordCount(%target.idrHitList);
	for (%i = 0; %i < %count; %i++)
	{
		%client = getWord(%target.idrHitList, %i);
		if (%target.idrHitOver[%client])
			continue;
		%age = %now - %target.idrHitTime[%client];
		if (%age > %window && (%settled || %age > %limit))
			%target.idrHitOver[%client] = true;
		else
			%left = true;
	}
	return %left;
}

// Records the velocity of %vehicle from now on.
function IDRCredit::trackVehicle(%vehicle)
{
	if (!isObject($IDR::Credit::Vehicles))
		$IDR::Credit::Vehicles = new SimSet();
	$IDR::Credit::Vehicles.add(%vehicle);
	IDRCredit::startLoop();
}

// Returns the velocity of %vehicle at the latest run of the loop. During a
// collision callback, getVelocity() is already changed by the impact.
function IDRCredit::velocity(%vehicle)
{
	if (%vehicle.idrVelocity !$= "")
		return %vehicle.idrVelocity;
	return %vehicle.getVelocity();
}

function IDRCredit::startLoop()
{
	if (isEventPending($IDR::Credit::Schedule))
		return;
	// A hit can come from an event with a quota object (see util/quota.cs).
	%oldQuota = IDRQuota::suspend();
	$IDR::Credit::Schedule = schedule($IDR::Credit::PollMS, 0, "IDRCreditTick");
	IDRQuota::restore(%oldQuota);
}

// A plain name, so that schedule() can call it (see hooks.cs). The loop stops
// when there is no vehicle and no target. A deleted object leaves its SimSet.
function IDRCreditTick()
{
	%vehicleCount = 0;
	if (isObject($IDR::Credit::Vehicles))
		%vehicleCount = $IDR::Credit::Vehicles.getCount();
	for (%i = 0; %i < %vehicleCount; %i++)
	{
		%vehicle = $IDR::Credit::Vehicles.getObject(%i);
		%vehicle.idrVelocity = %vehicle.getVelocity();
	}

	%targetCount = 0;
	if (isObject($IDR::Credit::Targets))
	{
		// Backwards, because the loop removes targets.
		for (%i = $IDR::Credit::Targets.getCount() - 1; %i >= 0; %i--)
		{
			%target = $IDR::Credit::Targets.getObject(%i);
			if (IDRCredit::update(%target))
				continue;
			%target.idrWatched = false;
			$IDR::Credit::Targets.remove(%target);
		}
		%targetCount = $IDR::Credit::Targets.getCount();
	}

	if (%vehicleCount > 0 || %targetCount > 0)
		IDRCredit::startLoop();
}
