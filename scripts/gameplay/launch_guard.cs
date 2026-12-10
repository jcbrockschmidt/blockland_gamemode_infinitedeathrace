//-----------------------------------------------------------------------------
// IDRLaunchGuard: puts a vehicle back on the track after a physics glitch
// launched it into the air. All values are in config/spawn.cs ($IDR::Launch::*).
//
// The glitch: when two jeeps collide, the engine sometimes gives one of them a
// very high speed. The jeep then flies high into the air, far along the track,
// and usually falls into the water. Small bounces, ramp jumps and normal hits
// are not launches (see isLaunched and the measurements in config/spawn.cs).
//
// The guard watches only the vehicles that carry a player racer (the driver or
// a passenger). Bot jeeps fly as the engine moves them.
//
// Each $IDR::Launch::CheckMS, for each watched vehicle that still works:
//   - If it is launched, the guard moves it to a spawn point near its last safe
//     position. The search is the spawn search of vehicle_spawn.cs
//     (findPointNear), first with smaller racer distances ("spaced"), then with
//     only the occupancy rule ("clear"): the vehicle never lands on another
//     vehicle or player. An obstacle zone can be longer than the search range.
//     Then the guard takes the nearest free road behind the vehicle (so that a
//     launch does not skip the zone), else ahead of it. If no point is free,
//     the guard tries again at the next check.
//   - Else, if it is low and not too fast, its position is the new safe
//     position (.idrLaunchSafePos).
//
// The guard moves the same vehicle (as the base game does for
// /dropPlayerAtCamera): new transform, no speed, no spin. Thus, the driver and
// all passengers stay in their seats, and the vehicle keeps its damage. Each
// player in it gets a center print. For each player, the move is a teleport
// for the track progress points (IDRSegments::onTeleport). A bot driver in the
// vehicle selects its road target again.
//-----------------------------------------------------------------------------

// Globals and global schedules stay after a server stop and start in the same
// game process, and this file runs again at every server start.
cancel($IDR::Launch::Schedule);
$IDR::Launch::Schedule = 0;
$IDR::Launch::CheckId = 0;
$IDR::Launch::Count = 0;

// Starts the check loop. It is safe to call again.
function IDRLaunchGuard::init()
{
	cancel($IDR::Launch::Schedule);
	$IDR::Launch::Schedule = schedule($IDR::Launch::CheckMS, 0, "IDRLaunchGuardTick");
}

// A plain name, so that schedule() can call it.
function IDRLaunchGuardTick()
{
	cancel($IDR::Launch::Schedule);
	IDRLaunchGuard::update();
	$IDR::Launch::Schedule = schedule($IDR::Launch::CheckMS, 0, "IDRLaunchGuardTick");
}

// One check of each watched vehicle.
function IDRLaunchGuard::update()
{
	if ($IDR::ResetPending || !IDRRoad::isTrackReady())
		return;
	// .idrLaunchCheck stops a second check of a vehicle with two player racers.
	$IDR::Launch::CheckId++;
	%id = $IDR::Launch::CheckId;
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%client = ClientGroup.getObject(%i);
		if (!IDRRacers::isPlayerRacer(%client))
			continue;
		%vehicle = %client.player.getObjectMount();
		if (!isObject(%vehicle) || !(%vehicle.getType() & $TypeMasks::VehicleObjectType) || %vehicle.idrLaunchCheck == %id)
			continue;
		%vehicle.idrLaunchCheck = %id;
		IDRLaunchGuard::check(%vehicle);
	}
}

// Returns true if a vehicle at %height above the road, with the upward speed %up
// and the speed %speed, is launched (see config/spawn.cs).
function IDRLaunchGuard::isLaunched(%height, %up, %speed)
{
	if (%height > $IDR::Launch::MaxHeight)
		return true;
	return %height > $IDR::Launch::MinHeight && (%up > $IDR::Launch::UpSpeed || %speed > $IDR::Launch::Speed);
}

// Checks %vehicle: moves it back if it is launched, else records a safe position.
function IDRLaunchGuard::check(%vehicle)
{
	// A destroyed vehicle burns and then explodes. Do not move it.
	if (%vehicle.getDamageState() !$= "Enabled")
		return;
	%pos = %vehicle.getPosition();
	%velocity = %vehicle.getVelocity();
	%height = getWord(%pos, 2) - $IDR::Grid::RoadTopZ;
	%up = getWord(%velocity, 2);
	%speed = vectorLen(%velocity);
	if (IDRLaunchGuard::isLaunched(%height, %up, %speed))
	{
		IDRLaunchGuard::putBack(%vehicle);
		return;
	}
	if (%height < $IDR::Launch::SafeHeight && %speed < $IDR::Launch::Speed)
	{
		%vehicle.idrLaunchSafePos = %pos;
	}
}

// Returns the arclen of the main road where %vehicle was last safe, or "" if it
// is unknown.
function IDRLaunchGuard::safeArclen(%vehicle)
{
	%pos = %vehicle.idrLaunchSafePos;
	if (%pos $= "")
		%pos = %vehicle.getPosition();
	%road = IDRRoad::project(getWord(%pos, 0), getWord(%pos, 1));
	if (%road !$= "none")
		return getWord(%road, 0);
	// Not on the main road (for example, on a fork branch): the last road
	// position of a rider (IDRRacers::measure).
	for (%i = 0; %i < %vehicle.getMountedObjectCount(); %i++)
	{
		%arclen = %vehicle.getMountedObject(%i).idrArclen;
		if (%arclen !$= "")
			return %arclen;
	}
	return "";
}

// Moves the launched %vehicle, with its riders, to a free spawn point near its
// last safe position. If no point is free, nothing changes, and the next check
// tries again.
function IDRLaunchGuard::putBack(%vehicle)
{
	%arclen = IDRLaunchGuard::safeArclen(%vehicle);
	%point = "";
	if (%arclen !$= "")
	{
		IDRVehicleSpawn::scanExcept(0, %vehicle);
		%near = $IDR::Launch::SearchRange;
		%wide = $IDR::Launch::WideRange;
		%point = IDRVehicleSpawn::findPointNear(%arclen, %near, %near, "spaced");
		if (%point $= "")
		{
			%point = IDRVehicleSpawn::findPointNear(%arclen, %near, %near, "clear");
		}
		// In a long obstacle zone, no road near the vehicle is free: the
		// nearest free road behind it, else ahead of it.
		if (%point $= "")
		{
			%point = IDRVehicleSpawn::findPointNear(%arclen, %wide, 0, "clear");
		}
		if (%point $= "")
		{
			%point = IDRVehicleSpawn::findPointNear(%arclen, 0, %wide, "clear");
		}
	}
	if (%point $= "")
	{
		return;
	}

	%pos = getWords(%point, 0, 2);
	%newArclen = getWord(%point, 4);
	%vehicle.setTransform(%pos SPC IDRVehicle::headingRotation(getWord(%point, 3)));
	%vehicle.setAngularVelocity("0 0 0");
	%vehicle.setVelocity("0 0 0");
	%vehicle.idrLaunchSafePos = %pos;
	IDRVehicleSpawn::recordSpawn(%point, %vehicle);
	IDRVehicle::spawnEffect(%vehicle);
	$IDR::Launch::Count++;

	for (%i = 0; %i < %vehicle.getMountedObjectCount(); %i++)
	{
		%rider = %vehicle.getMountedObject(%i);
		if (!(%rider.getType() & $TypeMasks::PlayerObjectType))
			continue;
		%rider.idrArclen = %newArclen;
		%client = %rider.client;
		if (isObject(%client) && !%client.isAIControlled())
		{
			IDRSegments::onTeleport(%client);
			commandToClient(%client, 'centerPrint', $IDR::Launch::Message, $IDR::Launch::MessageSeconds);
		}
		else if (%rider.idrBotRacer && %rider.idrVehicle == %vehicle)
			IDRBots::startDriving(%rider, %vehicle, IDRRoad::nodeAfter(%newArclen));
	}
}
