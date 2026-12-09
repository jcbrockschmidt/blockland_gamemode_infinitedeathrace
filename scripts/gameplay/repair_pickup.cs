//-----------------------------------------------------------------------------
// IDRRepairPickups: the vehicle repair item (kind "Repair" of
// gameplay/pickups.cs). The amount and the size are in config/health.cs. The
// spawn rate, the drop and the other values that all pickups share are in
// config/pickups.cs.
//
// Only a vehicle that carries at least one player can take it, and only if the
// vehicle is not at maximum health. A player on foot and a bot jeep never take
// it. It gives $IDR::Repair::Percent percent of the maximum health of the
// vehicle.
//
// A vehicle that is repaired shows the wrench effect (sparks and a puff, the
// explosion of the wrench projectile of the base game) at its center.
//
// The model is the wrench item of the base game.
//-----------------------------------------------------------------------------

datablock ItemData(IDRRepairPickupItem)
{
	category = "Item";
	shapeFile = "base/data/shapes/wrench.dts";
	mass = 1;
	density = 0.2;
	elasticity = 0.2;
	friction = 0.6;
	emap = true;
	rotate = true;
	uiName = "IDR Vehicle Repair";
	doColorShift = true;
	colorShiftColor = "0.471 0.471 0.471 1.000";
	canDrop = false;

	// Extra height above the road (read by IDRPickups::createOnBrick). The origin
	// of the wrench model is in the middle of its tall box, so at scale 2 the
	// model is in the road without it.
	idrHeightOffset = 1.8;

	// The sound at a pickup (the wrench hit of the base game).
	idrPickupSound = wrenchHitSound;
};

IDRPickups::register("Repair", "IDRRepairPickupItem", "Vehicle Repair");

function IDRRepairPickupItem::onAdd(%this, %obj)
{
	Parent::onAdd(%this, %obj);
	IDRPickups::onAdd(%obj);
}

// A player on foot takes nothing.
function IDRRepairPickupItem::onPickup(%this, %obj, %player, %amount)
{
	return false;
}

// Returns true if %vehicle is intact and not at maximum health.
function IDRRepairPickups::needs(%vehicle)
{
	return %vehicle.getDamageState() $= "Enabled" && %vehicle.getDamageLevel() > 0;
}

// Repairs %vehicle.
function IDRRepairPickups::give(%vehicle)
{
	%amount = %vehicle.getDataBlock().maxDamage * $IDR::Repair::Percent / 100;
	%vehicle.setDamageLevel(getMax(0, %vehicle.getDamageLevel() - %amount));
	IDRRepairPickups::effect(%vehicle);
}

// Shows the wrench effect at %vehicle: the wrench projectile of the base game,
// which explodes at once at the center of the vehicle.
function IDRRepairPickups::effect(%vehicle)
{
	if (!isObject(wrenchProjectile))
		return;
	%p = new Projectile()
	{
		dataBlock = wrenchProjectile;
		initialVelocity = "0 0 0";
		initialPosition = %vehicle.getWorldBoxCenter();
		sourceObject = %vehicle;
		sourceSlot = 0;
	};
	if (!isObject(%p))
		return;
	%scale = $IDR::Repair::EffectScale;
	%p.setScale(%scale SPC %scale SPC %scale);
	MissionCleanup.add(%p);
}

// Kind functions of gameplay/pickups.cs.
function IDRPickup_Repair_takeOnFoot(%item, %player)
{
	return false;
}

function IDRPickup_Repair_takeByVehicle(%item, %vehicle)
{
	if (!IDRRepairPickups::needs(%vehicle))
		return false;
	// A vehicle of bots only does not take it.
	%riders = IDRVehicle::riders(%vehicle);
	%count = getWordCount(%riders);
	for (%i = 0; %i < %count; %i++)
	{
		%rider = getWord(%riders, %i);
		if (IDRPickups::isLiveMember(%rider) && IDRPickups::canTake(%item, %rider))
		{
			IDRRepairPickups::give(%vehicle);
			return true;
		}
	}
	return false;
}
