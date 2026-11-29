//-----------------------------------------------------------------------------
// IDRItemDrops: what a drop does (stage 4.4). It replaces serverCmdDropTool for
// the drop of one inventory slot.
//
// IN THE SPAWN ROOM (%player.inSpawnRoom): the item leaves the slot. No item
// object is made, so items cannot pile up in the room.
//
// ON THE TRACK: the code looks along the eye vector, up to
// $IDR::Drop::GiveDistance. If the first thing that the ray hits is a player
// (not a brick or a bot) who is a racer, is alive, and has a free slot, the item
// goes to that player. The target must not carry the item already. Otherwise the
// base drop makes a world item.
//
// A player who waits for Start Racing cannot drop. An item that cannot be
// dropped (canDrop) is not dropped, as in the base game.
//-----------------------------------------------------------------------------

// Takes the image of slot %slot out of the hand of %player, if the player holds
// it. Call this while the slot still has its item.
function IDRItemDrops::unmountHeld(%player, %slot)
{
	%image = %player.tool[%slot].image;
	if (!isObject(%image))
		return;
	%mounted = %player.getMountedImage(%image.mountPoint);
	if (!%mounted)
		return;
	// For the held slot, the mounted image can be a different one: Weapon_AEBase
	// mounts other images of the same gun (for example, to aim down the sights).
	if (%player.currTool $= %slot || %mounted == %image.getId())
		%player.unmountImage(%image.mountPoint);
}

// Takes the item of slot %slot out of the inventory of %player. Makes no world
// item. It does the work that the base drop and the drop packages of the weapon
// add-ons do for the player: the held image, the gun count, the grenade charges
// and the ammo of the slot.
function IDRItemDrops::remove(%player, %slot)
{
	IDRItemDrops::unmountHeld(%player, %slot);
	%data = %player.tool[%slot];
	if (%data.className $= "Weapon")
		%player.weaponCount--;
	%player.tool[%slot] = 0;
	%player.weaponCharges[%slot] = "";
	// An empty slot has no ammo. The weapon code then fills the next gun.
	for (%i = 0; %i < 4; %i++)
	{
		%player.aeAmmo[%slot, "", %i] = "";
		%typeCount = getWordCount(%data.AEAmmoTypes);
		for (%t = 0; %t < %typeCount; %t++)
			%player.aeAmmo[%slot, getWord(%data.AEAmmoTypes, %t), %i] = "";
	}
	messageClient(%player.client, 'MsgItemPickup', '', %slot, 0);
}

// Returns the player that %player looks at, within $IDR::Drop::GiveDistance, or 0.
// Only a player counts: a brick or a static shape in front of it stops the ray.
function IDRItemDrops::aimTarget(%player)
{
	%eye = %player.getEyePoint();
	%end = vectorAdd(%eye, vectorScale(%player.getEyeVector(), $IDR::Drop::GiveDistance));
	%mask = $TypeMasks::PlayerObjectType | $TypeMasks::FxBrickAlwaysObjectType | $TypeMasks::StaticShapeObjectType | $TypeMasks::StaticObjectType;
	%hit = firstWord(containerRayCast(%eye, %end, %mask, %player));
	if (!isObject(%hit) || %hit.getClassName() !$= "Player")
		return 0;
	return %hit;
}

// Gives the item of slot %position of %player to %target. Returns true if it did.
// Returns false (and changes nothing) if the target cannot take it now.
function IDRItemDrops::give(%player, %position, %target)
{
	%client = %player.client;
	%targetClient = %target.client;
	if (!isObject(%targetClient) || !IDRVehicleSpawn::isMember(%client) || !IDRVehicleSpawn::isMember(%targetClient))
		return false;
	if (%target.getState() $= "Dead" || IDRStartWait::isWaiting(%targetClient))
		return false;

	%data = %player.tool[%position];
	// A player who has the item already gets a normal drop. This is the default
	// for open question 2 of stage 4.4 (the user has not answered it yet).
	if (IDRShop::findSlot(%target, %data) >= 0)
		return false;
	%slot = IDRShop::freeSlot(%target);
	if (%slot < 0)
		return false;

	// Copy the state of the item before the dropper loses the slot. First put the
	// held image away, as the weapon code can change the ammo at that time.
	IDRItemDrops::unmountHeld(%player, %position);
	%image = %data.image;
	if (isObject(%image) && %image.weaponUseCount > 0)
		%target.weaponCharges[%slot] = IDRLoadout::charges(%player, %position);
	else
		IDRItemDrops::copyAmmo(%player, %position, %target, %slot, %data);

	IDRItemDrops::remove(%player, %position);
	IDRShop::putTool(%target, %slot, %data);

	%name = IDRShop::displayName(%data);
	messageClient(%client, '', "\c2You gave" SPC %name SPC "to" SPC %targetClient.getPlayerName() @ ".");
	messageClient(%targetClient, '', "\c2" @ %client.getPlayerName() SPC "gave you" SPC %name @ ".");
	echo("Infinite Deathrace:" SPC %client.getPlayerName() SPC "gave" SPC %data.getName() SPC "to" SPC %targetClient.getPlayerName());
	return true;
}

// Copies the magazine and reserve ammo of a gun from one slot to another (the
// same fields as IDRShop::addToInventory).
function IDRItemDrops::copyAmmo(%from, %fromSlot, %to, %toSlot, %data)
{
	for (%i = 0; %i < 4; %i++)
	{
		%to.aeAmmo[%toSlot, "", %i] = %from.aeAmmo[%fromSlot, "", %i];
		%typeCount = getWordCount(%data.AEAmmoTypes);
		for (%t = 0; %t < %typeCount; %t++)
		{
			%type = getWord(%data.AEAmmoTypes, %t);
			%to.aeAmmo[%toSlot, %type, %i] = %from.aeAmmo[%fromSlot, %type, %i];
		}
	}
}

package IDRItemDrops
{
	function serverCmdDropTool(%client, %position)
	{
		if (IDRStartWait::isWaiting(%client))
			return;
		%player = %client.player;
		%data = 0;
		if (isObject(%player))
			%data = %player.tool[%position];
		// No item, or an item that cannot be dropped: the base game decides (it
		// does nothing for these).
		if (!isObject(%data) || %data.canDrop != 1)
		{
			Parent::serverCmdDropTool(%client, %position);
			return;
		}

		if (%player.inSpawnRoom)
		{
			IDRItemDrops::remove(%player, %position);
			return;
		}

		%target = IDRItemDrops::aimTarget(%player);
		if (isObject(%target) && IDRItemDrops::give(%player, %position, %target))
			return;
		Parent::serverCmdDropTool(%client, %position);
	}
};
activatePackage(IDRItemDrops);
