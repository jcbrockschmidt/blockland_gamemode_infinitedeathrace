//-----------------------------------------------------------------------------
// IDRAmmoPiles: the ammo pile item. All values are in config/ammo.cs.
//
// A pile gives reserve ammo of every AEBase ammo type, and charges for the
// grenades that a player carries. Only members of the gamemode minigame get ammo.
// A pile is taken only if a player needs it (see IDRAmmoPiles::needs): ammo for
// a type that no carried weapon uses is not a need.
//
//   - A player on foot walks into a pile (IDRAmmoPileItem::onPickup).
//   - A vehicle drives through a pile: if at least one player in it needs the
//     pile, every player in it gets the full amount. A poll finds this (IDRAmmoPiles::pollOnce). It runs while a pile exists.
//   - Bots never take a pile. A vehicle with only bots does not touch piles.
//
// TRACK PILES: generation_loop.cs calls plan() for each new checkpoint. The pile
// appears when the checkpoint is armed (its bricks exist). It disappears when a
// player takes it, or with its checkpoint (road prune, reset).
//
// DEATH DROP: a member or a bot who dies drops a pile, and so does a vehicle of
// the gamemode minigame that is destroyed. The pile is not thrown: it appears as
// a static pile on the brick under the body or the vehicle, as a track pile does.
// If no brick is under it (water or ground), no pile appears. The player drop
// replaces the ammo drop of Weapon_AEBase (Player::AEDumpAmmo).
//
// A track pile or a drop is a static item on top of a brick, so no pile is in the
// water. It is deleted if no brick is under it any more (a road prune).
//
// Track piles and drops have no name. A pile on a brick (wrench item) respawns as
// other brick items do, and shows its name.
//
// The model and the textures are from Tier+Tactical (see README.md).
//-----------------------------------------------------------------------------

datablock ItemData(IDRAmmoPileItem)
{
	category = "Item";
	shapeFile = "Add-Ons/Gamemode_Infinite_Death_Race/shapes/ammo_pile/ammo_pile.dts";
	mass = 1;
	density = 0.2;
	elasticity = 0.2;
	friction = 0.6;
	emap = true;
	rotate = true;
	uiName = "IDR Ammo Pile";
	doColorShift = false;
	colorShiftColor = "0.471 0.471 0.471 1.000";
	canDrop = false;
};

// The set of all piles, and its poll. Globals and global schedules stay after a
// server stop and start in the same game process, and this file runs again at
// every server start.
cancel($IDR::AmmoPile::PollSchedule);
$IDR::AmmoPile::PollSchedule = 0;

function IDRAmmoPiles::set()
{
	if (!isObject($IDR::AmmoPile::Set))
		$IDR::AmmoPile::Set = new SimSet();
	return $IDR::AmmoPile::Set;
}

function IDRAmmoPileItem::onAdd(%this, %obj)
{
	Parent::onAdd(%this, %obj);
	%obj.rotate = true;
	// The brick of a brick item is not set yet.
	schedule(0, %obj, "IDRAmmoPileShowName", %obj);
	IDRAmmoPiles::set().add(%obj);
	if (!isEventPending($IDR::AmmoPile::PollSchedule))
		$IDR::AmmoPile::PollSchedule = schedule($IDR::AmmoPile::PollMS, 0, "IDRAmmoPileTick");
}

// A plain name, so that schedule() can call it. Only a pile on a brick (wrench
// item) shows its name.
function IDRAmmoPileShowName(%item)
{
	if (!isObject(%item) || !isObject(%item.spawnBrick))
		return;
	%item.setShapeName("Ammo Pile");
	%item.setShapeNameDistance($IDR::AmmoPile::NameDistance);
}

// Returns "brick z" for the highest brick surface under the point %pos, or "" if
// no brick is there (only ground or water).
function IDRAmmoPiles::brickBelow(%pos)
{
	%x = getWord(%pos, 0);
	%y = getWord(%pos, 1);
	%hit = containerRayCast(%x SPC %y SPC (getWord(%pos, 2) + 0.5), %x SPC %y SPC -1.0, $TypeMasks::FxBrickObjectType);
	if (!isObject(getWord(%hit, 0)))
		return "";
	return getWord(%hit, 0) SPC getWord(%hit, 3);
}

// Makes a static pile (it does not move) at %pos for the gamemode minigame.
// Returns the item, or 0.
function IDRAmmoPiles::newItem(%pos)
{
	// As in IDRVehicle::create: no current quota object.
	%oldQuota = IDRQuota::suspend();
	%item = new Item()
	{
		dataBlock = IDRAmmoPileItem;
		position = %pos;
		static = true;
		canPickup = true;
		minigame = IDRMinigame();
		bl_id = $IDR::Grid::ClientID;
	};
	IDRQuota::restore(%oldQuota);
	if (!isObject(%item))
	{
		error("Infinite Death Race: IDRAmmoPiles::newItem() -- could not make a pile at" SPC %pos);
		return 0;
	}
	MissionCleanup.add(%item);
	return %item;
}

// Makes a static pile on top of the brick under %pos. Returns the item, or 0 if no
// brick is there.
function IDRAmmoPiles::createOnBrick(%pos)
{
	%below = IDRAmmoPiles::brickBelow(%pos);
	if (%below $= "")
		return 0;
	%item = IDRAmmoPiles::newItem(getWords(%pos, 0, 1) SPC (getWord(%below, 1) + $IDR::AmmoPile::HeightAboveRoad));
	if (%item)
		%item.idrBrick = getWord(%below, 0);
	return %item;
}

// Puts a static pile on the track under %pos, for the body or vehicle %source, as
// a track pile. A player can take it at once. If no brick is under %pos (water or
// ground), no pile is made. If DropLifetimeMS is more than 0, the pile is gone
// after that time, with the fade of a dropped item of the base game. Returns the
// item, or 0.
function IDRAmmoPiles::drop(%pos, %source)
{
	%item = IDRAmmoPiles::createOnBrick(%pos);
	if (!%item)
	{
		echo("Infinite Death Race:" SPC %source.getClassName() SPC %source SPC "dropped no ammo pile -- no brick under" SPC %pos);
		return 0;
	}
	if ($IDR::AmmoPile::DropLifetimeMS > 0)
	{
		// Item::schedulePop of the base game fades the item and deletes it. It
		// reads its time from a global.
		%oldPopTime = $Game::Item::PopTime;
		$Game::Item::PopTime = $IDR::AmmoPile::DropLifetimeMS;
		%item.schedulePop();
		$Game::Item::PopTime = %oldPopTime;
	}
	echo("Infinite Death Race:" SPC %source.getClassName() SPC %source SPC "dropped ammo pile" SPC %item SPC "at" SPC %item.getPosition());
	return %item;
}

// Deletes every track pile that has no brick under it any more.
function IDRAmmoPiles::removeUnsupported()
{
	// Backward, because a removal moves the last element into the removed slot.
	%set = IDRAmmoPiles::set();
	for (%i = %set.getCount() - 1; %i >= 0; %i--)
	{
		%item = %set.getObject(%i);
		if (%item.idrBrick $= "" || isObject(%item.idrBrick))
			continue;
		%below = IDRAmmoPiles::brickBelow(%item.getPosition());
		if (%below !$= "")
			%item.idrBrick = getWord(%below, 0);
		else
			%item.delete();
	}
}

//-----------------------------------------------------------------------------
// Give and take
//-----------------------------------------------------------------------------

// Returns the number of rounds of the ammo datablock %type that one pile gives.
function IDRAmmoPiles::rounds(%type)
{
	%rounds = $IDR::AmmoPile::Rounds[%type.getName()];
	if (%rounds $= "")
		%rounds = mCeil(%type.AERefill * $IDR::AmmoPile::DefaultRefills);
	return %rounds;
}

// Returns true if a weapon or grenade that %player carries is not full, and a
// pile gives ammo for it. A gun with unlimited ammo needs nothing.
function IDRAmmoPiles::needs(%player)
{
	%slots = %player.getDatablock().maxTools;
	for (%i = 0; %i < %slots; %i++)
	{
		%data = %player.tool[%i];
		if (!isObject(%data))
			continue;
		if (IDRInventory::usesCharges(%data))
		{
			if ($IDR::AmmoPile::GrenadeCharges > 0 && IDRInventory::charges(%player, %i) < %data.image.weaponReserveMax)
				return true;
			continue;
		}
		if (!$Pref::AEBase::ReserveAmmo || %player.AEInfReserve || !isObject(%data.AEType))
			continue;
		// The main ammo type "", then each word of AEAmmoTypes.
		%typeCount = getWordCount(%data.AEAmmoTypes);
		for (%t = -1; %t < %typeCount; %t++)
		{
			%word = "";
			if (%t >= 0)
				%word = getWord(%data.AEAmmoTypes, %t);
			if (%data.AENoReserve[%word] || !isObject(%data.AEType[%word]))
				continue;
			%type = %data.AEType[%word].getID();
			if (IDRAmmoPiles::rounds(%type) > 0 && %player.AEReserve[%type] < %type.AEMax)
				return true;
		}
	}
	return false;
}

// Gives the content of one pile to %player. Returns true if the player got
// something.
function IDRAmmoPiles::give(%player)
{
	%client = %player.client;
	if (!isObject(%client) || !IDRMinigame::isMember(%client) || %player.getState() $= "Dead")
		return false;
	%changed = false;

	// AEAmmoSet has every loaded ammo type, and the "all ammo" item.
	if ($Pref::AEBase::ReserveAmmo && isObject(AEAmmoSet))
	{
		%count = AEAmmoSet.getCount();
		for (%i = 0; %i < %count; %i++)
		{
			%type = AEAmmoSet.getObject(%i);
			if (%type.AEAmmo $= "ALL")
				continue;
			%old = %player.AEReserve[%type] + 0;
			%new = getMin(%old + IDRAmmoPiles::rounds(%type), %type.AEMax);
			if (%new <= %old)
				continue;
			%player.AEReserve[%type] = %new;
			%changed = true;
		}
	}

	%slots = %player.getDatablock().maxTools;
	for (%i = 0; %i < %slots; %i++)
	{
		%data = %player.tool[%i];
		if (!isObject(%data) || !IDRInventory::usesCharges(%data))
			continue;
		%old = IDRInventory::charges(%player, %i);
		%new = getMin(%old + $IDR::AmmoPile::GrenadeCharges, %data.image.weaponReserveMax);
		if (%new <= %old)
			continue;
		%player.weaponCharges[%i] = %new;
		%changed = true;
	}

	if (%changed)
		%player.AENotifyAmmo(1);  // the pickup sound and the ammo display of AEBase
	return %changed;
}

// Returns true if %player can take the pile %item now. A pile on a brick follows
// the item rules of the minigame. A pile that the script made is for all members
// (see give()).
function IDRAmmoPiles::canTake(%item, %player)
{
	if (!%item.canPickup)
		return false;
	return !isObject(%item.spawnBrick) || miniGameCanUse(%player, %item) == 1;
}

// Removes the pile %item after a pickup. A pile on a brick respawns.
function IDRAmmoPiles::consume(%item)
{
	if (isObject(%item.spawnBrick) && %item.static)
	{
		%item.respawn();
		return;
	}
	%item.canPickup = false;
	IDRAmmoPiles::set().remove(%item);
	%item.schedule(0, delete);
}

// A player on foot walked into a pile. A player in a vehicle gets nothing here:
// the poll handles all players of a vehicle together.
function IDRAmmoPileItem::onPickup(%this, %obj, %player, %amount)
{
	%mount = %player.getObjectMount();
	if (isObject(%mount) && (%mount.getType() & $TypeMasks::VehicleObjectType))
		return false;
	if (!IDRAmmoPiles::canTake(%obj, %player) || !IDRAmmoPiles::needs(%player) || !IDRAmmoPiles::give(%player))
		return false;
	echo("Infinite Death Race:" SPC %player.client.getPlayerName() SPC "took ammo pile" SPC %obj SPC "on foot");
	IDRAmmoPiles::consume(%obj);
	return true;
}

//-----------------------------------------------------------------------------
// Pickup from a vehicle
//-----------------------------------------------------------------------------

// Returns true if the point %pos is inside the box of %vehicle, made larger by
// TouchRadius. The test uses the horizontal heading of the vehicle, and the
// height range of its world box.
function IDRAmmoPiles::touches(%vehicle, %pos)
{
	%radius = $IDR::AmmoPile::TouchRadius;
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

// If at least one player in %vehicle needs the pile %item, gives it to every
// player in %vehicle and removes it. Returns true if it did.
function IDRAmmoPiles::takeByVehicle(%item, %vehicle)
{
	%riders = IDRVehicle::riders(%vehicle);
	%count = getWordCount(%riders);
	%needed = false;
	for (%i = 0; %i < %count; %i++)
	{
		%rider = getWord(%riders, %i);
		if (IDRAmmoPiles::canTake(%item, %rider) && IDRAmmoPiles::needs(%rider))
			%needed = true;
	}
	if (!%needed)
		return false;
	%taken = 0;
	for (%i = 0; %i < %count; %i++)
	{
		%rider = getWord(%riders, %i);
		if (IDRAmmoPiles::canTake(%item, %rider) && IDRAmmoPiles::give(%rider))
			%taken++;
	}
	if (%taken == 0)
		return false;
	echo("Infinite Death Race: vehicle" SPC %vehicle SPC "took ammo pile" SPC %item @ ", players=" @ %taken);
	IDRAmmoPiles::consume(%item);
	return true;
}

// One poll: tests every pile against every vehicle that holds a member.
function IDRAmmoPiles::pollOnce()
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
	%set = IDRAmmoPiles::set();
	for (%i = %set.getCount() - 1; %i >= 0; %i--)
	{
		%item = %set.getObject(%i);
		%pos = %item.getPosition();
		for (%v = 0; %v < %vehicleCount; %v++)
		{
			if (IDRAmmoPiles::touches(%vehicles[%v], %pos) && IDRAmmoPiles::takeByVehicle(%item, %vehicles[%v]))
				break;
		}
	}
}

// A plain name (no namespace), so that schedule() can call it. The poll stops
// when no pile exists. IDRAmmoPileItem::onAdd starts it again.
function IDRAmmoPileTick()
{
	cancel($IDR::AmmoPile::PollSchedule);
	$IDR::AmmoPile::PollSchedule = 0;
	if (IDRAmmoPiles::set().getCount() == 0)
		return;
	IDRAmmoPiles::removeUnsupported();
	IDRAmmoPiles::pollOnce();
	$IDR::AmmoPile::PollSchedule = schedule($IDR::AmmoPile::PollMS, 0, "IDRAmmoPileTick");
}

// Deletes every pile that is not on a brick.
function IDRAmmoPiles::clearAll()
{
	%set = IDRAmmoPiles::set();
	%count = 0;
	for (%i = %set.getCount() - 1; %i >= 0; %i--)
	{
		%item = %set.getObject(%i);
		if (isObject(%item.spawnBrick))
			continue;
		%item.delete();
		%count++;
	}
	echo("Infinite Death Race: IDRAmmoPiles::clearAll() deleted" SPC %count SPC "pile(s).");
}

//-----------------------------------------------------------------------------
// Track piles
//-----------------------------------------------------------------------------

function IDRAmmoPiles::spacing()
{
	return IDRMath::randRange($IDR::AmmoPile::SpacingMin, $IDR::AmmoPile::SpacingMax);
}

// Decides if the section of checkpoint %cp gets a pile, and where. %p2 is the
// end node of the segment, and %sample a road sample near its middle, as
// "x y heading width arclen". Each chain keeps the arclen of its next pile.
function IDRAmmoPiles::plan(%chain, %cp, %p2, %sample)
{
	if (!$IDR::AmmoPile::TrackEnabled || %sample $= "")
		return;
	%arclen = getWord(%sample, 4);
	if (%chain.idrNextPile $= "")
		%chain.idrNextPile = %arclen + IDRAmmoPiles::spacing();
	// A section with an obstacle gets no pile: the next section gets it.
	if (%arclen < %chain.idrNextPile || %p2.obstacleType !$= "")
		return;

	%half = getMax(0, getWord(%sample, 3) / 2.0 - $IDR::AmmoPile::EdgeMargin);
	%cp.idrPilePoint = IDRMath::pointAtOffset(getWord(%sample, 0), getWord(%sample, 1), getWord(%sample, 2), IDRMath::randRange(-%half, %half));
	%chain.idrNextPile = %arclen + IDRAmmoPiles::spacing();
}

// Checkpoint listener: the road of the section exists.
function IDRAmmoPiles_onArmed(%cp)
{
	if (%cp.idrPilePoint $= "")
		return;
	%x = getWord(%cp.idrPilePoint, 0);
	%y = getWord(%cp.idrPilePoint, 1);
	%z = IDRVehicleSpawn::roadSurfaceZ(%x, %y);
	if (%z $= "" || IDRObstacle_isNear(%x, %y, $IDR::AmmoPile::ObstacleClearance))
	{
		echo("Infinite Death Race: no ammo pile at" SPC %x SPC %y SPC "-- no free road there");
		return;
	}
	%cp.idrPile = IDRAmmoPiles::createOnBrick(%x SPC %y SPC %z);
	echo("Infinite Death Race: ammo pile" SPC %cp.idrPile SPC "at" SPC %x SPC %y SPC %z SPC "section=" @ %cp.sectionId);
}

// Checkpoint listener: a prune removes the section.
function IDRAmmoPiles_onRemoved(%cp)
{
	if (isObject(%cp.idrPile))
		%cp.idrPile.delete();
}

// Checkpoint listener: a reset removes the full track.
function IDRAmmoPiles_onCleared()
{
	IDRAmmoPiles::clearAll();
}

IDRCheckpoints::addListener("IDRAmmoPiles");

//-----------------------------------------------------------------------------
// Death drop
//-----------------------------------------------------------------------------

// Returns true if the ammo pile drop applies to the body %player, in place of
// the ammo drop of AEBase: a member of the gamemode minigame, or a bot.
function IDRAmmoPiles::replacesDrop(%player)
{
	if (%player.idrDeathHandled || %player.isIDRBot)
		return true;
	return isObject(%player.client) && IDRMinigame::isMember(%player.client);
}

// %player died. Drops one pile, at most once for each body.
function IDRAmmoPiles::onDeath(%player)
{
	if (%player.idrDeathHandled || !IDRAmmoPiles::replacesDrop(%player))
		return;
	%player.idrDeathHandled = true;
	if (!$IDR::AmmoPile::DropOnDeath || %player.inSpawnRoom)
		return;

	IDRAmmoPiles::drop(%player.getHackPosition(), %player);
}

// %vehicle was destroyed. Drops one pile, at most once for each vehicle.
function IDRAmmoPiles::onVehicleDeath(%vehicle)
{
	if (%vehicle.idrDeathHandled || !IDRMinigame() || %vehicle.miniGame != IDRMinigame())
		return;
	%vehicle.idrDeathHandled = true;
	if ($IDR::AmmoPile::DropOnVehicleDeath)
		IDRAmmoPiles::drop(%vehicle.getWorldBoxCenter(), %vehicle);
}

package IDRAmmoPiles
{
	function Armor::onDisabled(%data, %obj, %state)
	{
		if (isObject(%obj))
			IDRAmmoPiles::onDeath(%obj);
		return Parent::onDisabled(%data, %obj, %state);
	}

	// The destruction of a vehicle: the damage state changes from "Enabled". The
	// final explosion follows after the burn time.
	function WheeledVehicleData::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType)
	{
		Parent::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType);
		if (isObject(%obj) && %obj.getDamageState() !$= "Enabled")
			IDRAmmoPiles::onVehicleDeath(%obj);
	}

	// Weapon_AEBase calls this at a death and at the removal of a body.
	function Player::AEDumpAmmo(%player)
	{
		if (IDRAmmoPiles::replacesDrop(%player))
			return;
		return Parent::AEDumpAmmo(%player);
	}
};
activatePackage(IDRAmmoPiles);
