//-----------------------------------------------------------------------------
// IDRShop (free ammo): a free gun (a price of 0 in the shop list) has unlimited
// ammo. It still has a magazine, and the player must reload it. A reload takes no
// reserve ammo, and an unload gives no reserve ammo.
//
// Weapon_AEBase does this for an item with the field AENoReserve[type], where
// type is "" or a word of AEAmmoTypes. This applies to guns with a magazine. It
// does not apply to a gun that fires from the reserve (AEUseReserve).
//
// The ammo display of Weapon_AEBase cannot show such a gun correctly. The package
// below shows the display of a free gun: the magazine, an infinity sign for the
// reserve, and the ammo name. It has the look of the "aebase" display style for
// all values of $Pref::AEBase::HUD, but "none" (11) still shows nothing.
//
// This add-on must activate its package after Weapon_AEBase (see server.cs).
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

		%data.idrFreeAmmo = true;
		%data.AENoReserve[""] = true;
		%typeCount = getWordCount(%data.AEAmmoTypes);
		for (%t = 0; %t < %typeCount; %t++)
			%data.AENoReserve[getWord(%data.AEAmmoTypes, %t)] = true;
		echo("Infinite Death Race: unlimited ammo for" SPC %name);
	}
}

// Shows the ammo of the free gun of %image to the client of %player, at the
// position that Weapon_AEBase uses ($Pref::AEBase::HUDPos).
function IDRShop::showFreeAmmo(%player, %image)
{
	%client = %player.client;
	if (!isObject(%client) || $Pref::AEBase::HUD == 11)
		return;
	%item = %image.item;
	%type = %image.AEUseAmmo;
	%ammo = %player.aeAmmo[%player.currTool, %type, 0] + 0;
	%color = rgb2hex(RGBLerp("1 1 1", "1 0 0", %ammo / %item.aeAmmo[%type]));
	// The byte A5 is the infinity sign in the font "symbol". Other fonts of the
	// game cannot show the sign.
	%text = "<color:" @ %color @ "><font:impact:54>" @ %ammo @ "<color:ffffff><font:arial:54> / <font:symbol:64>" @ collapseEscape("\\xa5") @ "<br><font:arial:20>" @ %item.AEType[%type].AEAmmo;

	%position = $Pref::AEBase::HUDPos;
	%justify = "<just:right>";
	if (%position == 1 || %position == 5)
		%justify = "<just:left>";
	else if (%position == 2)
		%justify = "<just:center>";
	if (%position == 3)
		%justify = "<br><br><br><br><br><br><br><just:center>";
	if (%position <= 2)
		%client.bottomPrint(%justify @ %text, -1, 1);
	else
		%client.centerPrint(%justify @ %text, -1);
}

package IDRShopFreeAmmo
{
	function Player::baadDisplayAmmo(%player, %image)
	{
		if (!%image.item.idrFreeAmmo)
			return Parent::baadDisplayAmmo(%player, %image);
		IDRShop::showFreeAmmo(%player, %image);
	}
};
activatePackage(IDRShopFreeAmmo);

IDRShop::setFreeAmmo();
