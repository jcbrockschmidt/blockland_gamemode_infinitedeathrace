//-----------------------------------------------------------------------------
// IDRVehicleSpawn -- puts a player on the track in a vehicle.
//
// The spawn point is the main chain's placed control node nearest to a point
// BEHIND the leader: $IDR::Spawn::BehindLeaderFraction of the way from the
// leader (IDRPipeline::leaderArclen, the start of the furthest-reached
// section) back to the oldest end of the track (see config.cs). All road
// behind the leader is already reached, so a (re)spawn never triggers a
// checkpoint and never advances the track. The road spline passes through
// every control node, so a node is always on the road's centerline. Players
// spawned at the same node are spread across the road in lanes.
//
// Every vehicle made here:
//   - is in the $IDR::Vehicles SimSet, so a minigame reset can delete them
//     all (IDRVehicleSpawn::clearAll, called from hooks.cs);
//   - has .miniGame set, which getMiniGameFromObject() reads first, so the
//     minigame's VehicleDamage rule applies to it;
//   - has .lastDamageClient set to its owner. The base game's vehicle death
//     code reads %obj.spawnBrick.getGroup().client when lastDamageClient is
//     empty, and a script-made vehicle has no spawnBrick.
//
// Hooks: hooks.cs calls spawnClient() after every GameConnection::spawnPlayer
// (spawn and respawn), and clearAll()/placeAllMembers() around a reset.
// Only members of the default minigame get a vehicle.
//-----------------------------------------------------------------------------

function IDRVehicleSpawn::init()
{
	if (!isObject($IDR::Vehicles))
		$IDR::Vehicles = new SimSet();
	$IDR::Spawn::NextLane = 0;
}

// True once the road has bricks a player can be put on.
function IDRVehicleSpawn::isTrackReady()
{
	if (!isObject($IDR::Road::Main) || $IDR::Road::Main.placedCount() == 0)
		return false;
	return isObject($IDR::Grid::BrickSet) && $IDR::Grid::BrickSet.getCount() > 0;
}

// World Z of the road surface under (x, y), or "" if no brick is there.
function IDRVehicleSpawn::roadSurfaceZ(%x, %y)
{
	%top = $IDR::Grid::BaseZ * 2.0;  // BaseZ is the brick's center height
	%start = %x SPC %y SPC (%top + 5.0);
	%end = %x SPC %y SPC -1.0;
	%hit = containerRayCast(%start, %end, $TypeMasks::FxBrickObjectType);
	if (!isObject(getWord(%hit, 0)))
		return "";
	return getWord(%hit, 3);
}

// Direction of travel at placed node %index of the main chain, in radians
// from +X (the same convention as the path generator's headings).
//
// This is the tangent of the road's real curve at the node, not the chord to
// the next node (nodes are 30-70 units apart, so on a curve the chord can be
// far off). It uses the same centripetal Catmull-Rom spline and the same
// mAtan of a small step along it as IDRChain::sampleSegment, which gives the
// brick samples their headings. The node is the start (t = 0) of the
// segment [node, node+1]; at the newest node, the end (t = 1) of
// [node-1, node]. A missing outer neighbor is replaced by the segment's own
// end point, as trySample/finalizeSampling do.
function IDRVehicleSpawn::headingAt(%index)
{
	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	if (%count < 2)
		return $IDR::NorthHeading;

	if (%index + 1 < %count)
	{
		%i1 = %index;
		%ta = 0.0;
		%tb = $IDR::Spawn::TangentStep;
	}
	else
	{
		%i1 = %index - 1;
		%ta = 1.0 - $IDR::Spawn::TangentStep;
		%tb = 1.0;
	}
	%p1 = %main.placedAt(%i1);
	%p2 = %main.placedAt(%i1 + 1);
	%p0 = (%i1 > 0) ? %main.placedAt(%i1 - 1) : %p1;
	%p3 = (%i1 + 2 < %count) ? %main.placedAt(%i1 + 2) : %p2;

	%knots = IDRMath::centripetalKnots(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y);
	%t0 = getWord(%knots, 0);
	%t1 = getWord(%knots, 1);
	%t2 = getWord(%knots, 2);
	%t3 = getWord(%knots, 3);
	%pa = IDRMath::centripetalEval(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %ta);
	%pb = IDRMath::centripetalEval(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %tb);
	%dx = getWord(%pb, 0) - getWord(%pa, 0);
	%dy = getWord(%pb, 1) - getWord(%pa, 1);
	if (%dx == 0 && %dy == 0)
		return mAtan(%p2.y - %p1.y, %p2.x - %p1.x);  // degenerate -- fall back to the chord
	return mAtan(%dy, %dx);
}

// Lateral offset for the next player, cycling through LaneCount lanes
// centered on the road (e.g. 0, -7, +7 for 3 lanes).
function IDRVehicleSpawn::nextLaneOffset(%width)
{
	%lane = $IDR::Spawn::NextLane % $IDR::Spawn::LaneCount;
	$IDR::Spawn::NextLane++;
	// lane 0 -> 0, 1 -> -1, 2 -> +1, 3 -> -2, 4 -> +2 ...
	%step = mCeil(%lane / 2);
	if (%lane % 2 == 1)
		%step = -%step;
	%offset = %step * $IDR::Spawn::LaneSpacing;

	%limit = getMax(0, %width / 2.0 - $IDR::Spawn::EdgeMargin);
	if (%offset > %limit)
		%offset = %limit;
	if (%offset < -%limit)
		%offset = -%limit;
	return %offset;
}

// "x y z heading" for the next spawn, or "" when no placed node near the
// target arclen has a brick under it.
function IDRVehicleSpawn::findSpawnPoint()
{
	if (!IDRVehicleSpawn::isTrackReady())
		return "";

	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	%tail = %main.placedAt(0).arclen;
	%leader = IDRPipeline::leaderArclen();
	// Before the first reach the leader (0) is behind the oldest placed node:
	// spawn at that node.
	%target = getMax(%tail, %leader - $IDR::Spawn::BehindLeaderFraction * (%leader - %tail));

	// Placed node nearest to the target arclen.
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

	// Try the nearest node first, then its neighbors (best, best+1, best-1,
	// best+2, ...) -- a gap obstacle or not-yet-spawned bricks can leave a
	// node with nothing under it.
	for (%k = 0; %k <= 2 * $IDR::Spawn::SearchNodes; %k++)
	{
		%step = mCeil(%k / 2);
		if (%k % 2 == 0)
			%step = -%step;
		%index = %best + %step;
		if (%index < 0 || %index >= %count)
			continue;

		%node = %main.placedAt(%index);
		%z = IDRVehicleSpawn::roadSurfaceZ(%node.x, %node.y);
		if (%z $= "")
			continue;

		%heading = IDRVehicleSpawn::headingAt(%index);
		%x = %node.x;
		%y = %node.y;

		// Move sideways into a lane, if there is road there too.
		%offset = IDRVehicleSpawn::nextLaneOffset(%node.width);
		if (%offset != 0)
		{
			%laneX = %x - mSin(%heading) * %offset;
			%laneY = %y + mCos(%heading) * %offset;
			%laneZ = IDRVehicleSpawn::roadSurfaceZ(%laneX, %laneY);
			if (%laneZ !$= "")
			{
				%x = %laneX;
				%y = %laneY;
				%z = %laneZ;
			}
		}

		echo("Infinite Deathrace: spawn point node" SPC %index @ "/" @ %count SPC "arclen=" @ %node.arclen SPC "target=" @ %target SPC "tail=" @ %tail SPC "leader=" @ %leader SPC "lane=" @ %offset);
		return %x SPC %y SPC (%z + $IDR::Spawn::HeightAboveRoad) SPC %heading;
	}

	error("Infinite Deathrace: IDRVehicleSpawn::findSpawnPoint() found no brick near node" SPC %best SPC "(target arclen" SPC %target @ ")");
	return "";
}

// Axis-angle rotation that turns a vehicle (which faces +Y at identity) to
// face %heading (radians from +X).
//
// A positive angle about +Z turns a model CLOCKWISE seen from above
// (measured for bricks, see config.cs's angleID notes), so +Y turned by
// theta faces (sin theta, cos theta). For that to equal (cos h, sin h):
// theta = pi/2 - h.
function IDRVehicleSpawn::headingRotation(%heading)
{
	return "0 0 1" SPC IDRMath::wrapAngle($piOver2 - %heading);
}

// A random opaque color from the server's paint colorset, as "r g b a".
// Unused colorset slots have alpha 0, so the alpha test also skips them.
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

// Deletes %client's previous spawned vehicle if nobody else is in it.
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

// True if %client is in the default minigame.
function IDRVehicleSpawn::isMember(%client)
{
	return isObject($DefaultMiniGame) && %client.miniGame == $DefaultMiniGame;
}

// Puts %client's existing player body in a new vehicle on the track.
// Only for members of the default minigame.
// Returns the vehicle, or 0 if it could not.
function IDRVehicleSpawn::spawnClient(%client)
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
		error("Infinite Deathrace: IDRVehicleSpawn::spawnClient(" @ %client.getPlayerName() @ ") -- no player body.");
		return 0;
	}

	%point = IDRVehicleSpawn::findSpawnPoint();
	if (%point $= "")
	{
		error("Infinite Deathrace: IDRVehicleSpawn::spawnClient(" @ %client.getPlayerName() @ ") -- no spawn point (track not ready?).");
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

	// Same as GameConnection::createPlayer: make the object with no quota
	// object current, then restore it.
	%oldQuotaObject = getCurrentQuotaObject();
	if (isObject(%oldQuotaObject))
		clearCurrentQuotaObject();
	%vehicle = new WheeledVehicle()
	{
		dataBlock = %dataBlock;
		client = %client;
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

	// Same calls as fxDTSBrick::colorVehicle in the base game.
	%vehicle.color = IDRVehicleSpawn::randomColor();
	%vehicle.setNodeColor("ALL", %vehicle.color);

	%vehicle.setTransform(%pos SPC %rot);
	%vehicle.setVelocity("0 0 0");
	%vehicle.idrOwner = %client;
	%vehicle.lastDamageClient = %client;
	%vehicle.miniGame = %client.miniGame;
	%client.idrVehicle = %vehicle;

	// Move the body to the vehicle first, then seat it as the driver
	// (mount node 0). Armor::onMount gives the client control of the
	// vehicle.
	if (%player.isMounted())
		%player.unmount();
	%player.setTransform(%pos SPC %rot);
	%player.setVelocity("0 0 0");
	%vehicle.mountObject(%player, 0);

	echo("Infinite Deathrace: spawned" SPC %client.getPlayerName() SPC "in" SPC %dataBlock SPC %vehicle SPC "at" SPC %pos SPC "rot" SPC %rot SPC "-- mounted=" @ (%player.getObjectMount() == %vehicle) SPC "color=" @ %vehicle.color SPC "vehicles=" @ $IDR::Vehicles.getCount());
	return %vehicle;
}

// Deletes every vehicle this module made. Called on minigame reset.
function IDRVehicleSpawn::clearAll()
{
	if (!isObject($IDR::Vehicles))
		return;
	%count = $IDR::Vehicles.getCount();
	for (%i = %count - 1; %i >= 0; %i--)
		$IDR::Vehicles.getObject(%i).delete();
	$IDR::Spawn::NextLane = 0;
	echo("Infinite Deathrace: IDRVehicleSpawn::clearAll() deleted" SPC %count SPC "vehicle(s).");
}

// After a reset: put every member of the default minigame on the new track.
// A member with no body gets one; GameConnection::spawnPlayer (hooks.cs)
// then calls spawnClient for it.
function IDRVehicleSpawn::placeAllMembers()
{
	%mg = $DefaultMiniGame;
	if (!isObject(%mg))
		return;
	for (%i = 0; %i < %mg.numMembers; %i++)
	{
		%client = %mg.member[%i];
		if (!isObject(%client))
			continue;
		if (isObject(%client.player))
			IDRVehicleSpawn::spawnClient(%client);
		else
			%client.spawnPlayer();
	}
}
