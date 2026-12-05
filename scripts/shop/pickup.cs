//-----------------------------------------------------------------------------
// IDRShop (pickup): how players pick up shop items, and the grenade limit of
// each player in the spawn room.
//
// SHOP ITEM: the normal pickup never runs for it. A player who walks into it
// gets a gun, or one grenade charge, up to the owned count (see IDRShop::give),
// and the item is transparent for a short time. A player with an owned count of
// 0 gets nothing.
//
// GRENADE LIMIT: in the spawn room, a player can carry at most the owned count of
// each grenade in the shop list. On the track, there is no limit by ownership:
// only the limit of the image datablock applies, which catalog.cs sets to
// max_purchases.
//
// Weapon_Grenades reads the limit from the image datablock, which is the same for
// all players. Thus, each hook below changes the datablock value only for the
// time of one call. The hooks cover every path that adds charges: a pickup
// (Player::Pickup), Player::WeaponAmmoGive, and Player::activateStuff (a player
// takes back a placed Remote Explosive).
//
// This add-on must activate its package after the weapon add-ons (see server.cs).
//-----------------------------------------------------------------------------

// Returns the owned count that limits %image for %player now, or "" if no owned
// count applies (not in the spawn room, not a player, or not a grenade for sale).
function IDRShop::roomLimit(%player, %image)
{
	if (!%player.inSpawnRoom || !isObject(%player.client) || !isObject(%image))
		return "";
	if (%image.weaponUseCount <= 0 || !isObject(%image.item))
		return "";
	%name = %image.item.getName();
	if (!IDRShop::isListed(%name))
		return "";
	return IDRShop::ownedCount(%player.client, %name);
}

// %player touched the shop item %item. The engine calls this again and again
// while the player stays in the item. The transparent time of the item (see
// IDRShop::give) sets the pace.
function IDRShop::touch(%player, %item)
{
	%client = %player.client;
	if (!isObject(%client) || !IDRShop::canShop(%client) || !%item.canPickup)
		return;
	%name = %item.getDatablock().getName();
	if (IDRShop::ownedCount(%client, %name) < 1)
		return;
	// A walk into an item gives no message: the player can only pass by.
	if (IDRShop::give(%player, %item) !$= "")
		return;
	echo("Infinite Death Race:" SPC %client.getPlayerName() SPC "picked up the shop item" SPC %name);
	IDRShop::playSound(%client, $IDR::Shop::GiveSound);
}

package IDRShopPickup
{
	// A touch of an item. The parent returns early for an item that the player
	// has, and Weapon_AEBase takes ammo from such an item. Neither applies to a
	// shop item.
	function Armor::onCollision(%data, %obj, %col, %vec, %speed, %a, %b, %c, %d)
	{
		if (isObject(%col) && %col.idrShop)
		{
			if (%obj.getState() !$= "Dead")
				IDRShop::touch(%obj, %col);
			return;
		}
		return Parent::onCollision(%data, %obj, %col, %vec, %speed, %a, %b, %c, %d);
	}

	function Player::Pickup(%player, %item)
	{
		if (isObject(%item) && %item.idrShop)
		{
			IDRShop::touch(%player, %item);
			return;
		}
		if (!isObject(%item))
			return Parent::Pickup(%player, %item);

		%image = %item.getDatablock().image;
		%limit = IDRShop::roomLimit(%player, %image);
		if (%limit $= "")
			return Parent::Pickup(%player, %item);
		if (%limit < 1)
			return;

		%data = %item.getDatablock();
		%slot = IDRInventory::findSlot(%player, %data);
		if (%slot >= 0)
		{
			if (%player.weaponCharges[%slot] $= "")
				%player.weaponCharges[%slot] = getMin(%image.weaponUseCount, %limit);
			if (%player.weaponCharges[%slot] >= %limit)
				return;
		}
		%oldMax = %image.weaponReserveMax;
		%image.weaponReserveMax = %limit;
		%result = Parent::Pickup(%player, %item);
		%image.weaponReserveMax = %oldMax;
		// A new slot gets all charges of the item. Remove those above the limit.
		%slot = IDRInventory::findSlot(%player, %data);
		if (%slot >= 0 && %player.weaponCharges[%slot] > %limit)
			%player.weaponCharges[%slot] = %limit;
		return %result;
	}

	function Player::WeaponAmmoGive(%player, %amount, %slot)
	{
		%useSlot = %slot;
		if (%useSlot $= "")
			%useSlot = %player.currTool;
		%image = %player.tool[%useSlot].image;
		%limit = IDRShop::roomLimit(%player, %image);
		if (%limit $= "")
			return Parent::WeaponAmmoGive(%player, %amount, %slot);
		%oldMax = %image.weaponReserveMax;
		%image.weaponReserveMax = %limit;
		%result = Parent::WeaponAmmoGive(%player, %amount, %slot);
		%image.weaponReserveMax = %oldMax;
		return %result;
	}

	// The ammo display of the grenade pack shows the limit of this player.
	function Player::WeaponAmmoPrint(%player, %client, %slot, %tool)
	{
		%image = %tool.image;
		%limit = IDRShop::roomLimit(%player, %image);
		if (%limit $= "")
			return Parent::WeaponAmmoPrint(%player, %client, %slot, %tool);
		%oldMax = %image.weaponReserveMax;
		%image.weaponReserveMax = %limit;
		%result = Parent::WeaponAmmoPrint(%player, %client, %slot, %tool);
		%image.weaponReserveMax = %oldMax;
		return %result;
	}

	// A click with an empty hand. A shop item comes first.
	function Player::activateStuff(%player)
	{
		if (IDRShop::onClick(%player))
			return;
		// The grenade pack compares the charges of a placed Remote Explosive with
		// the limit before it gives one back.
		%limit = "";
		if (isObject(grenade_remoteImage))
			%limit = IDRShop::roomLimit(%player, nameToID("grenade_remoteImage"));
		if (%limit $= "")
			return Parent::activateStuff(%player);
		%oldMax = grenade_remoteImage.weaponReserveMax;
		grenade_remoteImage.weaponReserveMax = %limit;
		%result = Parent::activateStuff(%player);
		grenade_remoteImage.weaponReserveMax = %oldMax;
		return %result;
	}
};
activatePackage(IDRShopPickup);
