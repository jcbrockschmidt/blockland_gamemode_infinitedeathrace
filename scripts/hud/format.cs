//-----------------------------------------------------------------------------
// IDRHud (format): builds the text of the HUD. It sends nothing (see hud.cs).
// All values are in config/hud.cs.
//
//   950 +20             2nd          30 / 120    score, gain, placement, ammo
//          --------------- 100 ---------------   player health
//            ------------- 200 -------------     health of the vehicle
//
// A bar is a row of dashes on each side of the health number. The colored dashes
// are next to the number, so the bar closes into the middle. A vehicle is full
// at the health that it had when it spawned. On foot, the vehicle line is blank.
// It is the last line, and the box of the bottomprint has a fixed top, so the
// other lines do not move.
//
// Text rules, measured in the game (2026-12-04):
//   - A "\c" color code ends at the next tag. "<spop>" is a short tag that only
//     does this, so that the color of the last "<color:...>" tag returns.
//   - The outline of the font is a setting of the client. The server cannot
//     remove it.
//-----------------------------------------------------------------------------

// A bottomprint is one network string, so it cannot be longer than this.
$IDR::HUD::MaxLength = 255;

function IDRHud::repeat(%text, %count)
{
	%result = "";
	for (%i = 0; %i < %count; %i++)
		%result = %result @ %text;
	return %result;
}

// Returns a bar for %health of %full, with %chars dashes on each side of the
// number, in the font size %size. %prefix is a tag that goes before the first
// dash.
function IDRHud::bar(%size, %chars, %health, %full, %prefix)
{
	%fraction = 0;
	if (%full > 0)
		%fraction = mClampF(%health / %full, 0, 1);
	%number = getMax(0, mCeil(%health));

	%filled = mCeil(%fraction * %chars);
	// Completely full only at full health, so that damage always shows.
	if (%fraction < 1 && %filled >= %chars)
		%filled = %chars - 1;
	// Any health shows.
	if (%number > 0 && %filled < 1)
		%filled = 1;

	%color = "\c2";
	if (%fraction <= $IDR::HUD::LowHealthFraction)
		%color = "\c0";

	// The byte 97 is the em dash. Dashes next to each other make one line. It is
	// the long dash, so a bar needs few characters of the 255.
	%dash = collapseEscape("\\x97");
	%fill = IDRHud::repeat(%dash, %filled);
	%lost = IDRHud::repeat(%dash, %chars - %filled);
	return "<font:arial bold:" @ %size @ ">" @ %prefix @ %lost @ %color @ %fill SPC %number SPC %fill @ "<spop>" @ %lost;
}

// Returns "health TAB full" of the player body of %client. A player with no
// living body has no health.
function IDRHud::playerHealth(%client)
{
	%player = %client.player;
	if (!isObject(%player) || %player.getState() $= "Dead")
		return 0 TAB 1;
	%full = %player.getDataBlock().maxDamage;
	return (%full - %player.getDamageLevel()) TAB %full;
}

// Returns "health TAB full" of the vehicle of %client, or "" on foot.
function IDRHud::vehicleHealth(%client)
{
	%player = %client.player;
	if (!isObject(%player))
		return "";
	%vehicle = %player.getObjectMount();
	if (!isObject(%vehicle) || !(%vehicle.getType() & $TypeMasks::VehicleObjectType))
		return "";
	%full = IDRVehicle::startHealth(%vehicle);
	if (%vehicle.getDamageState() !$= "Enabled")
		return 0 TAB %full;
	return (%vehicle.getDataBlock().maxDamage - %vehicle.getDamageLevel()) TAB %full;
}

// The infinity sign. The byte A5 is this sign in the font "symbol". Other fonts
// of the game cannot show it. A "\c" code ends at the font tag, so it is again.
function IDRHud::infinity()
{
	return "<font:symbol:" @ $IDR::HUD::TextFont @ ">\c6" @ collapseEscape("\\xa5");
}

// Returns the ammo text for the item that %player holds, or "" if it has no
// ammo:
//   gun with a magazine     "magazine / reserve"
//   gun that has no reserve limit (a free gun)   "magazine / infinity"
//   gun that fires from the reserve             "reserve"
//   grenade                 "charges / limit"
function IDRHud::ammoText(%player)
{
	if (!isObject(%player) || %player.getState() $= "Dead")
		return "";
	%image = %player.getMountedImage(0);
	if (!isObject(%image) || !isObject(%image.item))
		return "";
	%item = %image.item;
	// The ammo of a gun is kept for each slot. While a gun goes away, or while
	// the player changes guns, the old image is still mounted but currTool is
	// already -1 or the new slot. Then there is no correct number to show.
	%slot = %player.currTool;
	if (%slot < 0 || !isObject(%player.tool[%slot]) || %player.tool[%slot].getID() != %item.getID())
		return "";

	// Weapon_Grenades
	if (%image.weaponUseCount > 0)
	{
		%charges = %player.weaponCharges[%slot];
		if (%charges $= "")
			%charges = %image.weaponUseCount;
		%limit = IDRShop::roomLimit(%player, %image);
		if (%limit $= "")
			%limit = %image.weaponReserveMax;
		return %charges @ " / " @ %limit;
	}

	// Weapon_AEBase
	if (!isObject(%item.AEType))
		return "";
	%type = %image.AEUseAmmo;
	%unlimited = %item.AENoReserve[%type] || %player.AEInfReserve;
	%reserve = 0;
	if (!%unlimited)
		%reserve = %player.AEReserve[%item.AEType[%type].getID()] + 0;

	if (%item.AEUseReserve[%type])
		return %unlimited ? IDRHud::infinity() : %reserve;

	%magazine = %player.aeAmmo[%slot, %type, 0] + 0;
	if (%unlimited)
		return %magazine @ " / " @ IDRHud::infinity();
	// With no reserve ammo on the server, show the size of the magazine, as
	// Weapon_AEBase does.
	if (!$Pref::AEBase::ReserveAmmo)
		%reserve = %item.aeAmmo[%type];
	return %magazine @ " / " @ %reserve;
}

// Returns the approximate width of %text (digits, "+", ".", "x" and spaces) in
// the font impact at size %size. The numbers are approximate advance widths for a
// size of 1. $IDR::HUD::UnitsPerPixel changes the result to pixels.
function IDRHud::impactWidth(%text, %size)
{
	%width = 0;
	%length = strlen(%text);
	for (%i = 0; %i < %length; %i++)
	{
		%char = getSubStr(%text, %i, 1);
		if (%char $= " ")
			%width += 0.176;
		else if (%char $= "1")
			%width += 0.381;
		else if (%char $= ".")
			%width += 0.17;
		else if (%char $= "x")
			%width += 0.38;
		else
			%width += 0.52;
	}
	return %width * %size;
}

// Returns the placement text of %client, or "" if they do not race. While the 1st
// place bonus applies (scoring/leader_bonus.cs), its multiplier ("x1.5") is after
// the placement.
function IDRHud::placeText(%client)
{
	%place = %client.idrPlace;
	if (%place $= "")
		return "";
	%color = (%place == 1) ? $IDR::HUD::FirstPlaceColor : $IDR::HUD::PlaceColor;
	%text = %color @ IDRPlacement::ordinal(%place);
	// No font tag for the multiplier: the HUD has few characters to spare.
	%multiplier = IDRLeaderBonus::multiplier(%client);
	if (%multiplier > 1)
		%text = %text @ $IDR::HUD::BonusColor @ " x" @ %multiplier;
	return %text;
}

// Returns the position (pixels from the left of the line) at which the placement
// text of %client starts, so that it is in the center of the line. %leftWidth is
// the width of the text before it (see impactWidth). If that text is too long, the
// placement moves to the right.
function IDRHud::placeStart(%client, %leftWidth)
{
	// The two letters after the number are approximately 0.73 wide.
	%width = IDRHud::impactWidth(%client.idrPlace, $IDR::HUD::PlaceFont) + 0.73 * $IDR::HUD::PlaceFont;
	%multiplier = IDRLeaderBonus::multiplier(%client);
	if (%multiplier > 1)
		%width += IDRHud::impactWidth(" x" @ %multiplier, $IDR::HUD::PlaceFont);
	%start = $IDR::HUD::LineCenter - %width / $IDR::HUD::UnitsPerPixel / 2;
	return mFloor(getMax(%start, %leftWidth / $IDR::HUD::UnitsPerPixel + 4));
}

// The first line: the score at the left, the placement in the center, the ammo
// at the right. A tab stop puts the placement in the center, so the length of the
// score and the gain does not move it. ("<just:center>" cannot do this: the game
// centers its text in the space AFTER the text before it.)
function IDRHud::topLine(%client)
{
	%font = "<font:impact:" @ $IDR::HUD::TextFont @ ">\c6";
	%score = mFloor(%client.score);
	%text = %font @ %score;
	%width = IDRHud::impactWidth(%score, $IDR::HUD::TextFont);
	// No font tag for the gain: the line has few characters to spare.
	if (%client.idrGain > 0 && getSimTime() < %client.idrGainUntil)
	{
		%gain = " +" @ %client.idrGain;
		%text = %text @ "\c2" @ %gain;
		%width += IDRHud::impactWidth(%gain, $IDR::HUD::TextFont);
	}
	%place = IDRHud::placeText(%client);
	if (%place !$= "")
		%text = "<tab:" @ IDRHud::placeStart(%client, %width) @ ">" @ %text @ "\t<font:impact:" @ $IDR::HUD::PlaceFont @ ">" @ %place;
	%ammo = IDRHud::ammoText(%client.player);
	if (%ammo !$= "")
		%text = %text @ "<just:right>" @ %font @ %ammo;
	return %text;
}

// Returns the full HUD text for %client, with bars that are %cut characters
// shorter on each side than the config values.
function IDRHud::build(%top, %health, %vehicle, %cut)
{
	// The dark color applies from here to the end of the text.
	%dark = "<color:" @ $IDR::HUD::DarkColor @ ">";
	%text = %top @ "<br><just:center>";
	%text = %text @ IDRHud::bar($IDR::HUD::PlayerBarFont, $IDR::HUD::PlayerBarChars - %cut, getField(%health, 0), getField(%health, 1), %dark);
	%text = %text @ "<br>";
	if (%vehicle $= "")
		return %text @ "<font:arial bold:" @ $IDR::HUD::VehicleBarFont @ "> ";
	return %text @ IDRHud::bar($IDR::HUD::VehicleBarFont, $IDR::HUD::VehicleBarChars - %cut, getField(%vehicle, 0), getField(%vehicle, 1), "");
}

// Returns the HUD text for %client, not longer than one network string.
function IDRHud::compose(%client)
{
	%top = IDRHud::topLine(%client);
	%health = IDRHud::playerHealth(%client);
	%vehicle = IDRHud::vehicleHealth(%client);
	%shortest = getMin($IDR::HUD::PlayerBarChars, $IDR::HUD::VehicleBarChars) - 1;
	for (%cut = 0; %cut <= %shortest; %cut++)
	{
		%text = IDRHud::build(%top, %health, %vehicle, %cut);
		if (strlen(%text) <= $IDR::HUD::MaxLength)
			break;
	}
	return %text;
}
