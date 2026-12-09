//-----------------------------------------------------------------------------
// IDRGunPickups: the gun item (kind "Gun" of gameplay/pickups.cs). The size and
// the height are in config/guns.cs. The spawn rate, the drop and the other values
// that all pickups share are in config/pickups.cs.
//
// Each gun pickup is the item of a random gun of the shop list
// ($IDR::ShopRow::*, no grenades). A cheap gun is more likely than an expensive
// one, as for a gunner bot. The pickup uses the datablock (and so the
// model) of that gun. Thus, the kind has no datablock of its own: the item has
// the field idrKind = "Gun", and this file does the work that the onAdd and
// onPickup of an own datablock do for the other kinds.
//
// A member on foot takes it by a walk into it. A vehicle takes it too: the first
// member in the vehicle who has a free slot, and not the gun already, gets it. A
// bot never takes it, not on foot and not in a vehicle.
//-----------------------------------------------------------------------------

IDRPickups::register("Gun", "", "Gun");

// Returns the datablock of a random gun of the shop list, or "" if the list has
// no gun. The chance of each gun is the same as for a gunner bot (see
// IDRGunners::randomGun): in proportion to 1 / (price + PriceOffset).
function IDRGunPickups::randomDatablock()
{
	%gun = IDRGunners::randomGun();
	if (!isObject(%gun))
		return "";
	return %gun;
}

// Gives the gun of the pickup %item to %player, if the player can take it (a
// member, alive, a free slot, not the gun already). Returns true if it did.
function IDRGunPickups::give(%item, %player)
{
	if (!IDRPickups::isLiveMember(%player) || !IDRPickups::canTake(%item, %player))
		return false;
	if (IDRShop::addToInventory(%player, %item) !$= "")
		return false;
	IDRShop::playSound(%player.client, $IDR::Gun::PickupSound);
	return true;
}

//-----------------------------------------------------------------------------
// Drop of a gun by a player, and at a death
//-----------------------------------------------------------------------------

// Returns true if the item datablock %data is in $IDR::Gun::NoDrop (a melee
// weapon): it is never dropped, by a player or at a death.
function IDRGunPickups::isNoDrop(%data)
{
	if (!isObject(%data))
		return false;
	%count = getWordCount($IDR::Gun::NoDrop);
	for (%i = 0; %i < %count; %i++)
	{
		if (getWord($IDR::Gun::NoDrop, %i) $= %data.getName())
			return true;
	}
	return false;
}

// Returns true if the item datablock %data can be a gun pickup: not a grenade,
// and not an item of $IDR::Gun::NoDrop.
function IDRGunPickups::isDroppable(%data)
{
	return isObject(%data) && %data.getClassName() $= "ItemData" && isObject(%data.image) && !IDRInventory::usesCharges(%data) && !IDRGunPickups::isNoDrop(%data);
}

// A plain name, so that schedule() can call it. A dropped gun can be taken after
// the delay, so that its owner does not take it back at once.
function IDRGunPickupEnable(%item)
{
	if (isObject(%item))
		%item.canPickup = true;
}

// Copies the ammo in the magazine of slot %slot of %player to the item %item. An
// item keeps it as aeAmmo[type, i] (a player: aeAmmo[slot, type, i]). The pickup
// code of the shop copies it back (IDRShop::addToInventory).
function IDRGunPickups::copyAmmoToItem(%player, %slot, %item, %data)
{
	%typeCount = getWordCount(%data.AEAmmoTypes);
	for (%i = 0; %i < 4; %i++)
	{
		%item.aeAmmo["", %i] = %player.aeAmmo[%slot, "", %i];
		for (%t = 0; %t < %typeCount; %t++)
		{
			%type = getWord(%data.AEAmmoTypes, %t);
			%item.aeAmmo[%type, %i] = %player.aeAmmo[%slot, %type, %i];
		}
	}
}

// Puts a gun pickup of the item datablock %data on the track at %pos. It tries
// %pos + %offset first, because the owner stands at %pos. %slot is the slot of
// %player that holds the gun: the pickup keeps its ammo. Use -1 for no ammo
// (the gun has the normal ammo). Returns the item, or 0 if no brick is under it.
function IDRGunPickups::place(%data, %pos, %offset, %player, %slot)
{
	%item = IDRPickups::createOnBrick("Gun", vectorAdd(%pos, %offset), %data);
	if (!%item)
		%item = IDRPickups::createOnBrick("Gun", %pos, %data);
	if (!%item)
		return 0;
	if (%slot >= 0)
		IDRGunPickups::copyAmmoToItem(%player, %slot, %item, %data);
	%item.canPickup = false;
	schedule($IDR::Gun::DropDelayMS, 0, "IDRGunPickupEnable", %item);
	IDRPickups::applyDropLifetime(%item);
	return %item;
}

// %player drops the item of slot %slot. Returns true if a gun pickup is now on
// the track, and the slot is empty. Returns false (and changes nothing) for an
// item that is not a gun, or if no brick is under the player.
function IDRGunPickups::dropOnTrack(%player, %slot)
{
	%data = %player.tool[%slot];
	if (!IDRGunPickups::isDroppable(%data))
		return false;
	%forward = %player.getForwardVector();
	%offset = vectorScale(getWord(%forward, 0) SPC getWord(%forward, 1) SPC 0, $IDR::Gun::DropOffset);
	%item = IDRGunPickups::place(%data, %player.getPosition(), %offset, %player, %slot);
	if (!%item)
		return false;
	IDRInventory::removeTool(%player, %slot);
	echo("Infinite Death Race:" SPC %player.client.getPlayerName() SPC "dropped" SPC %data.getName() SPC "as pickup" SPC %item);
	return true;
}

// %player (a body or a bot) died: its held gun becomes a pickup. A player holds
// the item of slot currTool. A bot holds the item of its mounted image.
function IDRGunPickups::dropHeld(%player)
{
	%slot = -1;
	%data = 0;
	if (isObject(%player.client) && %player.currTool !$= "" && %player.currTool >= 0)
	{
		%slot = %player.currTool;
		%data = %player.tool[%slot];
	}
	if (!isObject(%data))
	{
		%slot = -1;
		%image = %player.getMountedImage(0);
		if (isObject(%image))
			%data = %image.item;
	}
	if (!IDRGunPickups::isDroppable(%data))
		return;
	// A second pickup (the random drop) can be at the same place: use a random side.
	%angle = getRandom() * 6.2832;
	%offset = vectorScale(mCos(%angle) SPC mSin(%angle) SPC 0, $IDR::Gun::DropOffset);
	%item = IDRGunPickups::place(%data, %player.getPosition(), %offset, %player, %slot);
	if (%item)
		echo("Infinite Death Race:" SPC %player.getClassName() SPC %player SPC "dropped its" SPC %data.getName() SPC "as pickup" SPC %item);
}

// Kind functions of gameplay/pickups.cs.
function IDRPickup_Gun_takeOnFoot(%item, %player)
{
	return IDRGunPickups::give(%item, %player);
}

function IDRPickup_Gun_takeByVehicle(%item, %vehicle)
{
	%riders = IDRVehicle::riders(%vehicle);
	%count = getWordCount(%riders);
	for (%i = 0; %i < %count; %i++)
	{
		if (IDRGunPickups::give(%item, getWord(%riders, %i)))
			return true;
	}
	return false;
}

package IDRGunPickups
{
	// A touch of a gun pickup. The parent (and Weapon_AEBase) would give the gun to
	// any player, also to a bot, and would take ammo from it. Only this code decides.
	function Armor::onCollision(%data, %obj, %col, %vec, %speed, %a, %b, %c, %d)
	{
		if (isObject(%col) && %col.idrKind $= "Gun")
		{
			if (%obj.getState() !$= "Dead")
				IDRPickups::onPickup(%col, %obj);
			return;
		}
		return Parent::onCollision(%data, %obj, %col, %vec, %speed, %a, %b, %c, %d);
	}

	function Player::Pickup(%player, %item)
	{
		if (isObject(%item) && %item.idrKind $= "Gun")
		{
			IDRPickups::onPickup(%item, %player);
			return;
		}
		return Parent::Pickup(%player, %item);
	}
};
activatePackage(IDRGunPickups);
