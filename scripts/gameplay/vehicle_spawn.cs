//-----------------------------------------------------------------------------
// IDRVehicleSpawn: puts a player on the track in a vehicle.
//
// To find the spawn point, the code first sets a target BEHIND the leader. The
// target is $IDR::Spawn::BehindLeaderFraction of the distance from the leader
// back to the oldest end of the track (see config/spawn.cs). The leader is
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
// Every vehicle that this file makes:
//   - is in the $IDR::Vehicles SimSet, so that a minigame reset can delete all
//     of them (IDRVehicleSpawn::clearAll, which hooks.cs calls).
//   - has .miniGame set. getMiniGameFromObject() reads this field first, so the
//     VehicleDamage rule of the minigame applies to the vehicle.
//   - has .lastDamageClient set to its owner. When lastDamageClient is empty,
//     the vehicle death code of the base game reads
//     %obj.spawnBrick.getGroup().client. A vehicle that a script makes has no
//     spawnBrick.
//
// Players do not spawn on the track. They spawn in the spawn room (see
// scripts/spawn_room/). The wait of the Start Racing event calls spawnAt().
// hooks.cs calls releaseOldVehicle() at every player spawn, and clearAll()
// before a track reset. Only members of the gamemode minigame (IDRMinigame) get a vehicle.
//-----------------------------------------------------------------------------

function IDRVehicleSpawn::init()
{
	if (!isObject($IDR::Vehicles))
		$IDR::Vehicles = new SimSet();
	$IDR::Spawn::NextLane = 0;
	$IDR::Reserve::Count = 0;
}

// Returns true when the road has bricks that can hold a player.
function IDRVehicleSpawn::isTrackReady()
{
	if (!isObject($IDR::Road::Main) || $IDR::Road::Main.placedCount() == 0)
		return false;
	return isObject($IDR::Grid::BrickSet) && $IDR::Grid::BrickSet.getCount() > 0;
}

// Returns the world Z of the road surface under (x, y). Returns "" if no brick
// is there, or if a ramp is there (a player must not spawn on a ramp).
function IDRVehicleSpawn::roadSurfaceZ(%x, %y)
{
	%top = $IDR::Grid::BaseZ * 2.0;  // BaseZ is the height of the brick center
	%start = %x SPC %y SPC (%top + 5.0);
	%end = %x SPC %y SPC -1.0;
	%hit = containerRayCast(%start, %end, $TypeMasks::FxBrickObjectType);
	if (!isObject(getWord(%hit, 0)) || getWord(%hit, 3) > %top + 0.1)
		return "";
	return getWord(%hit, 3);
}

// Returns the direction of travel at placed node %index of the main chain. The
// unit is radians from +X (the same convention as the headings of the path
// generator).
//
// The result is the tangent of the real road curve at the node. It is not the
// chord to the next node. Nodes are 30-70 units apart, so on a curve the chord
// can be far from the tangent. The function uses the same centripetal
// Catmull-Rom spline as IDRChain::sampleSegment. It also uses the same method:
// mAtan of a small step along the spline. sampleSegment gives the brick samples
// their headings in this way. The node is the start (t = 0) of the segment
// [node, node+1]. For the newest node, it is the end (t = 1) of [node-1, node].
// If an outer neighbor is missing, the end point of the segment replaces it, as
// in trySample and finalizeSampling.
function IDRVehicleSpawn::headingAt(%index)
{
	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	if (%count < 2)
		return $IDR::NorthHeading;

	if (%index + 1 < %count)
		return getWord(IDRVehicleSpawn::segmentPose(%index, 0.0), 2);
	return getWord(IDRVehicleSpawn::segmentPose(%index - 1, 1.0), 2);
}

// Returns "x y heading" of the road centerline at spline parameter %t (0 to 1) of
// the segment [node %i1, node %i1 + 1] of the main chain. Both nodes must exist.
// The heading is the direction from %t to a point TangentStep farther. At the end
// of the segment, it is the direction of the last step.
function IDRVehicleSpawn::segmentPose(%i1, %t)
{
	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	%ta = getMin(%t, 1.0 - $IDR::Spawn::TangentStep);
	%tb = %ta + $IDR::Spawn::TangentStep;
	%p1 = %main.placedAt(%i1);
	%p2 = %main.placedAt(%i1 + 1);
	%p0 = (%i1 > 0) ? %main.placedAt(%i1 - 1) : %p1;
	%p3 = (%i1 + 2 < %count) ? %main.placedAt(%i1 + 2) : %p2;

	%knots = IDRMath::centripetalKnots(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y);
	%t0 = getWord(%knots, 0);
	%t1 = getWord(%knots, 1);
	%t2 = getWord(%knots, 2);
	%t3 = getWord(%knots, 3);
	// Relative to p1, for precision (see IDRMath::centripetalEvalRel).
	%pa = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %ta);
	%pb = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %tb);
	%dx = getWord(%pb, 0) - getWord(%pa, 0);
	%dy = getWord(%pb, 1) - getWord(%pa, 1);
	if (%dx == 0 && %dy == 0)
		%heading = mAtan(%p2.y - %p1.y, %p2.x - %p1.x);  // degenerate case: use the chord instead
	else
		%heading = mAtan(%dy, %dx);

	%point = %pa;
	if (%ta != %t)
		%point = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %t);
	return (%p1.x + getWord(%point, 0)) SPC (%p1.y + getWord(%point, 1)) SPC %heading;
}

// Returns "x y heading" of the road centerline at %arclen of the main chain,
// limited to the placed road. Between two nodes, the spline parameter is
// proportional to the arclen. Returns "" if the chain has less than two nodes.
function IDRVehicleSpawn::roadPose(%arclen)
{
	%main = $IDR::Road::Main;
	if (!isObject(%main) || %main.placedCount() < 2)
		return "";
	%count = %main.placedCount();
	for (%i = 0; %i < %count - 2; %i++)
	{
		if (%main.placedAt(%i + 1).arclen > %arclen)
			break;
	}
	%a = %main.placedAt(%i).arclen;
	%b = %main.placedAt(%i + 1).arclen;
	%t = 0;
	if (%b > %a)
		%t = mClampF((%arclen - %a) / (%b - %a), 0, 1);
	return IDRVehicleSpawn::segmentPose(%i, %t);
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

	%vx = 0;
	%vy = 0;
	if (%isVehicle)
	{
		%velocity = %obj.getVelocity();
		%vx = getWord(%velocity, 0);
		%vy = getWord(%velocity, 1);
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
		%pose = IDRVehicleSpawn::segmentPose(%best, %t);
		%heading = getWord(%pose, 2);
		%ahead = (%x - getWord(%pose, 0)) * mCos(%heading) + (%y - getWord(%pose, 1)) * mSin(%heading);
		%t = mClampF(%t + %ahead / %length, 0, 1);
	}
	%pose = IDRVehicleSpawn::segmentPose(%best, %t);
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
	%heading = IDRVehicleSpawn::headingAt(%index);
	%count = IDRVehicleSpawn::laneCount(%node.width);
	for (%n = 0; %n < %count; %n++)
	{
		%lane = ($IDR::Spawn::NextLane + %n) % %count;
		%offset = IDRVehicleSpawn::laneOffset(%lane, %count);
		%x = %node.x - mSin(%heading) * %offset;
		%y = %node.y + mCos(%heading) * %offset;
		%z = IDRVehicleSpawn::testPoint(%x, %y, %heading, %node.arclen, %offset, %rules);
		if (%z !$= "")
			return %x SPC %y SPC %z SPC %heading SPC %node.arclen SPC %lane SPC %offset SPC %index;
	}
	return "";
}

// Returns a spawn point for %client as "x y z heading arclen lane offset node"
// (arclen is that of the road node). %rules is as in testPoint(). Returns "" if
// no point near the target arclen passes. This function does not use up a lane:
// only spawnAt() does that.
function IDRVehicleSpawn::findSpawnPoint(%client, %rules)
{
	if (!IDRVehicleSpawn::isTrackReady())
		return "";

	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	%tail = %main.placedAt(0).arclen;
	%leader = IDRPipeline::leaderArclen();
	// Before a player reaches the first checkpoint, the leader (0) is behind
	// the oldest placed node. In that case, spawn at that node.
	%target = getMax(%tail, %leader - $IDR::Spawn::BehindLeaderFraction * (%leader - %tail));

	// Find the placed node nearest to the target arclen.
	%best = 0;
	%bestDist = -1;
	for (%i = 0; %i < %count; %i++)
	{
		%dist = mAbs(%main.placedAt(%i).arclen - %target);
		if (%bestDist < 0 || %dist < %bestDist)
		{
			%best = %i;
			%bestDist = %dist;
		}
	}

	if (%rules !$= "road")
	{
		%node = %main.placedAt(%best);
		IDRVehicleSpawn::scan(%client, %node.x SPC %node.y SPC ($IDR::Grid::BaseZ * 2.0));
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
			%step = mCeil(%k / 2);
			if (%k % 2 == 0)
				%step = -%step;
			%index = %best + %step;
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

// Returns the axis-angle rotation that turns a vehicle to face %heading
// (radians from +X). At the identity rotation, a vehicle faces +Y.
//
// A positive angle about +Z turns a model CLOCKWISE, seen from above (measured
// for bricks, see the angleID notes in config/bricks.cs). Thus, +Y turned by theta
// faces (sin theta, cos theta). For that to be equal to (cos h, sin h):
// theta = pi/2 - h.
function IDRVehicleSpawn::headingRotation(%heading)
{
	return "0 0 1" SPC IDRMath::wrapAngle($piOver2 - %heading);
}

// Returns a random opaque color from the paint colorset of the server, as
// "r g b a". Unused colorset slots have alpha 0, so the alpha test also skips
// them.
function IDRVehicleSpawn::randomColor()
{
	%count = 0;
	for (%id = 0; %id < 64; %id++)
	{
		%color = getColorIDTable(%id);
		if (getWord(%color, 3) < 1)
			continue;
		%opaque[%count] = %color;
		%count++;
	}
	if (%count == 0)
		return "1 1 1 1";
	return %opaque[getRandom(0, %count - 1)];
}

// Returns the public owner brick for a vehicle that no player owns (a bot
// jeep). Set it as the .spawnBrick of the vehicle. Makes the brick when it does
// not exist (also after /clearallbricks or a server restart deleted it).
//
// Why: the base game finds the owner of a vehicle through
// %vehicle.spawnBrick.getGroup(). When the vehicle explodes and has no
// lastDamageClient, the code reads %obj.spawnBrick.getGroup().client
// (WheeledVehicleData::Damage, Vehicle::finalExplosion). Without a spawnBrick,
// each explosion printed "Unable to find object: '' attempting to call function
// 'getGroup'". This brick is in BrickGroup_888888 (bl_id 888888), the same
// public owner as the road bricks. The base game treats a vehicle with that
// owner as public.
//
// The brick is a plain brick, not a "VehicleSpawn" brick. Thus, when the
// vehicle dies, fxDTSBrick::spawnVehicle (which the base game calls on the
// spawnBrick) does nothing. The vehicle has its own .miniGame, and
// getMiniGameFromObject reads that first. Thus, the brick does not change the
// minigame of the vehicle.
//
// The brick is not planted. It does not render, collide or take raycasts.
// Measured 2026-11-28: no client gets a ghost of it, a jeep with it explodes
// with no console warning, and the road pruning (which uses only
// $IDR::Grid::BrickSet) never deletes it.
function IDRVehicleSpawn::publicOwnerBrick()
{
	if (isObject($IDR::Spawn::PublicOwner))
		return $IDR::Spawn::PublicOwner;

	%brick = new fxDTSBrick()
	{
		client = $IDR::Grid::ClientID;
		dataBlock = $IDR::Spawn::PublicOwnerDatablock;
		colorID = 0;
		scale = "1 1 1";
		stackBL_ID = $IDR::Grid::ClientID;
	};
	if (!isObject(%brick))
	{
		error("Infinite Deathrace: IDRVehicleSpawn::publicOwnerBrick() -- could not make the brick (datablock" SPC $IDR::Spawn::PublicOwnerDatablock @ ")");
		return 0;
	}
	BrickGroup_888888.add(%brick);
	%brick.setTransform($IDR::Spawn::PublicOwnerPosition SPC "1 0 0 0");
	%brick.setRendering(0);
	%brick.setColliding(0);
	%brick.setRaycasting(0);
	$IDR::Spawn::PublicOwner = %brick;
	echo("Infinite Deathrace: made the public vehicle owner brick" SPC %brick SPC "in" SPC %brick.getGroup().getName());
	return %brick;
}

// Shows the spawn effect at %vehicle: the same projectile, at the same point, as
// when a vehicle spawn brick of the base game makes a vehicle
// (fxDTSBrick::spawnVehicle). The effect is a puff of particles around the
// vehicle, with a sound. Player and bot spawns both use it.
function IDRVehicleSpawn::spawnEffect(%vehicle)
{
	%data = $IDR::Spawn::EffectProjectile;
	if (!isObject(%vehicle) || !isObject(%data))
		return;
	%p = new Projectile()
	{
		dataBlock = %data;
		initialVelocity = "0 0 0";
		initialPosition = %vehicle.getWorldBoxCenter();
		sourceObject = %vehicle;
		sourceSlot = 0;
	};
	if (!isObject(%p))
		return;
	// The explosion of the projectile takes the scale of the projectile.
	%scale = $IDR::Spawn::EffectScale;
	%p.setScale(%scale SPC %scale SPC %scale);
	MissionCleanup.add(%p);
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

// Returns true if %client is in the gamemode minigame.
function IDRVehicleSpawn::isMember(%client)
{
	%mg = IDRMinigame();
	return isObject(%mg) && %client.miniGame == %mg;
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
		echo("Infinite Deathrace: IDRVehicleSpawn::spawnClient(" @ %client.getPlayerName() @ ") -- no free spawn point.");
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
	if (!IDRVehicleSpawn::isMember(%client))
	{
		// A player who left the minigame can still own an empty vehicle.
		IDRVehicleSpawn::releaseOldVehicle(%client);
		return 0;
	}

	%player = %client.player;
	if (!isObject(%player))
	{
		error("Infinite Deathrace: IDRVehicleSpawn::spawnAt(" @ %client.getPlayerName() @ ") -- no player body.");
		return 0;
	}
	%pos = getWords(%point, 0, 2);
	%rot = IDRVehicleSpawn::headingRotation(getWord(%point, 3));

	IDRVehicleSpawn::releaseOldVehicle(%client);

	%dataBlock = $IDR::Spawn::VehicleDatablock;
	if (!isObject(%dataBlock))
	{
		error("Infinite Deathrace: vehicle datablock" SPC %dataBlock SPC "does not exist. Is Vehicle_Jeep enabled?");
		return 0;
	}

	// As in GameConnection::createPlayer: make the object with no current quota
	// object, then restore the quota object.
	//
	// Do NOT set a "client" field on the vehicle. WheeledVehicleData::onCollision
	// in the base game returns immediately when %obj.client is the client of the
	// player that touches the vehicle. Thus, with that field, the owner can never
	// get in again after they get out. The owner is in .idrOwner instead.
	%oldQuotaObject = getCurrentQuotaObject();
	if (isObject(%oldQuotaObject))
		clearCurrentQuotaObject();
	%vehicle = new WheeledVehicle()
	{
		dataBlock = %dataBlock;
		initialPosition = %pos;
	};
	if (isObject(%oldQuotaObject))
		setCurrentQuotaObject(%oldQuotaObject);

	if (!isObject(%vehicle))
	{
		error("Infinite Deathrace: failed to create vehicle" SPC %dataBlock SPC "for" SPC %client.getPlayerName());
		return 0;
	}
	MissionCleanup.add(%vehicle);
	$IDR::Vehicles.add(%vehicle);

	// These are the same calls as in fxDTSBrick::colorVehicle in the base game.
	%vehicle.color = IDRVehicleSpawn::randomColor();
	%vehicle.setNodeColor("ALL", %vehicle.color);

	%vehicle.setTransform(%pos SPC %rot);
	%vehicle.setVelocity("0 0 0");
	%vehicle.idrOwner = %client;
	%vehicle.lastDamageClient = %client;
	%vehicle.miniGame = %client.miniGame;
	%client.idrVehicle = %vehicle;
	IDRVehicleSpawn::reserve(%point, %vehicle);
	$IDR::Spawn::NextLane = getWord(%point, 5) + 1;

	IDRSegments::onTeleport(%client);

	%player.inSpawnRoom = 0;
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
	IDRVehicleSpawn::spawnEffect(%vehicle);
	// The player is on the track: no ghosting icon until the next respawn.
	IDRGhostIcon::setOnTrack(%client, true);

	echo("Infinite Deathrace: spawned" SPC %client.getPlayerName() SPC "in" SPC %dataBlock SPC %vehicle SPC "at" SPC %pos SPC "rot" SPC %rot SPC "-- node=" @ getWord(%point, 7) SPC "arclen=" @ getWord(%point, 4) SPC "lane=" @ getWord(%point, 6) SPC "leader=" @ IDRPipeline::leaderArclen() SPC "mounted=" @ (%player.getObjectMount() == %vehicle) SPC "color=" @ %vehicle.color SPC "vehicles=" @ $IDR::Vehicles.getCount());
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
	echo("Infinite Deathrace: IDRVehicleSpawn::clearAll() deleted" SPC %count SPC "vehicle(s).");
}
