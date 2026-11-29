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
// centerline. The code puts players who spawn at the same node in different
// lanes across the road.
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
// Hooks: hooks.cs calls spawnClient() at every player spawn and respawn
// (the onPlayerSpawn method of the Slayer game mode). It calls clearAll()
// before a track reset and placeAllMembers() after it. Only members of the
// gamemode minigame (IDRMinigame) get a vehicle.
//-----------------------------------------------------------------------------

function IDRVehicleSpawn::init()
{
	if (!isObject($IDR::Vehicles))
		$IDR::Vehicles = new SimSet();
	$IDR::Spawn::NextLane = 0;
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
		return mAtan(%p2.y - %p1.y, %p2.x - %p1.x);  // degenerate case: use the chord instead
	return mAtan(%dy, %dx);
}

// Returns the lateral offset for the next player. The offsets cycle through
// LaneCount lanes with their center on the road (for example, 0, -7, +7 for 3
// lanes).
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

// Returns "x y z heading" for the next spawn. Returns "" when no placed node
// near the target arclen has a brick under it and is clear of spikes, ramps and holes.
function IDRVehicleSpawn::findSpawnPoint()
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

	// Try the nearest node first, then its neighbors (best, best+1, best-1,
	// best+2, ...). A gap obstacle, or bricks that are not spawned yet, can
	// leave nothing under a node. A spike or ramp can be on it or too near to it.
	%lane = $IDR::Spawn::NextLane;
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

		// Move sideways into a lane, if the lane also has road and is clear of
		// spikes, ramps and holes.
		$IDR::Spawn::NextLane = %lane;  // a rejected node does not use up a lane
		%offset = IDRVehicleSpawn::nextLaneOffset(%node.width);
		if (%offset != 0)
		{
			%laneX = %x - mSin(%heading) * %offset;
			%laneY = %y + mCos(%heading) * %offset;
			%laneZ = IDRVehicleSpawn::roadSurfaceZ(%laneX, %laneY);
			if (%laneZ !$= "" && !IDRObstacle_isNear(%laneX, %laneY, $IDR::Spawn::ObstacleClearance))
			{
				%x = %laneX;
				%y = %laneY;
				%z = %laneZ;
			}
		}
		if (IDRObstacle_isNear(%x, %y, $IDR::Spawn::ObstacleClearance))
			continue;

		echo("Infinite Deathrace: spawn point node" SPC %index @ "/" @ %count SPC "arclen=" @ %node.arclen SPC "target=" @ %target SPC "tail=" @ %tail SPC "leader=" @ %leader SPC "lane=" @ %offset);
		return %x SPC %y SPC (%z + $IDR::Spawn::HeightAboveRoad) SPC %heading;
	}

	error("Infinite Deathrace: IDRVehicleSpawn::findSpawnPoint() found no clear road near node" SPC %best SPC "(target arclen" SPC %target @ ")");
	return "";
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

// Puts the current player body of %client in a new vehicle on the track. This
// is only for members of the gamemode minigame. Returns the vehicle, or 0 if the
// function cannot do this.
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

	IDRSegments::onTeleport(%client);

	// First move the body to the vehicle. Then seat it as the driver (mount
	// node 0). Armor::onMount gives the client control of the vehicle.
	if (%player.isMounted())
		%player.unmount();
	%player.setTransform(%pos SPC %rot);
	%player.setVelocity("0 0 0");
	%vehicle.mountObject(%player, 0);
	IDRVehicleSpawn::spawnEffect(%vehicle);

	echo("Infinite Deathrace: spawned" SPC %client.getPlayerName() SPC "in" SPC %dataBlock SPC %vehicle SPC "at" SPC %pos SPC "rot" SPC %rot SPC "-- mounted=" @ (%player.getObjectMount() == %vehicle) SPC "color=" @ %vehicle.color SPC "vehicles=" @ $IDR::Vehicles.getCount());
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
	echo("Infinite Deathrace: IDRVehicleSpawn::clearAll() deleted" SPC %count SPC "vehicle(s).");
}

// After a reset, puts every member of the gamemode minigame on the new track. A
// member with no body gets one. The onPlayerSpawn method of the game mode
// (hooks.cs) then calls spawnClient for that member.
function IDRVehicleSpawn::placeAllMembers()
{
	%mg = IDRMinigame();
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
