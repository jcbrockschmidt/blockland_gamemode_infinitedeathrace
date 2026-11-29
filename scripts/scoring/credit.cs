//-----------------------------------------------------------------------------
// IDRCredit: records which players damaged an object, and when.
//
// A target is a player body, a bot body, or a vehicle. The record is in fields
// of the target:
//   %target.idrHitList          the clients that damaged it (space-separated)
//   %target.idrHitTime[client]  the sim time of the latest damage by a client
// A new body or vehicle has an empty record. Thus, a respawn clears it, and no
// cleanup is necessary.
//
// A client has "credit" for a target if its latest damage is not older than the
// "Kill Credit Seconds" setting of the minigame, and it is still a member of
// the minigame.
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
	if (!IDRVehicleSpawn::isMember(%client))
		return 0;
	return %client;
}

function IDRCredit::record(%target, %client)
{
	if (%target.idrHitTime[%client] $= "")
		%target.idrHitList = trim(%target.idrHitList SPC %client);
	%target.idrHitTime[%client] = getSimTime();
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
		if (!isObject(%client) || !IDRVehicleSpawn::isMember(%client))
			continue;
		if (%target.idrHitTime[%client] < %oldest)
			continue;
		if (IDRCredit::isIn(%excludeList, %client))
			continue;
		%result = trim(%result SPC %client);
	}
	return %result;
}

// Returns the client with credit for %target who damaged it last, or 0.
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
