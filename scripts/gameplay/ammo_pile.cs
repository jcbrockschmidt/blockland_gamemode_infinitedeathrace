//-----------------------------------------------------------------------------
// IDRAmmoPiles: the ammo pile item (kind "AmmoPile" of gameplay/pickups.cs).
// The amounts are in config/ammo.cs. The spawn rate, the drop and the other
// values that all pickups share are in config/pickups.cs.
//
// A pile gives reserve ammo of every AEBase ammo type, and charges for the
// grenades that a player carries. Only members of the gamemode minigame get ammo.
// A pile is taken only if a player needs it (see IDRAmmoPiles::needs): ammo for
// a type that no carried weapon uses is not a need.
//
// A vehicle that touches a pile: if at least one player in it needs the pile,
// every player in it gets the full amount.
//
// The model and the textures are from Tier+Tactical (see README.md).
//-----------------------------------------------------------------------------

datablock ItemData(IDRAmmoPileItem)
{
	category = "Item";
	shapeFile = "Add-Ons/Gamemode_Infinite_Death_Race/shapes/ammo_pile/ammo_pile.dts";
	mass = 1;
	density = 0.2;
	elasticity = 0.2;
	friction = 0.6;
	emap = true;
	rotate = true;
	uiName = "IDR Ammo Pile";
	doColorShift = false;
	colorShiftColor = "0.471 0.471 0.471 1.000";
	canDrop = false;
};

IDRPickups::register("AmmoPile", "IDRAmmoPileItem", "Ammo Pile");

function IDRAmmoPileItem::onAdd(%this, %obj)
{
	Parent::onAdd(%this, %obj);
	IDRPickups::onAdd(%obj);
}

function IDRAmmoPileItem::onPickup(%this, %obj, %player, %amount)
{
	return IDRPickups::onPickup(%obj, %player);
}

//-----------------------------------------------------------------------------
// Give and take
//-----------------------------------------------------------------------------

// Returns the number of rounds of the ammo datablock %type that one pile gives.
function IDRAmmoPiles::rounds(%type)
{
	%rounds = $IDR::AmmoPile::Rounds[%type.getName()];
	if (%rounds $= "")
		%rounds = mCeil(%type.AERefill * $IDR::AmmoPile::DefaultRefills);
	return %rounds;
}

// Returns true if a weapon or grenade that %player carries is not full, and a
// pile gives ammo for it. A gun with unlimited ammo needs nothing.
function IDRAmmoPiles::needs(%player)
{
	%slots = %player.getDatablock().maxTools;
	for (%i = 0; %i < %slots; %i++)
	{
		%data = %player.tool[%i];
		if (!isObject(%data))
			continue;
		if (IDRInventory::usesCharges(%data))
		{
			if ($IDR::AmmoPile::GrenadeCharges > 0 && IDRInventory::charges(%player, %i) < %data.image.weaponReserveMax)
				return true;
			continue;
		}
		if (!$Pref::AEBase::ReserveAmmo || %player.AEInfReserve || !isObject(%data.AEType))
			continue;
		// The main ammo type "", then each word of AEAmmoTypes.
		%typeCount = getWordCount(%data.AEAmmoTypes);
		for (%t = -1; %t < %typeCount; %t++)
		{
			%word = "";
			if (%t >= 0)
				%word = getWord(%data.AEAmmoTypes, %t);
			if (%data.AENoReserve[%word] || !isObject(%data.AEType[%word]))
				continue;
			%type = %data.AEType[%word].getID();
			if (IDRAmmoPiles::rounds(%type) > 0 && %player.AEReserve[%type] < %type.AEMax)
				return true;
		}
	}
	return false;
}

// Gives the content of one pile to %player. Returns true if the player got
// something.
function IDRAmmoPiles::give(%player)
{
	%client = %player.client;
	if (!isObject(%client) || !IDRMinigame::isMember(%client) || %player.getState() $= "Dead")
		return false;
	%changed = false;

	// AEAmmoSet has every loaded ammo type, and the "all ammo" item.
	if ($Pref::AEBase::ReserveAmmo && isObject(AEAmmoSet))
	{
		%count = AEAmmoSet.getCount();
		for (%i = 0; %i < %count; %i++)
		{
			%type = AEAmmoSet.getObject(%i);
			if (%type.AEAmmo $= "ALL")
				continue;
			%old = %player.AEReserve[%type] + 0;
			%new = getMin(%old + IDRAmmoPiles::rounds(%type), %type.AEMax);
			if (%new <= %old)
				continue;
			%player.AEReserve[%type] = %new;
			%changed = true;
		}
	}

	%slots = %player.getDatablock().maxTools;
	for (%i = 0; %i < %slots; %i++)
	{
		%data = %player.tool[%i];
		if (!isObject(%data) || !IDRInventory::usesCharges(%data))
			continue;
		%old = IDRInventory::charges(%player, %i);
		%new = getMin(%old + $IDR::AmmoPile::GrenadeCharges, %data.image.weaponReserveMax);
		if (%new <= %old)
			continue;
		%player.weaponCharges[%i] = %new;
		%changed = true;
	}

	if (%changed)
		%player.AENotifyAmmo(1);  // the pickup sound and the ammo display of AEBase
	return %changed;
}

// Kind functions of gameplay/pickups.cs.
function IDRPickup_AmmoPile_needs(%player)
{
	return IDRAmmoPiles::needs(%player);
}

function IDRPickup_AmmoPile_give(%player)
{
	return IDRAmmoPiles::give(%player);
}

function IDRPickup_AmmoPile_takeOnFoot(%item, %player)
{
	return IDRAmmoPiles::needs(%player) && IDRAmmoPiles::give(%player);
}

function IDRPickup_AmmoPile_takeByVehicle(%item, %vehicle)
{
	return IDRPickups::takeByRiders(%item, %vehicle, "AmmoPile");
}
