//-----------------------------------------------------------------------------
// IDRShop (catalog): the items for sale, from $IDR::Shop::ItemFile, and the
// number of each item that a player owns.
//
// The server reads the file at each server start. A bad row (unknown item
// datablock, bad price or bad max_purchases, or a second row for an item) gives
// a warning, and the code skips it.
//
// The rows are in these globals, with the item datablock name as the index:
//   $IDR::ShopRow::Price[name]   points for one purchase, 0 = free
//   $IDR::ShopRow::Max[name]     largest number of purchases
// $IDR::ShopRow::Count is the number of rows, and $IDR::ShopRow::Name[i] is the
// item of row i (from 0).
//
// OWNED COUNT: the save file of a player has one field "owned_<name>" for each
// bought item. A free item needs no purchase: each player owns it at its
// max_purchases. If max_purchases becomes lower than a saved count, the player
// can use only max_purchases. The saved count does not change.
//-----------------------------------------------------------------------------

function IDRShop::isListed(%name)
{
	return $IDR::ShopRow::Max[%name] !$= "";
}

// Returns the name of the item datablock %data as the shop shows it: without the
// tag of the weapon pack (see $IDR::Shop::NameTags).
function IDRShop::displayName(%data)
{
	%name = %data.uiName;
	%count = getFieldCount($IDR::Shop::NameTags);
	for (%i = 0; %i < %count; %i++)
	{
		%tag = getField($IDR::Shop::NameTags, %i);
		%length = strlen(%tag);
		if (getSubStr(%name, 0, %length) $= %tag)
			return getSubStr(%name, %length, strlen(%name) - %length);
	}
	return %name;
}

// Returns %price as the shop shows it.
function IDRShop::priceText(%price)
{
	return $IDR::Shop::PriceSign @ %price;
}

// Adds one row. Returns "" or the reason why the row is bad.
function IDRShop::addRow(%line)
{
	%row = strreplace(%line, ",", "\t");
	if (getFieldCount(%row) != 3)
		return "it does not have 3 columns";
	%name = trim(getField(%row, 0));
	%price = trim(getField(%row, 1));
	%max = trim(getField(%row, 2));

	if (!isObject(%name) || %name.getClassName() !$= "ItemData")
		return "\"" @ %name @ "\" is not an item datablock";
	%name = %name.getName();
	if (!IDRMath::isWholeNumber(%price))
		return "the price is not a whole number of 0 or more";
	if (!IDRMath::isWholeNumber(%max) || %max < 1)
		return "max_purchases is not a whole number of 1 or more";
	if (IDRShop::isListed(%name))
		return "an earlier row has the same item";

	$IDR::ShopRow::Price[%name] = %price + 0;
	$IDR::ShopRow::Max[%name] = %max + 0;
	$IDR::ShopRow::Name[$IDR::ShopRow::Count + 0] = %name;
	$IDR::ShopRow::Count++;

	// A grenade (an image with a use count): the pack has one carry limit for all
	// players, in the image datablock. Set it to max_purchases. pickup.cs makes
	// it lower for each player in the spawn room.
	if (IDRInventory::usesCharges(%name))
		%name.image.weaponReserveMax = %max + 0;
	return "";
}

function IDRShop::loadCatalog()
{
	deleteVariables("$IDR::ShopRow::*");

	%file = new FileObject();
	if (!%file.openForRead($IDR::Shop::ItemFile))
	{
		error("Infinite Death Race: cannot read the shop item file" SPC $IDR::Shop::ItemFile);
		%file.delete();
		return;
	}

	%file.readLine();   // the header
	%lineNumber = 1;
	%rows = 0;
	%bad = 0;
	while (!%file.isEOF())
	{
		%line = trim(%file.readLine());
		%lineNumber++;
		if (%line $= "")
			continue;
		%reason = IDRShop::addRow(%line);
		if (%reason $= "")
			%rows++;
		else
		{
			%bad++;
			warn("Infinite Death Race: shop item file, line" SPC %lineNumber @ ": skipped, because" SPC %reason @ ".");
		}
	}
	%file.close();
	%file.delete();
	echo("Infinite Death Race: shop loaded" SPC %rows SPC "item(s)," SPC %bad SPC "bad row(s).");
}

// Returns the number of purchases in the save data of %client.
function IDRShop::savedCount(%client, %name)
{
	if (!isObject(%client.idrSave))
		return 0;
	return IDRSave::get(%client.idrSave, "owned_" @ %name) + 0;
}

// Returns the number of %name that %client can use.
function IDRShop::ownedCount(%client, %name)
{
	if (!IDRShop::isListed(%name))
		return 0;
	%max = $IDR::ShopRow::Max[%name];
	if ($IDR::ShopRow::Price[%name] == 0)
		return %max;
	return getMin(IDRShop::savedCount(%client, %name), %max);
}

IDRShop::loadCatalog();
