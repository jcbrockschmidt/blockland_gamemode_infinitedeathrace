//-----------------------------------------------------------------------------
// IDRShop (purchase): a click on a shop item, the buy dialog, and the transfer
// of an item to a player.
//
// A CLICK (pickup.cs calls IDRShop::onClick):
//   owned count below max_purchases, enough points    buy dialog
//   owned count below max_purchases, too few points   "Not enough points" + "Need $N more"
//   owned count at max_purchases, or a free item      gives the item, no cost
//
// A player buys one gun, or one grenade charge, with each confirmation. The code
// keeps the offer on the client until the player confirms it:
//   %client.idrShopData    item datablock name
//   %client.idrShopCount   owned count at the time of the dialog
//   %client.idrShopTime    sim time of the dialog
// The confirmation checks all conditions again, and removes the offer first.
// Thus, one dialog gives at most one purchase.
//
// SAVE FIELDS: "owned_<name>", "purchases" (each grenade charge is one) and
// "pointsSpent". The code writes the file at once after a purchase.
//-----------------------------------------------------------------------------

// Shows a shop message. It replaces the information centerprint for a short time,
// or until the player aims at another weapon (display.cs, updateLook).
// %sec is the time in seconds; "" uses $IDR::Shop::MessageSec.
function IDRShop::message(%client, %text, %sec)
{
	if (%sec $= "")
		%sec = $IDR::Shop::MessageSec;
	// The weapon at which the player aims now, or "".
	%client.idrShopHoldName = "";
	if (isObject(%client.player))
	{
		%item = IDRShop::aim(%client.player);
		if (isObject(%item))
			%client.idrShopHoldName = %item.getDatablock().getName();
	}
	%client.idrShopHoldUntil = getSimTime() + %sec * 1000;
	%client.idrShopLook = "";
	commandToClient(%client, 'centerPrint', $IDR::Shop::MessageStyle @ %text, %sec);
}

// Shows a refusal from payRefusal. The "Not enough points" message uses its own time.
function IDRShop::refusalMessage(%client, %reason)
{
	%sec = $IDR::Shop::MessageSec;
	if (strstr(%reason, "Not enough points") >= 0)
		%sec = $IDR::Shop::NotEnoughMessageSec;
	IDRShop::message(%client, %reason, %sec);
}

function IDRShop::playSound(%client, %sound)
{
	if (isObject(%sound))
		%client.play2D(nameToID(%sound));
}

// Returns true if %client can use the shop now.
function IDRShop::canShop(%client)
{
	%player = %client.player;
	return isObject(%player) && %player.inSpawnRoom && %player.getState() !$= "Dead" && IDRVehicleSpawn::isMember(%client) && !IDRStartWait::isWaiting(%client);
}

//-----------------------------------------------------------------------------
// Transfer of an item to a player
//-----------------------------------------------------------------------------

// Returns the first inventory slot of %player with the item %data, or -1.
function IDRShop::findSlot(%player, %data)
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
function IDRShop::freeSlot(%player)
{
	%slots = %player.getDatablock().maxTools;
	for (%i = 0; %i < %slots; %i++)
	{
		if (!%player.tool[%i])
			return %i;
	}
	return -1;
}

function IDRShop::putTool(%player, %slot, %data)
{
	%player.tool[%slot] = %data.getId();
	// The base game counts the guns of a player (its pickups check the count), as
	// the drop code does too.
	if (%data.className $= "Weapon")
		%player.weaponCount++;
	messageClient(%player.client, 'MsgItemPickup', '', %slot, %data.getId());
}

// Gives the item of the shop item %item to %player: a gun, or one grenade charge
// (up to the owned count). Then the shop item is transparent for a short time.
// Returns "" or the reason why the player gets nothing.
function IDRShop::give(%player, %item)
{
	%reason = IDRShop::addToInventory(%player, %item);
	if (%reason $= "")
	{
		// The pickup effect of the base game, with a shorter time. The shop item
		// does not leave its brick.
		%item.fadeOut();
		%item.fadeIn($IDR::Shop::PickupCooldownMS);
	}
	return %reason;
}

function IDRShop::addToInventory(%player, %item)
{
	%data = %item.getDatablock();
	%image = %data.image;
	%slot = IDRShop::findSlot(%player, %data);

	if (isObject(%image) && %image.weaponUseCount > 0)
	{
		%limit = IDRShop::ownedCount(%player.client, %data.getName());
		if (%limit < 1)
			return "You do not own this item.";
		if (%slot >= 0)
		{
			// An empty value: the grenade pack did not set the count yet. It would
			// set it to the use count of the image.
			%charges = %player.weaponCharges[%slot];
			if (%charges $= "")
				%charges = %image.weaponUseCount;
			if (%charges >= %limit)
				return "You already carry" SPC %limit SPC "of this grenade.";
			%player.weaponCharges[%slot] = %charges + 1;
			return "";
		}
		%slot = IDRShop::freeSlot(%player);
		if (%slot < 0)
			return "Your inventory is full.";
		%player.weaponCharges[%slot] = 1;
		IDRShop::putTool(%player, %slot, %data);
		return "";
	}

	if (%slot >= 0)
		return "You already have this item.";
	%slot = IDRShop::freeSlot(%player);
	if (%slot < 0)
		return "Your inventory is full.";
	// Weapon_AEBase keeps the ammo in the magazine for each slot. Copy it from the
	// item, as its own pickup does. An old value of the slot must not stay.
	for (%i = 0; %i < 4; %i++)
	{
		%player.aeAmmo[%slot, "", %i] = %item.aeAmmo["", %i];
		%typeCount = getWordCount(%data.AEAmmoTypes);
		for (%t = 0; %t < %typeCount; %t++)
		{
			%type = getWord(%data.AEAmmoTypes, %t);
			%player.aeAmmo[%slot, %type, %i] = %item.aeAmmo[%type, %i];
		}
	}
	IDRShop::putTool(%player, %slot, %data);
	return "";
}

//-----------------------------------------------------------------------------
// Click and purchase
//-----------------------------------------------------------------------------

// %player activated something. Returns true if the player aimed at a shop item.
function IDRShop::onClick(%player)
{
	%client = %player.client;
	if (!isObject(%client) || !IDRShop::canShop(%client))
		return false;
	%item = IDRShop::aim(%player);
	if (!isObject(%item))
		return false;
	%player.playThread(3, "activate");
	IDRShop::click(%client, %item);
	return true;
}

function IDRShop::click(%client, %item)
{
	%data = %item.getDatablock();
	%name = %data.getName();
	if (!IDRShop::isListed(%name))
	{
		IDRShop::message(%client, "This item is not for sale.");
		return;
	}

	%price = $IDR::ShopRow::Price[%name];
	%max = $IDR::ShopRow::Max[%name];
	%owned = IDRShop::ownedCount(%client, %name);
	if (%price == 0 || %owned >= %max)
	{
		// Transparent: a player just picked it up.
		if (!%item.canPickup)
			return;
		%reason = IDRShop::give(%client.player, %item);
		if (%reason $= "")
			IDRShop::playSound(%client, $IDR::Shop::GiveSound);
		else
			IDRShop::message(%client, %reason);
		return;
	}

	%reason = IDRShop::payRefusal(%client, %price);
	if (%reason !$= "")
	{
		IDRShop::refusalMessage(%client, %reason);
		return;
	}

	%client.idrShopData = %name;
	%client.idrShopCount = %owned;
	%client.idrShopTime = getSimTime();
	%itemName = IDRShop::displayName(%data);
	%cost = IDRShop::priceText(%price);
	if (%owned > 0)
		%text = "You own" SPC %owned SPC "of" SPC %max @ ". Buy 1 more" SPC %itemName SPC "for" SPC %cost @ "?";
	else if (%max > 1)
		%text = "Buy 1" SPC %itemName SPC "for" SPC %cost @ "?";
	else
		%text = "Buy" SPC %itemName SPC "for" SPC %cost @ "?";
	commandToClient(%client, 'MessageBoxYesNo', "Item Shop", %text, 'IDRShopConfirm');
}

// Returns the points that %client can spend.
function IDRShop::points(%client)
{
	if (!isObject(%client.idrSave))
		return 0;
	return IDRSave::get(%client.idrSave, "currentPoints");
}

// Returns "" if %client can pay %price, else the reason.
function IDRShop::payRefusal(%client, %price)
{
	if (!isObject(%client.idrSave))
		return "Your data is not saved, so you cannot buy.";
	%points = IDRShop::points(%client);
	if (%points < %price)
	{
		// The detail style comes again after the amount.
		%detail = $IDR::Shop::MessageDetailStyle;
		%amount = $IDR::Shop::MessageAmountStyle @ IDRShop::priceText(%price - %points);
		return $IDR::Shop::MessageTitleStyle @ "Not enough points\n" @ %detail @ "Need" SPC %amount @ %detail SPC "more";
	}
	return "";
}

// The player clicked Yes in the buy dialog. Any client can send this command at
// any time, so check everything.
function serverCmdIDRShopConfirm(%client)
{
	%name = %client.idrShopData;
	if (%name $= "")
		return;
	%count = %client.idrShopCount;
	%time = %client.idrShopTime;
	%client.idrShopData = "";
	%client.idrShopCount = "";
	%client.idrShopTime = "";

	if (getSimTime() - %time > $IDR::Shop::ConfirmTimeoutMS)
		%reason = "The offer ended. Click the item again.";
	else if (!IDRShop::canShop(%client))
		%reason = "You can buy only in the spawn room.";
	else if (!IDRShop::isListed(%name))
		%reason = "This item is not for sale.";
	else if (IDRShop::ownedCount(%client, %name) != %count)
		%reason = "Your owned count changed. Click the item again.";
	else if (%count >= $IDR::ShopRow::Max[%name])
		%reason = "You cannot buy more of this item.";
	else
		%reason = IDRShop::payRefusal(%client, $IDR::ShopRow::Price[%name]);

	if (%reason !$= "")
	{
		echo("Infinite Deathrace: shop refused" SPC %name SPC "for" SPC %client.getPlayerName() @ ":" SPC %reason);
		IDRShop::refusalMessage(%client, %reason);
		return;
	}
	IDRShop::buy(%client, %name);
}

// Takes the points, records the purchase, writes the save file and gives the
// item. Call only after all checks.
function IDRShop::buy(%client, %name)
{
	%save = %client.idrSave;
	%price = $IDR::ShopRow::Price[%name];
	%points = IDRSave::get(%save, "currentPoints") - %price;

	IDRSave::set(%save, "owned_" @ %name, IDRShop::savedCount(%client, %name) + 1);
	IDRSave::set(%save, "purchases", IDRSave::get(%save, "purchases") + 1);
	IDRSave::set(%save, "pointsSpent", IDRSave::addInt(IDRSave::get(%save, "pointsSpent"), %price));
	// The save data records the new current points from this call. The all-time
	// points do not change, because the score goes down.
	%client.setScore(%points);
	IDRSave::write(%save, "purchase");
	echo("Infinite Deathrace:" SPC %client.getPlayerName() SPC "bought" SPC %name SPC "for" SPC %price @ ", owns" SPC IDRShop::savedCount(%client, %name) @ ", points" SPC IDRSave::get(%save, "currentPoints"));
	IDRShop::playSound(%client, $IDR::Shop::BuySound);

	// The brick that offered the item can be gone. Any shop item with this
	// datablock can give it.
	%item = IDRShop::findItem(%name);
	if (!isObject(%item))
		%reason = "No shop item offers it now.";
	else
		%reason = IDRShop::give(%client.player, %item);

	// The message style comes again after each highlight.
	%normal = $IDR::Shop::MessageStyle;
	%text = "Bought" SPC $IDR::Shop::HighlightStyle @ IDRShop::displayName(nameToID(%name)) @ %normal SPC "for" SPC $IDR::Shop::HighlightStyle @ IDRShop::priceText(%price) @ %normal @ ".";
	if (%reason !$= "")
		%text = %text @ "\n" @ %reason;
	IDRShop::message(%client, %text);
}

// Returns a shop item with the datablock %name, or 0.
function IDRShop::findItem(%name)
{
	if (!isObject(IDRShop_Items))
		return 0;
	%count = IDRShop_Items.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%item = IDRShop_Items.getObject(%i);
		if (%item.getDatablock().getName() $= %name)
			return %item;
	}
	return 0;
}
