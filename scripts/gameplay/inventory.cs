//-----------------------------------------------------------------------------
// IDRInventory: the inventory slots of a player body. The shop, the loadout and
// the item drops use these functions.
//
// A slot holds an item datablock in %player.tool[slot]. Two kinds of item:
//   - A gun: Weapon_AEBase keeps the ammo of its magazine for each slot, in
//     %player.aeAmmo[slot, type, i] (type "" and each word of AEAmmoTypes).
//   - A grenade: an item whose image has a use count (weaponUseCount > 0). The
//     grenade pack keeps the charges of the slot in %player.weaponCharges[slot].
//-----------------------------------------------------------------------------

//-----------------------------------------------------------------------------
// Player types with more inventory slots. Both have the same maxTools. Thus,
// the items stay in the slots when the player type changes (spawn room <->
// track). Use these types (uiName) in slayer.mgame.csv and in
// $IDR::Spawn::PlayerDatablock.
//-----------------------------------------------------------------------------
$IDR::Inventory::Slots = 10;

datablock PlayerData(IDRRacerPlayer : PlayerNoJet)
{
	uiName = "IDR Racer";
	maxTools = $IDR::Inventory::Slots;
	maxWeapons = $IDR::Inventory::Slots;
};

datablock PlayerData(IDRSpawnRoomPlayer : PlayerInvincibleQuake)
{
	uiName = "IDR Spawn Room Player";
	maxTools = $IDR::Inventory::Slots;
	maxWeapons = $IDR::Inventory::Slots;
};

// Returns true if the item datablock %data is a grenade: it has charges.
function IDRInventory::usesCharges(%data)
{
	%image = %data.image;
	return isObject(%image) && %image.weaponUseCount > 0;
}

// Returns the number of charges of the item in slot %slot of %player: 1 for an
// item that has no charges, 0 for an empty slot.
function IDRInventory::charges(%player, %slot)
{
	%data = %player.tool[%slot];
	if (!isObject(%data))
		return 0;
	if (!IDRInventory::usesCharges(%data))
		return 1;
	%charges = %player.weaponCharges[%slot];
	// An empty value: the grenade pack did not set the count yet. It would use the
	// use count of the image.
	if (%charges $= "")
		%charges = %data.image.weaponUseCount;
	return %charges + 0;
}

// Returns the first inventory slot of %player with the item %data, or -1.
function IDRInventory::findSlot(%player, %data)
{
	%slots = %player.getDatablock().maxTools;
	for (%i = 0; %i < %slots; %i++)
	{
		if (%player.tool[%i] == %data.getId())
			return %i;
	}
	return -1;
}

// Returns the first empty inventory slot of %player, or -1.
function IDRInventory::freeSlot(%player)
{
	%slots = %player.getDatablock().maxTools;
	for (%i = 0; %i < %slots; %i++)
	{
		if (!%player.tool[%i])
			return %i;
	}
	return -1;
}

// Puts the item %data into the empty slot %slot of %player, and updates the
// inventory display of the client.
function IDRInventory::putTool(%player, %slot, %data)
{
	%player.tool[%slot] = %data.getId();
	// The base game counts the guns of a player (its pickups check the count).
	if (%data.className $= "Weapon")
		%player.weaponCount++;
	messageClient(%player.client, 'MsgItemPickup', '', %slot, %data.getId());
}

// Takes the image of slot %slot out of the hand of %player, if the player holds
// it. Call this while the slot still has its item.
function IDRInventory::unmountHeld(%player, %slot)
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
function IDRInventory::removeTool(%player, %slot)
{
	IDRInventory::unmountHeld(%player, %slot);
	%data = %player.tool[%slot];
	if (%data.className $= "Weapon")
		%player.weaponCount--;
	%player.tool[%slot] = 0;
	%player.weaponCharges[%slot] = "";
	// An empty slot has no ammo. The weapon code then fills the next gun.
	%typeCount = getWordCount(%data.AEAmmoTypes);
	for (%i = 0; %i < 4; %i++)
	{
		%player.aeAmmo[%slot, "", %i] = "";
		for (%t = 0; %t < %typeCount; %t++)
			%player.aeAmmo[%slot, getWord(%data.AEAmmoTypes, %t), %i] = "";
	}
	messageClient(%player.client, 'MsgItemPickup', '', %slot, 0);
}

// Sends the item of each slot from %firstSlot up of %player to its client. An
// empty slot gives 0, which clears the icon of the client.
function IDRInventory::syncSlots(%player, %firstSlot)
{
	%slots = %player.getDatablock().maxTools;
	for (%i = %firstSlot; %i < %slots; %i++)
		messageClient(%player.client, 'MsgItemPickup', '', %i, %player.tool[%i] + 0, 1);
}

package IDRInventory
{
	// The base game sends only the first 5 slots to the client at a spawn (a fixed
	// loop in GameConnection::spawnPlayer). The client keeps the icons of the
	// slots 5 and up from the earlier body. Such an icon is a ghost: the slot is
	// empty on the server, so the item cannot be used or dropped.
	function GameConnection::spawnPlayer(%client)
	{
		Parent::spawnPlayer(%client);
		if (isObject(%client.player))
			IDRInventory::syncSlots(%client.player, 5);
	}
};
activatePackage(IDRInventory);

// Copies the magazine and reserve ammo of the gun %data from slot %fromSlot of
// %from to slot %toSlot of %to.
function IDRInventory::copyAmmo(%from, %fromSlot, %to, %toSlot, %data)
{
	%typeCount = getWordCount(%data.AEAmmoTypes);
	for (%i = 0; %i < 4; %i++)
	{
		%to.aeAmmo[%toSlot, "", %i] = %from.aeAmmo[%fromSlot, "", %i];
		for (%t = 0; %t < %typeCount; %t++)
		{
			%type = getWord(%data.AEAmmoTypes, %t);
			%to.aeAmmo[%toSlot, %type, %i] = %from.aeAmmo[%fromSlot, %type, %i];
		}
	}
}
