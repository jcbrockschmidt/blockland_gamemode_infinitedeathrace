//-----------------------------------------------------------------------------
// IDRPickups: the code that all pickup items share. All values are in
// config/pickups.cs.
//
// The kinds (each has its own file):
//   "AmmoPile"  gameplay/ammo_pile.cs       ammo for players
//   "Health"    gameplay/health_pickup.cs   health for players
//   "Repair"    gameplay/repair_pickup.cs   health for a vehicle
//   "Gun"       gameplay/gun_pickup.cs      a random gun of the shop (it has no
//                                           datablock of its own: the item has
//                                           the field idrKind)
//
// A kind registers itself with IDRPickups::register() and defines two plain
// global functions (call() with a "Namespace::Function" string is not reliable
// here):
//   - IDRPickup_<Kind>_takeOnFoot(%item, %player): the player walked into the
//     item. Returns true if the item had an effect (then it is used up).
//   - IDRPickup_<Kind>_takeByVehicle(%item, %vehicle): a vehicle touches the
//     item. Returns true if it had an effect.
// IDRPickups::takeByRiders() is a helper for a kind that acts on each player
// in the vehicle. It needs IDRPickup_<Kind>_needs(%player) and
// IDRPickup_<Kind>_give(%player).
//
//   - A player on foot walks into a pickup (IDRPickups::onPickup).
//   - A vehicle drives through a pickup. A poll finds this (IDRPickups::pollOnce).
//     It runs while a pickup exists.
//   - Bots never take a pickup. A vehicle with only bots does not touch pickups.
//
// TRACK PICKUPS: generation_loop.cs calls plan() for each new checkpoint. A
// pickup appears when the checkpoint is armed (its bricks exist). It disappears
// when it is used up, or with its checkpoint (road prune, reset). Each kind has
// its own spacing along the road. A section gets one pickup at most.
//
// DEATH DROP: a member or a bot who dies drops a random pickup (and the gun in
// the hand, see gun_pickup.cs), and so does a
// vehicle of the gamemode minigame that is destroyed. The pickup is not thrown:
// it appears as a static pickup on the brick under the body or the vehicle. If
// no brick is under it (water or ground), nothing appears. The player drop
// replaces the ammo drop of Weapon_AEBase (Player::AEDumpAmmo).
//
// A pickup is a static item on top of a brick, so none is in the water. It is
// deleted if no brick is under it any more (a road prune).
//
// Pickups that the script makes have no name. A pickup on a brick (wrench item)
// respawns as other brick items do, and shows its name.
//-----------------------------------------------------------------------------

// The set of all pickups, and its poll. Globals and global schedules stay after
// a server stop and start in the same game process, and this file runs again at
// every server start.
cancel($IDR::Pickup::PollSchedule);
$IDR::Pickup::PollSchedule = 0;
$IDR::Pickup::KindCount = 0;

// Registers a kind. %datablock is the name of its ItemData, %displayName the
// name that a pickup on a brick shows.
function IDRPickups::register(%kind, %datablock, %displayName)
{
	for (%i = 0; %i < $IDR::Pickup::KindCount; %i++)
	{
		if ($IDR::Pickup::Kind[%i] $= %kind)
			return;
	}
	$IDR::Pickup::Kind[$IDR::Pickup::KindCount] = %kind;
	$IDR::Pickup::KindCount++;
	// A kind with no datablock of its own ("") uses other datablocks (see "Gun").
	if (%datablock !$= "")
		$IDR::Pickup::KindOfDatablock[%datablock] = %kind;
	$IDR::Pickup::Datablock[%kind] = %datablock;
	$IDR::Pickup::DisplayName[%kind] = %displayName;
}

function IDRPickups::set()
{
	if (!isObject($IDR::Pickup::Set))
		$IDR::Pickup::Set = new SimSet();
	return $IDR::Pickup::Set;
}

// Returns the kind of the pickup %item.
function IDRPickups::kindOf(%item)
{
	if (%item.idrKind !$= "")
		return %item.idrKind;
	return $IDR::Pickup::KindOfDatablock[%item.getDataBlock().getName()];
}

// Returns the size of the kind %kind (its config value).
function IDRPickups::scaleOf(%kind)
{
	if (%kind $= "Health")
		return $IDR::Health::Scale;
	if (%kind $= "Repair")
		return $IDR::Repair::Scale;
	if (%kind $= "Gun")
		return $IDR::Gun::Scale;
	return 1;
}

// Returns the extra height above the road of a pickup of the kind %kind.
function IDRPickups::heightOffset(%kind)
{
	if (%kind $= "Gun")
		return $IDR::Gun::HeightOffset;  // the code fits the box on top of this
	return $IDR::Pickup::Datablock[%kind].idrHeightOffset;
}

// Returns the datablock for a new pickup of the kind %kind. A kind with no
// datablock of its own picks one (a random gun), or "" if it has none.
function IDRPickups::datablockFor(%kind)
{
	if (%kind $= "Gun")
		return IDRGunPickups::randomDatablock();
	return $IDR::Pickup::Datablock[%kind];
}

// Call from the onAdd of the ItemData of a kind.
function IDRPickups::onAdd(%obj)
{
	%obj.rotate = true;
	%scale = IDRPickups::scaleOf(IDRPickups::kindOf(%obj));
	if (%scale != 1)
		%obj.setScale(%scale SPC %scale SPC %scale);
	// The brick of a brick item is not set yet.
	schedule(0, %obj, "IDRPickupShowName", %obj);
	IDRPickups::set().add(%obj);
	if (!isEventPending($IDR::Pickup::PollSchedule))
		$IDR::Pickup::PollSchedule = schedule($IDR::Pickup::PollMS, 0, "IDRPickupTick");
}

// A plain name, so that schedule() can call it. Only a pickup on a brick (wrench
// item) shows its name.
function IDRPickupShowName(%item)
{
	if (!isObject(%item) || !isObject(%item.spawnBrick))
		return;
	%item.setShapeName($IDR::Pickup::DisplayName[IDRPickups::kindOf(%item)]);
	%item.setShapeNameDistance($IDR::Pickup::NameDistance);
}

// Returns "brick z" for the highest brick surface under the point %pos, or "" if
// no brick is there (only ground or water).
function IDRPickups::brickBelow(%pos)
{
	%x = getWord(%pos, 0);
	%y = getWord(%pos, 1);
	%hit = containerRayCast(%x SPC %y SPC (getWord(%pos, 2) + 0.5), %x SPC %y SPC -1.0, $TypeMasks::FxBrickObjectType);
	if (!isObject(getWord(%hit, 0)))
		return "";
	return getWord(%hit, 0) SPC getWord(%hit, 3);
}

// Makes a static pickup of the kind %kind at %pos for the gamemode minigame.
// %datablock is optional: a kind with no datablock of its own (a gun) uses it, and
// picks a random one if it is empty. Returns the item, or 0.
function IDRPickups::newItem(%kind, %pos, %datablock)
{
	if (%datablock $= "")
		%datablock = IDRPickups::datablockFor(%kind);
	if (%datablock $= "")
	{
		error("Infinite Death Race: IDRPickups::newItem() -- no datablock for a" SPC %kind SPC "pickup");
		return 0;
	}
	// As in IDRVehicle::create: no current quota object.
	%oldQuota = IDRQuota::suspend();
	%item = new Item()
	{
		dataBlock = %datablock;
		idrKind = %kind;
		position = %pos;
		static = true;
		canPickup = true;
		minigame = IDRMinigame();
		bl_id = $IDR::Grid::ClientID;
	};
	IDRQuota::restore(%oldQuota);
	if (!isObject(%item))
	{
		error("Infinite Death Race: IDRPickups::newItem() -- could not make a" SPC %kind SPC "pickup at" SPC %pos);
		return 0;
	}
	MissionCleanup.add(%item);
	// A kind with no datablock of its own has no onAdd that does this.
	if ($IDR::Pickup::Datablock[%kind] $= "")
		IDRPickups::onAdd(%item);
	return %item;
}

// Makes a static pickup on top of the brick under %pos (%datablock: see newItem).
// Returns the item, or 0 if no brick is there.
function IDRPickups::createOnBrick(%kind, %pos, %datablock)
{
	%below = IDRPickups::brickBelow(%pos);
	if (%below $= "")
		return 0;
	%surface = getWord(%below, 1) + $IDR::Pickup::HeightAboveRoad;
	%item = IDRPickups::newItem(%kind, getWords(%pos, 0, 1) SPC (%surface + IDRPickups::heightOffset(%kind)), %datablock);
	if (!%item)
		return 0;
	%item.idrBrick = getWord(%below, 0);
	// A kind with no datablock of its own (a gun) has models of many heights.
	if ($IDR::Pickup::Datablock[%kind] $= "")
		IDRPickups::restOnSurface(%item, %surface);
	return %item;
}

// Moves the pickup %item up or down, so that the lowest point of its box (with
// its scale) is at the height %surface.
function IDRPickups::restOnSurface(%item, %surface)
{
	%lift = %surface - getWord(%item.getWorldBox(), 2);
	if (mAbs(%lift) < 0.01)
		return;
	%pos = %item.getPosition();
	%item.setTransform(getWords(%pos, 0, 1) SPC (getWord(%pos, 2) + %lift));
}

// Deletes every track pickup that has no brick under it any more.
function IDRPickups::removeUnsupported()
{
	// Backward, because a removal moves the last element into the removed slot.
	%set = IDRPickups::set();
	for (%i = %set.getCount() - 1; %i >= 0; %i--)
	{
		%item = %set.getObject(%i);
		if (%item.idrBrick $= "" || isObject(%item.idrBrick))
			continue;
		%below = IDRPickups::brickBelow(%item.getPosition());
		if (%below !$= "")
			%item.idrBrick = getWord(%below, 0);
		else
			%item.delete();
	}
}

// Deletes every pickup that is not on a brick.
function IDRPickups::clearAll()
{
	%set = IDRPickups::set();
	%count = 0;
	for (%i = %set.getCount() - 1; %i >= 0; %i--)
	{
		%item = %set.getObject(%i);
		if (isObject(%item.spawnBrick))
			continue;
		%item.delete();
		%count++;
	}
	echo("Infinite Death Race: IDRPickups::clearAll() deleted" SPC %count SPC "pickup(s).");
}

//-----------------------------------------------------------------------------
// Give and take
//-----------------------------------------------------------------------------

// Returns true if %player can take the pickup %item now. A pickup on a brick
// follows the item rules of the minigame. A pickup that the script made is for
// all members (the kinds test membership).
function IDRPickups::canTake(%item, %player)
{
	if (!%item.canPickup)
		return false;
	return !isObject(%item.spawnBrick) || miniGameCanUse(%player, %item) == 1;
}

// Plays the sound of the item, and removes the pickup %item after a pickup. A
// pickup on a brick respawns.
function IDRPickups::consume(%item)
{
	// The sound of the item, if its datablock names one (idrPickupSound).
	%sound = %item.getDataBlock().idrPickupSound;
	if (isObject(%sound))
		serverPlay3D(%sound, %item.getPosition());
	if (isObject(%item.spawnBrick) && %item.static)
	{
		%item.respawn();
		return;
	}
	%item.canPickup = false;
	IDRPickups::set().remove(%item);
	%item.schedule(0, delete);
}

// Returns true if %player is a living member of the gamemode minigame (a bot is
// not).
function IDRPickups::isLiveMember(%player)
{
	return isObject(%player.client) && IDRMinigame::isMember(%player.client) && %player.getState() !$= "Dead";
}

// A player on foot walked into the pickup %item. A player in a vehicle gets
// nothing here: the poll handles all players of a vehicle together. Returns true
// if the pickup was used.
function IDRPickups::onPickup(%item, %player)
{
	%mount = %player.getObjectMount();
	if (isObject(%mount) && (%mount.getType() & $TypeMasks::VehicleObjectType))
		return false;
	%kind = IDRPickups::kindOf(%item);
	if (!IDRPickups::isLiveMember(%player) || !IDRPickups::canTake(%item, %player))
		return false;
	if (!call("IDRPickup_" @ %kind @ "_takeOnFoot", %item, %player))
		return false;
	echo("Infinite Death Race:" SPC %player.client.getPlayerName() SPC "took" SPC %kind SPC "pickup" SPC %item SPC "on foot");
	IDRPickups::consume(%item);
	return true;
}

// Helper for a kind that acts on each player: if at least one player in
// %vehicle needs the pickup %item, gives it to every player in %vehicle. Returns
// true if at least one player got something.
function IDRPickups::takeByRiders(%item, %vehicle, %kind)
{
	%riders = IDRVehicle::riders(%vehicle);
	%count = getWordCount(%riders);
	%needed = false;
	for (%i = 0; %i < %count; %i++)
	{
		%rider = getWord(%riders, %i);
		if (IDRPickups::isLiveMember(%rider) && IDRPickups::canTake(%item, %rider) && call("IDRPickup_" @ %kind @ "_needs", %rider))
			%needed = true;
	}
	if (!%needed)
		return false;
	%taken = 0;
	for (%i = 0; %i < %count; %i++)
	{
		%rider = getWord(%riders, %i);
		if (IDRPickups::isLiveMember(%rider) && IDRPickups::canTake(%item, %rider) && call("IDRPickup_" @ %kind @ "_give", %rider))
			%taken++;
	}
	return %taken > 0;
}

//-----------------------------------------------------------------------------
// Pickup from a vehicle
//-----------------------------------------------------------------------------

// Returns true if the point %pos is inside the box of %vehicle, made larger by
// TouchRadius. The test uses the horizontal heading of the vehicle, and the
// height range of its world box.
function IDRPickups::touches(%vehicle, %pos)
{
	%radius = $IDR::Pickup::TouchRadius;
	%world = %vehicle.getWorldBox();
	%z = getWord(%pos, 2);
	if (%z < getWord(%world, 2) - %radius || %z > getWord(%world, 5) + %radius)
		return false;

	%forward = %vehicle.getForwardVector();
	%fx = getWord(%forward, 0);
	%fy = getWord(%forward, 1);
	%len = mSqrt(%fx * %fx + %fy * %fy);
	// A vehicle that stands on its nose or its tail has no heading: use north.
	if (%len < 0.5)
	{
		%fx = 0;
		%fy = 1;
		%len = 1;
	}
	%fx = %fx / %len;
	%fy = %fy / %len;

	%origin = %vehicle.getPosition();
	%dx = getWord(%pos, 0) - getWord(%origin, 0);
	%dy = getWord(%pos, 1) - getWord(%origin, 1);
	%right = %dx * %fy - %dy * %fx;
	%ahead = %dx * %fx + %dy * %fy;
	%box = %vehicle.getObjectBox();
	%scale = %vehicle.getScale();
	return %right >= getWord(%box, 0) * getWord(%scale, 0) - %radius
		&& %right <= getWord(%box, 3) * getWord(%scale, 0) + %radius
		&& %ahead >= getWord(%box, 1) * getWord(%scale, 1) - %radius
		&& %ahead <= getWord(%box, 4) * getWord(%scale, 1) + %radius;
}

// Lets %vehicle take the pickup %item, if it has an effect. Returns true if it
// did (the pickup is then used up).
function IDRPickups::takeByVehicle(%item, %vehicle)
{
	%kind = IDRPickups::kindOf(%item);
	if (!call("IDRPickup_" @ %kind @ "_takeByVehicle", %item, %vehicle))
		return false;
	echo("Infinite Death Race: vehicle" SPC %vehicle SPC "took" SPC %kind SPC "pickup" SPC %item);
	IDRPickups::consume(%item);
	return true;
}

// One poll: tests every pickup against every vehicle that holds a member.
function IDRPickups::pollOnce()
{
	%vehicleCount = 0;
	%clientCount = ClientGroup.getCount();
	for (%c = 0; %c < %clientCount; %c++)
	{
		%client = ClientGroup.getObject(%c);
		%player = %client.player;
		if (!IDRMinigame::isMember(%client) || !isObject(%player) || %player.getState() $= "Dead")
			continue;
		%vehicle = %player.getObjectMount();
		if (!isObject(%vehicle) || !(%vehicle.getType() & $TypeMasks::VehicleObjectType) || %seen[%vehicle])
			continue;
		// A wreck takes nothing, also not its own drop.
		if (%vehicle.getDamageState() !$= "Enabled")
			continue;
		%seen[%vehicle] = true;
		%vehicles[%vehicleCount] = %vehicle;
		%vehicleCount++;
	}
	if (%vehicleCount == 0)
		return;

	// Backward, because a removal moves the last element into the removed slot.
	%set = IDRPickups::set();
	for (%i = %set.getCount() - 1; %i >= 0; %i--)
	{
		%item = %set.getObject(%i);
		%pos = %item.getPosition();
		for (%v = 0; %v < %vehicleCount; %v++)
		{
			if (IDRPickups::touches(%vehicles[%v], %pos) && IDRPickups::takeByVehicle(%item, %vehicles[%v]))
				break;
		}
	}
}

// A plain name (no namespace), so that schedule() can call it. The poll stops
// when no pickup exists. IDRPickups::onAdd starts it again.
function IDRPickupTick()
{
	cancel($IDR::Pickup::PollSchedule);
	$IDR::Pickup::PollSchedule = 0;
	if (IDRPickups::set().getCount() == 0)
		return;
	IDRPickups::removeUnsupported();
	IDRPickups::pollOnce();
	$IDR::Pickup::PollSchedule = schedule($IDR::Pickup::PollMS, 0, "IDRPickupTick");
}

//-----------------------------------------------------------------------------
// Track pickups
//-----------------------------------------------------------------------------

function IDRPickups::spacing(%kind)
{
	return IDRMath::randRange($IDR::Pickup::SpacingMin[%kind], $IDR::Pickup::SpacingMax[%kind]);
}

// Decides if the section of checkpoint %cp gets a pickup, and where. %p2 is the
// end node of the segment, and %sample a road sample near its middle, as
// "x y heading width arclen". Each chain keeps the arclen of the next pickup of
// each kind. A kind that is due waits for the next section if this section has
// an obstacle, or has a pickup of another kind already.
function IDRPickups::plan(%chain, %cp, %p2, %sample)
{
	if (%sample $= "")
		return;
	%arclen = getWord(%sample, 4);
	for (%k = 0; %k < $IDR::Pickup::KindCount; %k++)
	{
		%kind = $IDR::Pickup::Kind[%k];
		if (!$IDR::Pickup::TrackEnabled[%kind])
			continue;
		if (%chain.idrNextPickup[%kind] $= "")
			%chain.idrNextPickup[%kind] = %arclen + IDRPickups::spacing(%kind);
		if (%arclen < %chain.idrNextPickup[%kind] || %p2.obstacleType !$= "" || %cp.idrPickupPoint !$= "")
			continue;

		%half = getMax(0, getWord(%sample, 3) / 2.0 - $IDR::Pickup::EdgeMargin);
		%cp.idrPickupKind = %kind;
		%cp.idrPickupPoint = IDRMath::pointAtOffset(getWord(%sample, 0), getWord(%sample, 1), getWord(%sample, 2), IDRMath::randRange(-%half, %half));
		%chain.idrNextPickup[%kind] = %arclen + IDRPickups::spacing(%kind);
	}
}

// Checkpoint listener: the road of the section exists.
function IDRPickups_onArmed(%cp)
{
	if (%cp.idrPickupPoint $= "")
		return;
	%kind = %cp.idrPickupKind;
	%x = getWord(%cp.idrPickupPoint, 0);
	%y = getWord(%cp.idrPickupPoint, 1);
	%z = IDRVehicleSpawn::roadSurfaceZ(%x, %y);
	if (%z $= "" || IDRObstacle_isNear(%x, %y, $IDR::Pickup::ObstacleClearance))
	{
		echo("Infinite Death Race: no" SPC %kind SPC "pickup at" SPC %x SPC %y SPC "-- no free road there");
		return;
	}
	%cp.idrPickup = IDRPickups::createOnBrick(%kind, %x SPC %y SPC %z);
	echo("Infinite Death Race:" SPC %kind SPC "pickup" SPC %cp.idrPickup SPC "at" SPC %x SPC %y SPC %z SPC "section=" @ %cp.sectionId);
}

// Checkpoint listener: a prune removes the section.
function IDRPickups_onRemoved(%cp)
{
	if (isObject(%cp.idrPickup))
		%cp.idrPickup.delete();
}

// Checkpoint listener: a reset removes the full track.
function IDRPickups_onCleared()
{
	IDRPickups::clearAll();
}

IDRCheckpoints::addListener("IDRPickups");

//-----------------------------------------------------------------------------
// Death drop
//-----------------------------------------------------------------------------

// Returns a random kind, by the DropWeight of each kind, or "" if all weights
// are 0.
function IDRPickups::randomKind()
{
	%total = 0;
	for (%k = 0; %k < $IDR::Pickup::KindCount; %k++)
		%total += getMax(0, $IDR::Pickup::DropWeight[$IDR::Pickup::Kind[%k]]);
	if (%total <= 0)
		return "";
	%roll = getRandom() * %total;
	for (%k = 0; %k < $IDR::Pickup::KindCount; %k++)
	{
		%kind = $IDR::Pickup::Kind[%k];
		%weight = getMax(0, $IDR::Pickup::DropWeight[%kind]);
		if (%weight > 0 && %roll < %weight)
			return %kind;
		%roll -= %weight;
	}
	// A rounding error: the last kind with a weight.
	for (%k = $IDR::Pickup::KindCount - 1; %k >= 0; %k--)
	{
		if ($IDR::Pickup::DropWeight[$IDR::Pickup::Kind[%k]] > 0)
			return $IDR::Pickup::Kind[%k];
	}
	return "";
}

// If DropLifetimeMS is more than 0, makes the pickup %item go away after that
// time, with the fade of a dropped item of the base game.
function IDRPickups::applyDropLifetime(%item)
{
	if ($IDR::Pickup::DropLifetimeMS <= 0)
		return;
	// Item::schedulePop of the base game fades the item and deletes it. It reads
	// its time from a global.
	%oldPopTime = $Game::Item::PopTime;
	$Game::Item::PopTime = $IDR::Pickup::DropLifetimeMS;
	%item.schedulePop();
	$Game::Item::PopTime = %oldPopTime;
}

// Puts a static pickup of a random kind on the track under %pos, for the body or
// vehicle %source, if the chance %chance (0 to 100) says so. A player can take it
// at once. If no brick is under %pos (water or ground), nothing is made. If
// DropLifetimeMS is more than 0, the pickup is gone after that time, with the
// fade of a dropped item of the base game. Returns the item, or 0.
function IDRPickups::drop(%pos, %source, %chance)
{
	if (getRandom() * 100 >= %chance)
		return 0;
	%kind = IDRPickups::randomKind();
	if (%kind $= "")
		return 0;
	%item = IDRPickups::createOnBrick(%kind, %pos);
	if (!%item)
	{
		echo("Infinite Death Race:" SPC %source.getClassName() SPC %source SPC "dropped no" SPC %kind SPC "pickup -- no brick under" SPC %pos);
		return 0;
	}
	IDRPickups::applyDropLifetime(%item);
	echo("Infinite Death Race:" SPC %source.getClassName() SPC %source SPC "dropped" SPC %kind SPC "pickup" SPC %item SPC "at" SPC %item.getPosition());
	return %item;
}

// Returns true if the pickup drop applies to the body %player, in place of the
// ammo drop of AEBase: a member of the gamemode minigame, or a bot.
function IDRPickups::replacesDrop(%player)
{
	if (%player.idrDeathHandled || %player.isIDRBot)
		return true;
	return isObject(%player.client) && IDRMinigame::isMember(%player.client);
}

// %player died. Drops one pickup, at most once for each body.
function IDRPickups::onDeath(%player)
{
	if (%player.idrDeathHandled || !IDRPickups::replacesDrop(%player))
		return;
	%player.idrDeathHandled = true;
	if (%player.inSpawnRoom)
		return;

	IDRPickups::drop(%player.getHackPosition(), %player, $IDR::Pickup::DropChanceDeath);
	// The gun in the hand.
	IDRGunPickups::dropHeld(%player);
}

// %vehicle was destroyed. Drops one pickup, at most once for each vehicle.
function IDRPickups::onVehicleDeath(%vehicle)
{
	if (%vehicle.idrDeathHandled || !IDRMinigame() || %vehicle.miniGame != IDRMinigame())
		return;
	%vehicle.idrDeathHandled = true;
	IDRPickups::drop(%vehicle.getWorldBoxCenter(), %vehicle, $IDR::Pickup::DropChanceVehicle);
}

package IDRPickups
{
	function Armor::onDisabled(%data, %obj, %state)
	{
		if (isObject(%obj))
			IDRPickups::onDeath(%obj);
		return Parent::onDisabled(%data, %obj, %state);
	}

	// The destruction of a vehicle: the damage state changes from "Enabled". The
	// final explosion follows after the burn time.
	function WheeledVehicleData::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType)
	{
		Parent::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType);
		if (isObject(%obj) && %obj.getDamageState() !$= "Enabled")
			IDRPickups::onVehicleDeath(%obj);
	}

	// Weapon_AEBase calls this at a death and at the removal of a body.
	function Player::AEDumpAmmo(%player)
	{
		if (IDRPickups::replacesDrop(%player))
			return;
		return Parent::AEDumpAmmo(%player);
	}
};
activatePackage(IDRPickups);
