//-----------------------------------------------------------------------------
// IDRShop (free ammo): a free gun (a price of 0 in the shop list) has unlimited
// ammo. It still has a magazine, and the player must reload it. A reload takes no
// reserve ammo, and an unload gives no reserve ammo.
//
// Weapon_AEBase does this for an item with the field AENoReserve[type], where
// type is "" or a word of AEAmmoTypes. This applies to guns with a magazine. It
// does not apply to a gun that fires from the reserve (AEUseReserve).
//
// The HUD shows an infinity sign for the reserve of such a gun (see
// scripts/hud/format.cs).
//-----------------------------------------------------------------------------

// Gives unlimited ammo to each free gun in the shop list. Call after
// IDRShop::loadCatalog.
function IDRShop::setFreeAmmo()
{
	%count = DataBlockGroup.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%data = DataBlockGroup.getObject(%i);
		if (%data.getClassName() !$= "ItemData" || !%data.AEBase)
			continue;
		%name = %data.getName();
		if (!IDRShop::isListed(%name) || $IDR::ShopRow::Price[%name] != 0)
			continue;

		%data.AENoReserve[""] = true;
		%typeCount = getWordCount(%data.AEAmmoTypes);
		for (%t = 0; %t < %typeCount; %t++)
			%data.AENoReserve[getWord(%data.AEAmmoTypes, %t)] = true;
		echo("Infinite Death Race: unlimited ammo for" SPC %name);
	}
}

IDRShop::setFreeAmmo();
