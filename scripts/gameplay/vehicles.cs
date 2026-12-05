//-----------------------------------------------------------------------------
// IDRVehicle: helpers for the vehicles that this add-on makes and for vehicles in
// general. Player spawns (vehicle_spawn.cs), bots (bots.cs), walkers, ammo
// piles, paint, hazards and scoring use them.
//-----------------------------------------------------------------------------

// Returns the axis-angle rotation that turns a vehicle to face %heading
// (radians from +X). At the identity rotation, a vehicle faces +Y.
//
// A positive angle about +Z turns a model CLOCKWISE, seen from above (measured
// for bricks, see the angleID notes in config/bricks.cs). Thus, +Y turned by theta
// faces (sin theta, cos theta). For that to be equal to (cos h, sin h):
// theta = pi/2 - h.
function IDRVehicle::headingRotation(%heading)
{
	return "0 0 1" SPC IDRMath::wrapAngle($piOver2 - %heading);
}

// Returns a random opaque color from the paint colorset of the server, as
// "r g b a". Unused colorset slots have alpha 0, so the alpha test also skips
// them.
function IDRVehicle::randomColor()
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

// Makes a stationary vehicle of $IDR::Spawn::VehicleDatablock at %pos ("x y z"),
// facing %heading, for the minigame %miniGame. %color is "r g b a". If it is
// empty, the vehicle gets a random color. Returns the vehicle, or 0 if it cannot
// make it.
//
// .miniGame: getMiniGameFromObject() reads this field first, so the
// VehicleDamage rule of the minigame applies to the vehicle.
//
// Do NOT set a "client" field on the vehicle. WheeledVehicleData::onCollision in
// the base game returns immediately when %obj.client is the client of the player
// that touches the vehicle. Thus, with that field, the owner could never get in
// again after they get out.
function IDRVehicle::create(%pos, %heading, %miniGame, %color)
{
	%dataBlock = $IDR::Spawn::VehicleDatablock;
	if (!isObject(%dataBlock))
	{
		error("Infinite Death Race: vehicle datablock" SPC %dataBlock SPC "does not exist. Is Vehicle_NewJeep enabled?");
		return 0;
	}

	// As in GameConnection::createPlayer: no current quota object.
	%oldQuota = IDRQuota::suspend();
	%vehicle = new WheeledVehicle()
	{
		dataBlock = %dataBlock;
		initialPosition = %pos;
	};
	IDRQuota::restore(%oldQuota);
	if (!isObject(%vehicle))
	{
		error("Infinite Death Race: failed to create vehicle" SPC %dataBlock);
		return 0;
	}
	MissionCleanup.add(%vehicle);

	// These are the same calls as in fxDTSBrick::colorVehicle in the base game.
	if (%color $= "")
		%color = IDRVehicle::randomColor();
	%vehicle.color = %color;
	%vehicle.setNodeColor("ALL", %vehicle.color);
	%vehicle.setTransform(%pos SPC IDRVehicle::headingRotation(%heading));
	%vehicle.setVelocity("0 0 0");
	%vehicle.miniGame = %miniGame;
	IDRCredit::trackVehicle(%vehicle);
	return %vehicle;
}

// Shows the spawn effect at %vehicle: the same projectile, at the same point, as
// when a vehicle spawn brick of the base game makes a vehicle
// (fxDTSBrick::spawnVehicle). The effect is a puff of particles around the
// vehicle, with a sound.
function IDRVehicle::spawnEffect(%vehicle)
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

// Returns the health that %vehicle had when it spawned (a bot jeep spawns with a
// part of the health of its datablock). The first damage call records it in
// .idrStartHealth (scoring/combat.cs). Before that, it is the health now.
function IDRVehicle::startHealth(%vehicle)
{
	if (%vehicle.idrStartHealth !$= "")
		return %vehicle.idrStartHealth;
	return %vehicle.getDataBlock().maxDamage - %vehicle.getDamageLevel();
}

// Returns the player and bot bodies on %vehicle (space-separated).
function IDRVehicle::riders(%vehicle)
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
function IDRVehicle::publicOwnerBrick()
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
		error("Infinite Death Race: IDRVehicle::publicOwnerBrick() -- could not make the brick (datablock" SPC $IDR::Spawn::PublicOwnerDatablock @ ")");
		return 0;
	}
	BrickGroup_888888.add(%brick);
	%brick.setTransform($IDR::Spawn::PublicOwnerPosition SPC "1 0 0 0");
	%brick.setRendering(0);
	%brick.setColliding(0);
	%brick.setRaycasting(0);
	$IDR::Spawn::PublicOwner = %brick;
	echo("Infinite Death Race: made the public vehicle owner brick" SPC %brick SPC "in" SPC %brick.getGroup().getName());
	return %brick;
}
