//-----------------------------------------------------------------------------
// IDRLoadout: the items that a player carries onto the track (stage 4.4).
//
// SAVE: when the wait of Start Racing ends (IDRStartWait::finish), the code writes
// the inventory of the player to the save field "loadout". The field has one
// entry for each inventory slot, in slot order. Entries are separated by spaces:
//   <item datablock>:<charges>   a slot with a shop item (charges is 1 for a gun)
//   -                            an empty slot, or an item that is not for sale
// Example: "RPX_glockItem:1 - grenade_smokeItem:3 -"
// The file gets the field at the next flush or when the player leaves (see
// player_data.cs).
//
// GIVE BACK: a normal spawn in the spawn room gives each entry back (see
// IDRSpawnRoom::onPlayerSpawn). An entry is given only if all of these are true:
//   - the item datablock exists and is still for sale (shop/catalog.cs),
//   - the player owns it (a free item is always owned),
//   - the player does not carry it already.
// A grenade gets the saved charges, up to the owned count. An entry that fails a
// test is skipped. A new player (no field) gets nothing.
//
// The magazine of a gun is not saved. The new player has no ammo value for the
// slot, and Weapon_AEBase then gives a full magazine when the player holds the
// gun (WeaponImage::AEMountSetup).
//-----------------------------------------------------------------------------

// Returns the number of charges of the item in slot %slot of %player.
function IDRLoadout::charges(%player, %slot)
{
	%data = %player.tool[%slot];
	if (!isObject(%data))
		return 0;
	%image = %data.image;
	if (!isObject(%image) || %image.weaponUseCount <= 0)
		return 1;
	%charges = %player.weaponCharges[%slot];
	// An empty value: the grenade pack did not set the count yet. It would use the
	// use count of the image.
	if (%charges $= "")
		%charges = %image.weaponUseCount;
	return %charges + 0;
}

// Returns the save text of the inventory of %player (see the top of this file).
function IDRLoadout::text(%player)
{
	%slots = %player.getDatablock().maxTools;
	%text = "";
	for (%i = 0; %i < %slots; %i++)
	{
		%entry = "-";
		%data = %player.tool[%i];
		if (isObject(%data) && IDRShop::isListed(%data.getName()))
			%entry = %data.getName() @ ":" @ IDRLoadout::charges(%player, %i);
		if (%i > 0)
			%text = %text SPC %entry;
		else
			%text = %entry;
	}
	return %text;
}

// Writes the inventory of %client to its save data. Call at Start Racing.
function IDRLoadout::save(%client)
{
	%save = %client.idrSave;
	if (!isObject(%save) || !isObject(%client.player))
		return;
	IDRSave::set(%save, "loadout", IDRLoadout::text(%client.player));
	echo("Infinite Deathrace: loadout of" SPC %client.getPlayerName() SPC "=" SPC IDRSave::get(%save, "loadout"));
}

// Gives the saved loadout of %client to its player. Call at a normal spawn in the
// spawn room. Returns the number of items that were given.
function IDRLoadout::apply(%client)
{
	%save = %client.idrSave;
	%player = %client.player;
	if (!isObject(%save) || !isObject(%player))
		return 0;
	%text = IDRSave::get(%save, "loadout");
	%slots = %player.getDatablock().maxTools;
	%given = 0;
	for (%i = 0; %i < %slots; %i++)
	{
		%entry = getWord(%text, %i);
		if (%entry $= "" || %entry $= "-")
			continue;
		%colon = strpos(%entry, ":");
		if (%colon < 0)
		{
			warn("Infinite Deathrace: loadout entry" SPC %entry SPC "of" SPC %client.getPlayerName() SPC "is not name:charges. Skipped.");
			continue;
		}
		%name = getSubStr(%entry, 0, %colon);
		%charges = getSubStr(%entry, %colon + 1, strlen(%entry)) + 0;
		%reason = IDRLoadout::giveEntry(%client, %name, %charges, %i);
		if (%reason $= "")
			%given++;
		else
			echo("Infinite Deathrace: loadout of" SPC %client.getPlayerName() SPC "skipped" SPC %name @ ":" SPC %reason);
	}
	if (%given > 0)
		echo("Infinite Deathrace: gave" SPC %given SPC "loadout item(s) to" SPC %client.getPlayerName());
	return %given;
}

// Gives one saved item to %client in slot %position (or the first free slot).
// Returns "" or the reason why the item was not given.
function IDRLoadout::giveEntry(%client, %name, %charges, %position)
{
	%player = %client.player;
	%data = nameToID(%name);
	if (%data < 0 || !isObject(%data) || %data.getClassName() !$= "ItemData")
		return "it is not an item datablock";
	if (!IDRShop::isListed(%name))
		return "it is not for sale";
	%owned = IDRShop::ownedCount(%client, %name);
	if (%owned < 1)
		return "the player does not own it";
	if (IDRShop::findSlot(%player, %data) >= 0)
		return "the player already carries it";

	%slot = -1;
	if (%position < %player.getDatablock().maxTools && !%player.tool[%position])
		%slot = %position;
	else
		%slot = IDRShop::freeSlot(%player);
	if (%slot < 0)
		return "the inventory has no free slot";

	%image = %data.image;
	if (isObject(%image) && %image.weaponUseCount > 0)
	{
		if (%charges < 1)
			%charges = 1;
		%player.weaponCharges[%slot] = getMin(%charges, %owned);
	}
	IDRShop::putTool(%player, %slot, %data);
	return "";
}
