//-----------------------------------------------------------------------------
// IDRVehicleSpawn: puts a racer (a player or a bot) on the track in a jeep.
//
// Players and bots use the same search (findSpawnPoint). All values are in
// config/spawn.cs.
//
// Search range: positions on the main road behind the leader
// (IDRPipeline::leaderArclen, the start of the furthest-reached section). A
// position is a fraction of the distance from the leader back to the oldest end
// of the track. The search starts at BehindLeaderFraction, then tries SearchStep
// behind, SearchStep ahead, 2 x SearchStep behind, and so on, up to
// BehindLeaderFractionBack and BehindLeaderFractionFront (see searchRange). A
// spawn behind the leader never triggers a checkpoint, so it never advances the
// track.
//
// Rules for a spawn point ("full" rules):
//   - Racer rule: no racer is near the position along the road (isClearOfRacers).
//     The distance in front of a racer is larger than the distance behind it,
//     because a racer drives toward a jeep in front of it.
//   - Road rule: a brick is under the point, and no obstacle is near it.
//   - Occupancy rule: a new jeep at the point overlaps no vehicle and no player
//     (overlaps). The test also includes the points of the spawns of the last
//     $IDR::Spawn::ReserveMS.
// At each position, the code tries the lanes across the road, in a random order.
// If no point passes, the caller tries again after $IDR::Spawn::RetryMS: the
// spawn queue of start_wait.cs for players, IDRBots::update for bots.
//
// The launch guard (launch_guard.cs) uses the same tests with relaxed rules
// (see tryPosition): it searches near a given road position (findPointNear),
// first with smaller racer distances ("spaced"), then with no racer rule
// ("clear").
//
// Every vehicle of a player that this file makes (with IDRVehicle::create):
//   - is in the $IDR::Vehicles SimSet, so that a minigame reset can delete all
//     of them (IDRVehicleSpawn::clearAll, which hooks.cs calls).
//   - has .lastDamageClient set to its owner. When lastDamageClient is empty,
//     the vehicle death code of the base game reads
//     %obj.spawnBrick.getGroup().client. A vehicle that a script makes has no
//     spawnBrick.
//   - has .idrOwner set to its owner (not .client, see IDRVehicle::create).
//
// Players do not spawn on the track. They spawn in the spawn room (see
// scripts/spawn_room/). The wait of the Start Racing event calls spawnAt().
// hooks.cs calls releaseOldVehicle() at every player spawn, and clearAll()
// before a track reset. Only members of the gamemode minigame
// (IDRMinigame::isMember) get a vehicle. Bots: see bots.cs.
//
// A spawn point is "x y z heading arclen lane offset": arclen is its position on
// the main road, offset its lateral position (positive = left).
//-----------------------------------------------------------------------------

function IDRVehicleSpawn::init()
{
	if (!isObject($IDR::Vehicles))
		$IDR::Vehicles = new SimSet();
	$IDR::Reserve::Count = 0;
}

// Returns the world Z of the road surface under (x, y). Returns "" if no brick
// is there, or if a ramp is there (a racer must not spawn on a ramp).
function IDRVehicleSpawn::roadSurfaceZ(%x, %y)
{
	%top = $IDR::Grid::RoadTopZ;
	%start = %x SPC %y SPC (%top + 5.0);
	%end = %x SPC %y SPC -1.0;
	%hit = containerRayCast(%start, %end, $TypeMasks::FxBrickObjectType);
	if (!isObject(getWord(%hit, 0)) || getWord(%hit, 3) > %top + 0.1)
		return "";
	return getWord(%hit, 3);
}

//-----------------------------------------------------------------------------
// Snapshot of the objects and racers that a spawn must avoid
//-----------------------------------------------------------------------------

// Returns true if releaseOldVehicle() deletes the previous vehicle of %client:
// no other player is in it.
function IDRVehicleSpawn::canRelease(%client)
{
	%old = %client.idrVehicle;
	if (!isObject(%old))
		return false;
	%count = %old.getMountedObjectCount();
	if (%count == 0)
		return true;
	return %count == 1 && %old.getMountedObject(0) == %client.player;
}

// Adds one box to the snapshot. (%x, %y) is the origin of the object, (%fx, %fy)
// is its horizontal forward direction (length 1), and %minX to %maxY is its box
// relative to the origin (+Y is forward).
function IDRVehicleSpawn::addBox(%zMin, %zMax, %x, %y, %fx, %fy, %minX, %maxX, %minY, %maxY)
{
	%i = $IDR::Scan::Count + 0;
	$IDR::Scan::Count = %i + 1;
	%midX = (%minX + %maxX) / 2.0;
	%midY = (%minY + %maxY) / 2.0;
	%halfX = (%maxX - %minX) / 2.0;
	%halfY = (%maxY - %minY) / 2.0;
	$IDR::Scan::CenterX[%i] = %x + %fy * %midX + %fx * %midY;
	$IDR::Scan::CenterY[%i] = %y - %fx * %midX + %fy * %midY;
	$IDR::Scan::HalfX[%i] = %halfX;
	$IDR::Scan::HalfY[%i] = %halfY;
	$IDR::Scan::Radius[%i] = mSqrt(%halfX * %halfX + %halfY * %halfY);
	$IDR::Scan::ZMin[%i] = %zMin;
	$IDR::Scan::ZMax[%i] = %zMax;
	$IDR::Scan::FX[%i] = %fx;
	$IDR::Scan::FY[%i] = %fy;
}

// Adds the box of the vehicle or player %obj to the snapshot.
function IDRVehicleSpawn::addObject(%obj, %isVehicle)
{
	%pos = %obj.getPosition();
	%scale = %obj.getScale();
	if (%isVehicle)
		%box = %obj.getObjectBox();
	else
	{
		// getObjectBox and getWorldBox of a player are 4 times the collision box
		// (measured 2026-11-29). The collision box is boundingBox / 4.
		%size = %obj.getDataBlock().boundingBox;
		%halfX = getWord(%size, 0) / 8.0;
		%halfY = getWord(%size, 1) / 8.0;
		%box = -%halfX SPC -%halfY SPC 0 SPC %halfX SPC %halfY SPC (getWord(%size, 2) / 4.0);
	}
	%minX = getWord(%box, 0) * getWord(%scale, 0);
	%minY = getWord(%box, 1) * getWord(%scale, 1);
	%minZ = getWord(%box, 2) * getWord(%scale, 2);
	%maxX = getWord(%box, 3) * getWord(%scale, 0);
	%maxY = getWord(%box, 4) * getWord(%scale, 1);
	%maxZ = getWord(%box, 5) * getWord(%scale, 2);

	%forward = %obj.getForwardVector();
	%fx = getWord(%forward, 0);
	%fy = getWord(%forward, 1);
	%len = mSqrt(%fx * %fx + %fy * %fy);
	if (%len < 0.5)
	{
		// The object stands on its nose or its tail. Use a square that holds it
		// in each direction.
		%size = getMax(getMax(mAbs(%minX), mAbs(%maxX)), getMax(mAbs(%minY), mAbs(%maxY)));
		%size = getMax(%size, getMax(mAbs(%minZ), mAbs(%maxZ)));
		%minX = -%size;
		%maxX = %size;
		%minY = -%size;
		%maxY = %size;
		%fx = 0;
		%fy = 1;
	}
	else
	{
		%fx = %fx / %len;
		%fy = %fy / %len;
	}

	if (%isVehicle)
	{
		// The world box has the correct height range also for a tilted vehicle.
		%world = %obj.getWorldBox();
		%zMin = getWord(%world, 2);
		%zMax = getWord(%world, 5);
	}
	else
	{
		%zMin = getWord(%pos, 2) + %minZ;
		%zMax = getWord(%pos, 2) + %maxZ;
	}
	IDRVehicleSpawn::addBox(%zMin, %zMax, getWord(%pos, 0), getWord(%pos, 1), %fx, %fy, %minX, %maxX, %minY, %maxY);
}

// Takes a snapshot for the "full" rules: the boxes of all vehicles and players,
// the reserved spawn points, and the road positions of the racers. %client is the
// player who spawns, or 0 (a bot). The snapshot does not include the body of that
// player, or their old vehicle if the spawn deletes it.
function IDRVehicleSpawn::scan(%client)
{
	%ignoreBody = 0;
	%ignoreVehicle = 0;
	if (isObject(%client))
	{
		if (isObject(%client.player))
			%ignoreBody = %client.player;
		if (IDRVehicleSpawn::canRelease(%client))
			%ignoreVehicle = %client.idrVehicle;
	}
	IDRVehicleSpawn::scanExcept(%ignoreBody, %ignoreVehicle);
}

// Takes the snapshot of scan(), but without the body %ignoreBody, the vehicle
// %ignoreVehicle and the racers in that vehicle (0 for none). The vehicle is
// also not a reserved point. launch_guard.cs uses this to move a vehicle with
// its riders.
function IDRVehicleSpawn::scanExcept(%ignoreBody, %ignoreVehicle)
{
	$IDR::Scan::Count = 0;
	initContainerRadiusSearch("0 0 0", 1000000, $TypeMasks::VehicleObjectType | $TypeMasks::PlayerObjectType);
	while (isObject(%obj = containerSearchNext()))
	{
		if (%obj == %ignoreBody || %obj == %ignoreVehicle)
			continue;
		if (%obj.getType() & $TypeMasks::PlayerObjectType)
		{
			// A corpse does not block. The vehicle of a mounted player covers them.
			if (%obj.getState() $= "Dead" || isObject(%obj.getObjectMount()))
				continue;
			IDRVehicleSpawn::addObject(%obj, false);
		}
		else
			IDRVehicleSpawn::addObject(%obj, true);
	}

	// Reserved points: a stationary jeep at each recent spawn. The loop also
	// removes the old entries.
	%now = getSimTime();
	%kept = 0;
	for (%i = 0; %i < $IDR::Reserve::Count; %i++)
	{
		if (%now - $IDR::Reserve::Time[%i] >= $IDR::Spawn::ReserveMS)
			continue;
		%point = $IDR::Reserve::Point[%i];
		%vehicle = $IDR::Reserve::Vehicle[%i];
		$IDR::Reserve::Time[%kept] = $IDR::Reserve::Time[%i];
		$IDR::Reserve::Point[%kept] = %point;
		$IDR::Reserve::Vehicle[%kept] = %vehicle;
		%kept++;
		if (%vehicle == %ignoreVehicle)
			continue;
		%z = getWord(%point, 2);
		%heading = getWord(%point, 3);
		IDRVehicleSpawn::addBox(%z + $IDR::Spawn::BoxBottom, %z + $IDR::Spawn::BoxTop, getWord(%point, 0), getWord(%point, 1),
			mCos(%heading), mSin(%heading), -$IDR::Spawn::BoxHalfWidth, $IDR::Spawn::BoxHalfWidth, -$IDR::Spawn::BoxBack, $IDR::Spawn::BoxFront);
	}
	$IDR::Reserve::Count = %kept;

	// The racers: their position on the main road, or "" if they are not on it.
	%n = 0;
	%racers = IDRRacers::list();
	for (%i = 0; %i < %racers; %i++)
	{
		%body = $IDR::Racer::Body[%i];
		if (%body == %ignoreBody || (isObject(%ignoreVehicle) && %body.getObjectMount() == %ignoreVehicle))
			continue;
		%pos = %body.getPosition();
		$IDR::Scan::RacerX[%n] = getWord(%pos, 0);
		$IDR::Scan::RacerY[%n] = getWord(%pos, 1);
		$IDR::Scan::RacerArclen[%n] = IDRRacers::measure(%body);
		%n++;
	}
	$IDR::Scan::RacerCount = %n;
}

// Records a spawn of %vehicle at %point (a spawn point), so that the next spawns
// avoid the point. Call it for each new racer jeep.
function IDRVehicleSpawn::recordSpawn(%point, %vehicle)
{
	%i = $IDR::Reserve::Count + 0;
	$IDR::Reserve::Time[%i] = getSimTime();
	$IDR::Reserve::Point[%i] = getWords(%point, 0, 3);
	$IDR::Reserve::Vehicle[%i] = %vehicle;
	$IDR::Reserve::Count = %i + 1;
	// TEMPORARY: the measurements of the spawn test (scripts/debug/spawn_test.cs).
	if (isFunction("IDRSpawnTest_onSpawn"))
		call("IDRSpawnTest_onSpawn", %point, %vehicle);
}

//-----------------------------------------------------------------------------
// Tests of a candidate point
//-----------------------------------------------------------------------------

// Returns true if a new jeep at height %z and (%x, %y), with the heading whose
// cosine and sine are %cos and %sin, overlaps box %i of the snapshot, with the
// clearances of config/spawn.cs. The test works in the frame of the new jeep,
// across and along its heading. It also finds an object that is not parallel to
// the new jeep.
function IDRVehicleSpawn::overlaps(%i, %x, %y, %z, %cos, %sin)
{
	if (%z + $IDR::Spawn::BoxTop + $IDR::Spawn::ClearanceVertical <= $IDR::Scan::ZMin[%i])
		return false;
	if (%z + $IDR::Spawn::BoxBottom - $IDR::Spawn::ClearanceVertical >= $IDR::Scan::ZMax[%i])
		return false;

	%dx = $IDR::Scan::CenterX[%i] - %x;
	%dy = $IDR::Scan::CenterY[%i] - %y;
	%fx = $IDR::Scan::FX[%i];
	%fy = $IDR::Scan::FY[%i];
	%halfX = $IDR::Scan::HalfX[%i];
	%halfY = $IDR::Scan::HalfY[%i];
	// The two axes of the object are right (fy, -fx) and forward (fx, fy). The
	// two axes of the new jeep are forward (cos, sin) and left (-sin, cos).
	%dotF = %fx * %cos + %fy * %sin;
	%dotL = %fy * %cos - %fx * %sin;
	%along = %dx * %cos + %dy * %sin;
	%reachAlong = mAbs(%dotL) * %halfX + mAbs(%dotF) * %halfY;
	if (%along - %reachAlong >= $IDR::Spawn::BoxFront + $IDR::Spawn::ClearanceAlong)
		return false;
	if (%along + %reachAlong <= -($IDR::Spawn::BoxBack + $IDR::Spawn::ClearanceAlong))
		return false;
	%across = %dy * %cos - %dx * %sin;
	%reachAcross = mAbs(%dotF) * %halfX + mAbs(%dotL) * %halfY;
	return mAbs(%across) - %reachAcross < $IDR::Spawn::BoxHalfWidth + $IDR::Spawn::ClearanceAcross;
}

// The racer rule. Returns true if the position at %arclen of the main road, at
// the point (%x, %y), is far enough from each racer of the snapshot: at least
// %ahead in front of a racer, and at least %behind behind a racer.
function IDRVehicleSpawn::isClearOfRacers(%arclen, %x, %y, %ahead, %behind)
{
	for (%i = 0; %i < $IDR::Scan::RacerCount; %i++)
	{
		%racerArclen = $IDR::Scan::RacerArclen[%i];
		if (%racerArclen $= "")
		{
			%dx = $IDR::Scan::RacerX[%i] - %x;
			%dy = $IDR::Scan::RacerY[%i] - %y;
			if (%dx * %dx + %dy * %dy < %ahead * %ahead)
				return false;
			continue;
		}
		%gap = %arclen - %racerArclen;
		if (%gap >= 0 && %gap < %ahead)
			return false;
		if (%gap < 0 && -%gap < %behind)
			return false;
	}
	return true;
}

// Returns the spawn height at the point (%x, %y) for a jeep with the direction
// %heading, or "" if the point fails. %rules selects the tests:
//   "road"  only the road rule
//   other   also the occupancy rule. Call scan() or scanExcept() first.
// The racer rule is not part of this test (see tryPosition).
function IDRVehicleSpawn::testPoint(%x, %y, %heading, %rules)
{
	%z = IDRVehicleSpawn::roadSurfaceZ(%x, %y);
	if (%z $= "" || IDRObstacle_isNear(%x, %y, $IDR::Spawn::ObstacleClearance))
		return "";
	%z = %z + $IDR::Spawn::HeightAboveRoad;
	if (%rules $= "road")
		return %z;

	%cos = mCos(%heading);
	%sin = mSin(%heading);
	// More than the distance from the origin of the new jeep to each of its
	// corners, with the clearances.
	%own = $IDR::Spawn::BoxFront + $IDR::Spawn::BoxHalfWidth + $IDR::Spawn::ClearanceAlong + $IDR::Spawn::ClearanceAcross;
	%count = $IDR::Scan::Count;
	for (%i = 0; %i < %count; %i++)
	{
		%dx = $IDR::Scan::CenterX[%i] - %x;
		%dy = $IDR::Scan::CenterY[%i] - %y;
		%reach = %own + $IDR::Scan::Radius[%i];
		if (%dx * %dx + %dy * %dy < %reach * %reach && IDRVehicleSpawn::overlaps(%i, %x, %y, %z, %cos, %sin))
			return "";
	}
	return %z;
}

//-----------------------------------------------------------------------------
// Search
//-----------------------------------------------------------------------------

// Returns the number of lanes at a road position of width %width: the most lanes
// that are LaneSpacing apart and at least EdgeMargin inside the road edges.
function IDRVehicleSpawn::laneCount(%width)
{
	%half = getMax(0, %width / 2.0 - $IDR::Spawn::EdgeMargin);
	return mFloor(2.0 * %half / $IDR::Spawn::LaneSpacing) + 1;
}

// Returns the lateral offset of lane %lane of %count lanes. The lanes have their
// center on the road (for example, 0, -7, +7, or -3.5, +3.5).
function IDRVehicleSpawn::laneOffset(%lane, %count)
{
	return (%lane - (%count - 1) / 2.0) * $IDR::Spawn::LaneSpacing;
}

// Returns "lo target hi": the arclens of the search range and of its first
// position (see the header comment). The road must have two placed nodes.
function IDRVehicleSpawn::searchRange()
{
	%tail = $IDR::Road::Main.placedAt(0).arclen;
	%leader = IDRPipeline::leaderArclen();
	// Before a racer reaches the first checkpoint, the leader (0) is behind the
	// oldest node. Then the range is only that node.
	%span = getMax(0, %leader - %tail);
	%hi = getMax(%tail, %leader - $IDR::Spawn::BehindLeaderFractionFront * %span);
	%lo = getMax(%tail + $IDR::Spawn::TailMargin, %leader - $IDR::Spawn::BehindLeaderFractionBack * %span);
	%lo = getMin(%lo, %hi);
	%target = mClampF(%leader - $IDR::Spawn::BehindLeaderFraction * %span, %lo, %hi);
	return %lo SPC %target SPC %hi;
}

// Tries the lanes of the road position at %arclen, in a random order. Returns a
// spawn point, or "". %rules selects the tests:
//   "full"    the racer rule, the road rule and the occupancy rule
//   "spaced"  the same, but the racer rule has the smaller distances of a
//             launch respawn ($IDR::Launch::ClearAhead and ClearBehind)
//   "clear"   the road rule and the occupancy rule
//   "road"    only the road rule
function IDRVehicleSpawn::tryPosition(%arclen, %rules)
{
	%pose = IDRRoad::pose(%arclen);
	%x = getWord(%pose, 0);
	%y = getWord(%pose, 1);
	if (%rules $= "full" && !IDRVehicleSpawn::isClearOfRacers(%arclen, %x, %y, $IDR::Spawn::ClearAhead, $IDR::Spawn::ClearBehind))
		return "";
	if (%rules $= "spaced" && !IDRVehicleSpawn::isClearOfRacers(%arclen, %x, %y, $IDR::Launch::ClearAhead, $IDR::Launch::ClearBehind))
		return "";
	%heading = getWord(%pose, 2);
	%count = IDRVehicleSpawn::laneCount(getWord(%pose, 3));
	%first = getRandom(0, %count - 1);
	for (%n = 0; %n < %count; %n++)
	{
		%lane = (%first + %n) % %count;
		%offset = IDRVehicleSpawn::laneOffset(%lane, %count);
		%xy = IDRMath::pointAtOffset(%x, %y, %heading, %offset);
		%z = IDRVehicleSpawn::testPoint(getWord(%xy, 0), getWord(%xy, 1), %heading, %rules);
		if (%z !$= "")
			return %xy SPC %z SPC %heading SPC %arclen SPC %lane SPC %offset;
	}
	return "";
}

// Tries the road positions from %lo to %hi (arclens): %target, then SearchStep
// behind, SearchStep ahead, 2 x SearchStep behind ... until both ends. Returns
// the first spawn point that passes %rules (see tryPosition), or "".
function IDRVehicleSpawn::searchOutward(%lo, %target, %hi, %rules)
{
	%step = getMax(1, $IDR::Spawn::SearchStep);
	for (%k = 0; %target - %k * %step >= %lo || %target + %k * %step <= %hi; %k++)
	{
		%behind = %target - %k * %step;
		if (%behind >= %lo)
		{
			%point = IDRVehicleSpawn::tryPosition(%behind, %rules);
			if (%point !$= "")
				return %point;
		}
		%ahead = %target + %k * %step;
		if (%k > 0 && %ahead <= %hi)
		{
			%point = IDRVehicleSpawn::tryPosition(%ahead, %rules);
			if (%point !$= "")
				return %point;
		}
	}
	return "";
}

// Returns a spawn point for %client (0 for a bot), or "" if no position of the
// search range passes. %rules is "full" for a spawn, or "road" (see testPoint).
function IDRVehicleSpawn::findSpawnPoint(%client, %rules)
{
	if (!IDRRoad::isTrackReady() || $IDR::Road::Main.placedCount() < 2)
		return "";
	if (%rules $= "full")
		IDRVehicleSpawn::scan(%client);
	%range = IDRVehicleSpawn::searchRange();
	return IDRVehicleSpawn::searchOutward(getWord(%range, 0), getWord(%range, 1), getWord(%range, 2), %rules);
}

// Returns a spawn point near %arclen of the main road, or "" if no position
// passes. The search (searchOutward) starts at %arclen and goes up to %behind
// back and %ahead forward (0 for one direction only), but only on the placed
// road. %rules: see tryPosition. For rules other than "road", call scan() or
// scanExcept() first.
function IDRVehicleSpawn::findPointNear(%arclen, %behind, %ahead, %rules)
{
	if (!IDRRoad::isTrackReady() || $IDR::Road::Main.placedCount() < 2)
		return "";
	%main = $IDR::Road::Main;
	%lo = getMax(%main.placedAt(0).arclen, %arclen - %behind);
	%hi = getMin(%main.placedAt(%main.placedCount() - 1).arclen, %arclen + %ahead);
	if (%lo > %hi)
		return "";
	return IDRVehicleSpawn::searchOutward(%lo, mClampF(%arclen, %lo, %hi), %hi, %rules);
}

// Returns the point for the camera of the Start Racing wait: the point that a
// spawn of %client gets now or, if no point is free, a point that only has
// usable road. A spawn does not use this result.
function IDRVehicleSpawn::previewPoint(%client)
{
	%point = IDRVehicleSpawn::findSpawnPoint(%client, "full");
	if (%point $= "")
		%point = IDRVehicleSpawn::findSpawnPoint(%client, "road");
	return %point;
}

//-----------------------------------------------------------------------------
// Player spawns
//-----------------------------------------------------------------------------

// Deletes the previous spawned vehicle of %client, if no other player is in it.
function IDRVehicleSpawn::releaseOldVehicle(%client)
{
	%old = %client.idrVehicle;
	%client.idrVehicle = 0;
	if (!isObject(%old))
		return;
	if (isObject(%client.player) && %client.player.getObjectMount() == %old)
		%client.player.unmount();
	if (%old.getMountedObjectCount() == 0)
		%old.delete();
}

// Spawns %client at once, at a point that passes all spawn rules. Returns the
// vehicle, or 0 if the function cannot do this, also when no point is free (the
// player does not change then). Start Racing does not use this function: it
// waits in a queue for a free point (see start_wait.cs).
function IDRVehicleSpawn::spawnClient(%client)
{
	%point = IDRVehicleSpawn::findSpawnPoint(%client, "full");
	if (%point $= "")
	{
		echo("Infinite Death Race: IDRVehicleSpawn::spawnClient(" @ %client.getPlayerName() @ ") -- no free spawn point.");
		return 0;
	}
	return IDRVehicleSpawn::spawnAt(%client, %point);
}

// Puts the current player body of %client in a new vehicle at %point (from
// findSpawnPoint), and makes it a racer: the player type of a racer, not in the
// spawn room, and spawn protection. This is only for members of the gamemode
// minigame. Returns the vehicle, or 0 if the function cannot do this (the player
// does not change then).
function IDRVehicleSpawn::spawnAt(%client, %point)
{
	if (!IDRMinigame::isMember(%client))
	{
		// A player who left the minigame can still own an empty vehicle.
		IDRVehicleSpawn::releaseOldVehicle(%client);
		return 0;
	}

	%player = %client.player;
	if (!isObject(%player))
	{
		error("Infinite Death Race: IDRVehicleSpawn::spawnAt(" @ %client.getPlayerName() @ ") -- no player body.");
		return 0;
	}
	%pos = getWords(%point, 0, 2);
	%heading = getWord(%point, 3);
	%rot = IDRVehicle::headingRotation(%heading);

	IDRVehicleSpawn::releaseOldVehicle(%client);

	%vehicle = IDRVehicle::create(%pos, %heading, %client.miniGame, IDRVehicleColor::get(%client));
	if (!isObject(%vehicle))
	{
		error("Infinite Death Race: no vehicle for" SPC %client.getPlayerName());
		return 0;
	}
	$IDR::Vehicles.add(%vehicle);
	%vehicle.idrOwner = %client;
	%vehicle.lastDamageClient = %client;
	%client.idrVehicle = %vehicle;

	IDRSegments::onTeleport(%client);

	%player.inSpawnRoom = 0;
	%player.idrArclen = getWord(%point, 4);
	IDRPaint::update(%client);
	%player.changeDataBlock($IDR::Spawn::PlayerDatablock);
	// The spawn protection of the base game starts again, as at a spawn
	// (Armor::Damage tests these two fields).
	%player.spawnTime = getSimTime();
	%player.hasShotOnce = false;

	// First move the body to the vehicle. Then seat it as the driver (mount
	// node 0). Armor::onMount gives the client control of the vehicle.
	if (%player.isMounted())
		%player.unmount();
	%player.setTransform(%pos SPC %rot);
	%player.setVelocity("0 0 0");
	%vehicle.mountObject(%player, 0);
	IDRVehicleSpawn::recordSpawn(%point, %vehicle);
	IDRVehicle::spawnEffect(%vehicle);
	// The player is on the track: no ghosting icon until the next respawn.
	IDRGhostIcon::setOnTrack(%client, true);

	echo("Infinite Death Race: spawned" SPC %client.getPlayerName() SPC "in" SPC %vehicle SPC "at" SPC %pos SPC "-- arclen=" @ getWord(%point, 4) SPC "lane=" @ getWord(%point, 6) SPC "leader=" @ IDRPipeline::leaderArclen() SPC "tail=" @ $IDR::Road::Main.placedAt(0).arclen SPC "mounted=" @ (%player.getObjectMount() == %vehicle) SPC "vehicles=" @ $IDR::Vehicles.getCount());
	return %vehicle;
}

// Deletes every vehicle of a player that this module made. A minigame reset
// calls this.
function IDRVehicleSpawn::clearAll()
{
	if (!isObject($IDR::Vehicles))
		return;
	%count = $IDR::Vehicles.getCount();
	for (%i = %count - 1; %i >= 0; %i--)
		$IDR::Vehicles.getObject(%i).delete();
	$IDR::Reserve::Count = 0;
	echo("Infinite Death Race: IDRVehicleSpawn::clearAll() deleted" SPC %count SPC "vehicle(s).");
}
