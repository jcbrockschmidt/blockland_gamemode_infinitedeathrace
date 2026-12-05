//-----------------------------------------------------------------------------
// IDRVehicleSpawn: puts a player on the track in a vehicle.
//
// To find the spawn point, the code first sets a target BEHIND the leader. The
// target is behindLeaderFraction() of the distance from the leader back to the
// oldest end of the track. The fraction depends on the number of players (see
// config/spawn.cs). The leader is
// IDRPipeline::leaderArclen, the start of the furthest-reached section. The
// spawn point is the placed control node of the main chain that is nearest to
// the target. All road behind the leader counts as reached. Thus, a spawn or
// respawn never triggers a checkpoint and never advances the track. The road
// spline goes through every control node, so a node is always on the road
// centerline. The road at a node has as many lanes as its width permits. The
// code tries all lanes at the nearest node, and then at the nodes near it.
//
// Safe spawns: player spawns and bot spawns test each candidate point with
// testPoint(). A point must have road with no obstacle near it, and:
//   - Occupancy rule: a new jeep there overlaps no vehicle and no player. The
//     test also includes the points of the spawns of the last
//     $IDR::Spawn::ReserveMS.
//   - Path rule: the point is not directly in front of a moving vehicle (see
//     isInPath). A player spawn that waited for $IDR::Spawn::PathMaxWaitMS
//     ignores this rule (see start_wait.cs). A bot spawn never ignores it.
// A spawn does not go ahead of the leader because other points are occupied. It
// can go there only when no node behind the leader has usable road.
//
// Every vehicle that this file makes (with IDRVehicle::create):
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
// (IDRMinigame::isMember) get a vehicle.
//-----------------------------------------------------------------------------

function IDRVehicleSpawn::init()
{
	if (!isObject($IDR::Vehicles))
		$IDR::Vehicles = new SimSet();
	$IDR::Spawn::NextLane = 0;
	$IDR::Reserve::Count = 0;
}

// Returns the world Z of the road surface under (x, y). Returns "" if no brick
// is there, or if a ramp is there (a player must not spawn on a ramp).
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
// Snapshot of the objects that a spawn must avoid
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
// relative to the origin (+Y is forward). (%vx, %vy) is the horizontal velocity
// of a vehicle, and 0 for all other objects.
function IDRVehicleSpawn::addBox(%x, %y, %zMin, %zMax, %fx, %fy, %minX, %maxX, %minY, %maxY, %vx, %vy)
{
	%i = $IDR::Scan::Count + 0;
	$IDR::Scan::Count = %i + 1;
	%midX = (%minX + %maxX) / 2.0;
	%midY = (%minY + %maxY) / 2.0;
	%halfX = (%maxX - %minX) / 2.0;
	%halfY = (%maxY - %minY) / 2.0;
	$IDR::Scan::X[%i] = %x;
	$IDR::Scan::Y[%i] = %y;
	$IDR::Scan::CenterX[%i] = %x + %fy * %midX + %fx * %midY;
	$IDR::Scan::CenterY[%i] = %y - %fx * %midX + %fy * %midY;
	$IDR::Scan::HalfX[%i] = %halfX;
	$IDR::Scan::HalfY[%i] = %halfY;
	$IDR::Scan::Radius[%i] = mSqrt(%halfX * %halfX + %halfY * %halfY);
	$IDR::Scan::ZMin[%i] = %zMin;
	$IDR::Scan::ZMax[%i] = %zMax;
	$IDR::Scan::FX[%i] = %fx;
	$IDR::Scan::FY[%i] = %fy;
	$IDR::Scan::VX[%i] = %vx;
	$IDR::Scan::VY[%i] = %vy;
	$IDR::Scan::Speed[%i] = mSqrt(%vx * %vx + %vy * %vy);
	$IDR::Scan::Road[%i] = "";  // see isInPath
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
		%velocity = %obj.getVelocity();
		%vx = getWord(%velocity, 0);
		%vy = getWord(%velocity, 1);
		// The world box has the correct height range also for a tilted vehicle.
		%world = %obj.getWorldBox();
		%zMin = getWord(%world, 2);
		%zMax = getWord(%world, 5);
	}
	else
	{
		%vx = 0;
		%vy = 0;
		%zMin = getWord(%pos, 2) + %minZ;
		%zMax = getWord(%pos, 2) + %maxZ;
	}
	IDRVehicleSpawn::addBox(getWord(%pos, 0), getWord(%pos, 1), %zMin, %zMax, %fx, %fy, %minX, %maxX, %minY, %maxY, %vx, %vy);
}

// Takes a snapshot of the vehicles, the players and the reserved spawn points
// near %center, for testPoint(). %client is the player who spawns, or 0 (a bot).
// The snapshot does not include the body of that player, or their old vehicle if
// the spawn deletes it.
function IDRVehicleSpawn::scan(%client, %center)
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

	$IDR::Scan::Count = 0;
	initContainerRadiusSearch(%center, $IDR::Spawn::ScanRadius, $TypeMasks::VehicleObjectType | $TypeMasks::PlayerObjectType);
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
		IDRVehicleSpawn::addBox(getWord(%point, 0), getWord(%point, 1), %z + $IDR::Spawn::BoxBottom, %z + $IDR::Spawn::BoxTop,
			mCos(%heading), mSin(%heading), -$IDR::Spawn::BoxHalfWidth, $IDR::Spawn::BoxHalfWidth, -$IDR::Spawn::BoxBack, $IDR::Spawn::BoxFront, 0, 0);
	}
	$IDR::Reserve::Count = %kept;
}

// Records a spawn of %vehicle at %point ("x y z heading"), so that the next
// spawns avoid the point.
function IDRVehicleSpawn::reserve(%point, %vehicle)
{
	%i = $IDR::Reserve::Count + 0;
	$IDR::Reserve::Time[%i] = getSimTime();
	$IDR::Reserve::Point[%i] = getWords(%point, 0, 3);
	$IDR::Reserve::Vehicle[%i] = %vehicle;
	$IDR::Reserve::Count = %i + 1;
	// TEMPORARY: the measurements of the spawn stress test
	// (scripts/debug/spawn_stress.cs).
	if (isFunction("IDRStress_onSpawn"))
		call("IDRStress_onSpawn", %point, %vehicle);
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

// Returns "arclen lateral heading" of the point (%x, %y) relative to the
// centerline of the main chain (a positive lateral is to the left). Returns
// "none" if the point is not on the main road. The chain must have two nodes or
// more.
function IDRVehicleSpawn::roadProject(%x, %y)
{
	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	// The nearest chord between two nodes.
	%best = -1;
	for (%i = 0; %i < %count - 1; %i++)
	{
		%p1 = %main.placedAt(%i);
		%p2 = %main.placedAt(%i + 1);
		%cx = %p2.x - %p1.x;
		%cy = %p2.y - %p1.y;
		%len2 = %cx * %cx + %cy * %cy;
		if (%len2 <= 0)
			continue;
		%f = mClampF(((%x - %p1.x) * %cx + (%y - %p1.y) * %cy) / %len2, 0, 1);
		%ex = %p1.x + %cx * %f - %x;
		%ey = %p1.y + %cy * %f - %y;
		%dist2 = %ex * %ex + %ey * %ey;
		if (%best < 0 || %dist2 < %bestDist2)
		{
			%best = %i;
			%bestDist2 = %dist2;
			%t = %f;
		}
	}
	if (%best < 0)
		return "none";

	// Move along the curve toward the point.
	%p1 = %main.placedAt(%best);
	%p2 = %main.placedAt(%best + 1);
	%length = getMax(1, %p2.arclen - %p1.arclen);
	for (%n = 0; %n < 2; %n++)
	{
		%pose = IDRRoad::segmentPose(%best, %t);
		%heading = getWord(%pose, 2);
		%ahead = (%x - getWord(%pose, 0)) * mCos(%heading) + (%y - getWord(%pose, 1)) * mSin(%heading);
		%t = mClampF(%t + %ahead / %length, 0, 1);
	}
	%pose = IDRRoad::segmentPose(%best, %t);
	%heading = getWord(%pose, 2);
	%lateral = (%y - getWord(%pose, 1)) * mCos(%heading) - (%x - getWord(%pose, 0)) * mSin(%heading);
	%width = %p1.width + (%p2.width - %p1.width) * %t;
	if (mAbs(%lateral) > %width / 2.0 + $IDR::Spawn::PathHalfWidth)
		return "none";
	return (%p1.arclen + (%p2.arclen - %p1.arclen) * %t) SPC %lateral SPC %heading;
}

// The path rule. Returns true if the point (%x, %y), at %arclen and lateral
// position %offset of the main road, is directly in front of the moving vehicle
// %i of the snapshot. The look-ahead distance is speed x PathTimeS, but at least
// PathMinDistance. The function tests two paths:
//   1. The straight line in the direction of the velocity.
//   2. The road: the same lateral position, farther along the main road in the
//      direction of travel. The straight line alone is wrong on a curve.
function IDRVehicleSpawn::isInPath(%i, %x, %y, %arclen, %offset)
{
	%speed = $IDR::Scan::Speed[%i];
	if (%speed <= $IDR::Spawn::PathMinSpeed)
		return false;
	%range = getMax(%speed * $IDR::Spawn::PathTimeS, $IDR::Spawn::PathMinDistance);
	%dx = %x - $IDR::Scan::X[%i];
	%dy = %y - $IDR::Scan::Y[%i];
	// Too far for both paths. On a curve, the straight distance between two
	// points on the outer side can be more than the distance along the
	// centerline.
	%reach = %range * 1.5 + $IDR::Spawn::PathHalfWidth;
	if (%dx * %dx + %dy * %dy > %reach * %reach)
		return false;

	%ux = $IDR::Scan::VX[%i] / %speed;
	%uy = $IDR::Scan::VY[%i] / %speed;
	%ahead = %dx * %ux + %dy * %uy;
	if (%ahead > 0 && %ahead <= %range && mAbs(%dx * %uy - %dy * %ux) < $IDR::Spawn::PathHalfWidth)
		return true;

	// Calculate the road position of the vehicle only once for each snapshot.
	if ($IDR::Scan::Road[%i] $= "")
		$IDR::Scan::Road[%i] = IDRVehicleSpawn::roadProject($IDR::Scan::X[%i], $IDR::Scan::Y[%i]);
	%road = $IDR::Scan::Road[%i];
	if (%road $= "none")
		return false;
	%heading = getWord(%road, 2);
	%ahead = %arclen - getWord(%road, 0);
	if (%ux * mCos(%heading) + %uy * mSin(%heading) < 0)
		%ahead = -%ahead;  // the vehicle drives back along the road
	return %ahead > 0 && %ahead <= %range && mAbs(%offset - getWord(%road, 1)) < $IDR::Spawn::PathHalfWidth;
}

// The shared test of a candidate point, for player and bot spawns. (%x, %y) is
// the point, %heading the direction of the new jeep, and %arclen and %offset
// its position on the main road. %rules selects the tests:
//   "road"    only road with no obstacle near it
//   "nopath"  also the occupancy rule
//   "full"    also the path rule
// Call scan() first for "nopath" and "full". Returns the spawn height, or "" if
// the point fails. Sets $IDR::Spawn::SawRoad when the point passes the road and
// obstacle tests.
function IDRVehicleSpawn::testPoint(%x, %y, %heading, %arclen, %offset, %rules)
{
	%z = IDRVehicleSpawn::roadSurfaceZ(%x, %y);
	if (%z $= "" || IDRObstacle_isNear(%x, %y, $IDR::Spawn::ObstacleClearance))
		return "";
	$IDR::Spawn::SawRoad = true;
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
		if (%rules $= "full" && IDRVehicleSpawn::isInPath(%i, %x, %y, %arclen, %offset))
			return "";
	}
	return %z;
}

//-----------------------------------------------------------------------------
// Search for the spawn point of a player
//-----------------------------------------------------------------------------

// Returns the number of lanes at a road node of width %width: the most lanes
// that are LaneSpacing apart and at least EdgeMargin inside the road edges.
function IDRVehicleSpawn::laneCount(%width)
{
	%half = getMax(0, %width / 2.0 - $IDR::Spawn::EdgeMargin);
	return mFloor(2.0 * %half / $IDR::Spawn::LaneSpacing) + 1;
}

// Returns the lateral offset of lane %lane of %count lanes. The lanes have their
// center on the road, and the order is from the center outward (for example, 0,
// -7, +7, or -3.5, +3.5).
function IDRVehicleSpawn::laneOffset(%lane, %count)
{
	if (%count % 2 == 1)
	{
		// lane 0 -> 0, 1 -> -1, 2 -> +1, 3 -> -2, 4 -> +2 ...
		%step = mCeil(%lane / 2);
		if (%lane % 2 == 1)
			%step = -%step;
	}
	else
	{
		// lane 0 -> -0.5, 1 -> +0.5, 2 -> -1.5, 3 -> +1.5 ...
		%step = mFloor(%lane / 2) + 0.5;
		if (%lane % 2 == 0)
			%step = -%step;
	}
	return %step * $IDR::Spawn::LaneSpacing;
}

// Tries all lanes of placed node %index. Returns a spawn point as in
// findSpawnPoint(), or "".
function IDRVehicleSpawn::tryNode(%index, %rules)
{
	%node = $IDR::Road::Main.placedAt(%index);
	%heading = IDRRoad::headingAt(%index);
	%count = IDRVehicleSpawn::laneCount(%node.width);
	for (%n = 0; %n < %count; %n++)
	{
		%lane = ($IDR::Spawn::NextLane + %n) % %count;
		%offset = IDRVehicleSpawn::laneOffset(%lane, %count);
		%xy = IDRMath::pointAtOffset(%node.x, %node.y, %heading, %offset);
		%x = getWord(%xy, 0);
		%y = getWord(%xy, 1);
		%z = IDRVehicleSpawn::testPoint(%x, %y, %heading, %node.arclen, %offset, %rules);
		if (%z !$= "")
			return %x SPC %y SPC %z SPC %heading SPC %node.arclen SPC %lane SPC %offset SPC %index;
	}
	return "";
}

// Returns the fraction of the distance from the leader back to the oldest end of
// the track at which a player spawns. It depends on the number of players in the
// minigame (see config/spawn.cs).
function IDRVehicleSpawn::behindLeaderFraction()
{
	%mg = IDRMinigame();
	%players = isObject(%mg) ? %mg.numMembers : 0;
	%range = getMax(1, $IDR::Spawn::BehindLeaderPlayersMax - $IDR::Spawn::BehindLeaderPlayersMin);
	%t = mClampF((%players - $IDR::Spawn::BehindLeaderPlayersMin) / %range, 0, 1);
	return $IDR::Spawn::BehindLeaderFractionMin + %t * ($IDR::Spawn::BehindLeaderFractionMax - $IDR::Spawn::BehindLeaderFractionMin);
}

// Returns a spawn point for %client as "x y z heading arclen lane offset node"
// (arclen is that of the road node). %rules is as in testPoint(). Returns "" if
// no point near the target arclen passes. This function does not use up a lane:
// only spawnAt() does that.
function IDRVehicleSpawn::findSpawnPoint(%client, %rules)
{
	if (!IDRRoad::isTrackReady())
		return "";

	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	%tail = %main.placedAt(0).arclen;
	%leader = IDRPipeline::leaderArclen();
	// Before a player reaches the first checkpoint, the leader (0) is behind
	// the oldest placed node. In that case, spawn at that node.
	%target = getMax(%tail, %leader - IDRVehicleSpawn::behindLeaderFraction() * (%leader - %tail));
	%best = IDRRoad::nearestNode(%target);

	if (%rules !$= "road")
	{
		%node = %main.placedAt(%best);
		IDRVehicleSpawn::scan(%client, %node.x SPC %node.y SPC $IDR::Grid::RoadTopZ);
	}

	// Try the nearest node first, then its neighbors (best, best+1, best-1,
	// best+2, ...). A gap obstacle, or bricks that are not spawned yet, can
	// leave nothing under a node. A spike or ramp can be on it or too near to
	// it. Vehicles can fill it.
	//
	// Pass 0 uses the nodes up to the leader. A spawn farther ahead can reach a
	// checkpoint and advance the track. Thus, pass 1 uses those nodes only if no
	// node of pass 0 has usable road.
	%limit = getMax(%leader, %main.placedAt(%best).arclen);
	$IDR::Spawn::SawRoad = false;
	for (%pass = 0; %pass <= 1; %pass++)
	{
		for (%k = 0; %k <= 2 * $IDR::Spawn::SearchNodes; %k++)
		{
			%index = %best + IDRMath::outwardStep(%k);
			if (%index < 0 || %index >= %count)
				continue;
			if ((%main.placedAt(%index).arclen > %limit) != %pass)
				continue;

			%point = IDRVehicleSpawn::tryNode(%index, %rules);
			if (%point !$= "")
				return %point;
		}
		if ($IDR::Spawn::SawRoad)
			break;
	}
	return "";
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
	%rot = IDRVehicle::headingRotation(getWord(%point, 3));

	IDRVehicleSpawn::releaseOldVehicle(%client);

	%vehicle = IDRVehicle::create(%pos, getWord(%point, 3), %client.miniGame, IDRVehicleColor::get(%client));
	if (!isObject(%vehicle))
	{
		error("Infinite Death Race: no vehicle for" SPC %client.getPlayerName());
		return 0;
	}
	$IDR::Vehicles.add(%vehicle);
	%vehicle.idrOwner = %client;
	%vehicle.lastDamageClient = %client;
	%client.idrVehicle = %vehicle;
	IDRVehicleSpawn::reserve(%point, %vehicle);
	$IDR::Spawn::NextLane = getWord(%point, 5) + 1;

	IDRSegments::onTeleport(%client);

	%player.inSpawnRoom = 0;
	IDRPlacement::setDistance(%client, getWord(%point, 4));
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
	IDRVehicle::spawnEffect(%vehicle);
	// The player is on the track: no ghosting icon until the next respawn.
	IDRGhostIcon::setOnTrack(%client, true);

	echo("Infinite Death Race: spawned" SPC %client.getPlayerName() SPC "in" SPC %vehicle.getDataBlock().getName() SPC %vehicle SPC "at" SPC %pos SPC "rot" SPC %rot SPC "-- node=" @ getWord(%point, 7) SPC "arclen=" @ getWord(%point, 4) SPC "lane=" @ getWord(%point, 6) SPC "leader=" @ IDRPipeline::leaderArclen() SPC "mounted=" @ (%player.getObjectMount() == %vehicle) SPC "color=" @ %vehicle.color SPC "vehicles=" @ $IDR::Vehicles.getCount());
	return %vehicle;
}

// Deletes every vehicle that this module made. A minigame reset calls this.
function IDRVehicleSpawn::clearAll()
{
	if (!isObject($IDR::Vehicles))
		return;
	%count = $IDR::Vehicles.getCount();
	for (%i = %count - 1; %i >= 0; %i--)
		$IDR::Vehicles.getObject(%i).delete();
	$IDR::Spawn::NextLane = 0;
	$IDR::Reserve::Count = 0;
	echo("Infinite Death Race: IDRVehicleSpawn::clearAll() deleted" SPC %count SPC "vehicle(s).");
}
