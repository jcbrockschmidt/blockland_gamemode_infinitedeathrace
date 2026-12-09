//-----------------------------------------------------------------------------
// IDRHealthPickups: the health pickup item (kind "Health" of
// gameplay/pickups.cs). The amount and the size are in config/health.cs. The
// spawn rate, the drop and the other values that all pickups share are in
// config/pickups.cs.
//
// A player on foot who walks into it gets $IDR::Health::Amount health, if the
// player is not at maximum health. A vehicle that touches it: if at least one
// player in the vehicle is not at maximum health, every player in it gets the
// same amount (as if each had taken it alone). Bots never take it.
//
// A player who gets health also gets a slight white flash of the screen (see
// $IDR::Health::WhiteOut).
//
// A player who gets health shows the Love effect: hearts that rise from the head,
// as the /love emote of Emote_Love does. The effect has its own datablocks here,
// so it does not need Emote_Love (it uses the heart texture of the base game).
//
// The model is the "Plus" model of Item_HealthPickups (see README.md).
//-----------------------------------------------------------------------------

datablock ParticleData(IDRHealHeartParticle)
{
	dragCoefficient = 5.0;
	gravityCoefficient = -0.2;
	inheritedVelFactor = 0.0;
	constantAcceleration = 0.0;
	lifetimeMS = 1000;
	lifetimeVarianceMS = 500;
	useInvAlpha = false;
	textureName = "base/data/particles/heart";
	colors[0] = "0.8 0.0 0.0 0.7";
	colors[1] = "1.0 0.0 0.0 0.5";
	colors[2] = "0.8 0.0 0.8 0.0";
	sizes[0] = 0.4;
	sizes[1] = 0.6;
	sizes[2] = 0.4;
	times[0] = 0.0;
	times[1] = 0.2;
	times[2] = 1.0;
};

datablock ParticleEmitterData(IDRHealHeartEmitter)
{
	ejectionPeriodMS = 35;
	periodVarianceMS = 0;
	ejectionVelocity = 0.5;
	ejectionOffset = 1.0;
	velocityVariance = 0.49;
	thetaMin = 0;
	thetaMax = 120;
	phiReferenceVel = 0;
	phiVariance = 360;
	overrideAdvance = false;
	particles = "IDRHealHeartParticle";
};

// An image on the head slot that shows the emitter for a short time.
datablock ShapeBaseImageData(IDRHealHeartImage)
{
	shapeFile = "base/data/shapes/empty.dts";
	emap = false;
	mountPoint = $HeadSlot;

	stateName[0] = "Ready";
	stateTransitionOnTimeout[0] = "Hearts";
	stateTimeoutValue[0] = 0.01;

	stateName[1] = "Hearts";
	stateTransitionOnTimeout[1] = "Done";
	stateWaitForTimeout[1] = true;
	stateTimeoutValue[1] = 0.8;
	stateEmitter[1] = IDRHealHeartEmitter;
	stateEmitterTime[1] = 0.8;

	stateName[2] = "Done";
	stateScript[2] = "onDone";
};

function IDRHealHeartImage::onDone(%this, %obj, %slot)
{
	%obj.unMountImage(%slot);
}

datablock ItemData(IDRHealthPickupItem)
{
	category = "Item";
	shapeFile = "Add-Ons/Gamemode_Infinite_Death_Race/shapes/health_pickup/plus.dts";
	mass = 1;
	density = 0.2;
	elasticity = 0.2;
	friction = 0.6;
	emap = true;
	rotate = true;
	uiName = "IDR Health Pickup";
	doColorShift = false;
	canDrop = false;

	// The sound at a pickup (the light switch of the base game, see
	// IDRPickups::consume).
	idrPickupSound = lightOnSound;
};

IDRPickups::register("Health", "IDRHealthPickupItem", "Health");

function IDRHealthPickupItem::onAdd(%this, %obj)
{
	Parent::onAdd(%this, %obj);
	IDRPickups::onAdd(%obj);
}

function IDRHealthPickupItem::onPickup(%this, %obj, %player, %amount)
{
	return IDRPickups::onPickup(%obj, %player);
}

// Returns true if %player is not at maximum health.
function IDRHealthPickups::needs(%player)
{
	return %player.getDamageLevel() > 0;
}

// Heals %player. Returns true if the player got health.
function IDRHealthPickups::give(%player)
{
	%level = %player.getDamageLevel();
	if (%level <= 0)
		return false;
	%player.setDamageLevel(getMax(0, %level - $IDR::Health::Amount));
	// Slot 3 is the slot of the emotes.
	%player.mountImage(IDRHealHeartImage, 3);
	// A short white flash of the screen of the player.
	if ($IDR::Health::WhiteOut > 0)
		%player.setWhiteOut($IDR::Health::WhiteOut);
	return true;
}

// Kind functions of gameplay/pickups.cs.
function IDRPickup_Health_needs(%player)
{
	return IDRHealthPickups::needs(%player);
}

function IDRPickup_Health_give(%player)
{
	return IDRHealthPickups::give(%player);
}

function IDRPickup_Health_takeOnFoot(%item, %player)
{
	return IDRHealthPickups::give(%player);
}

function IDRPickup_Health_takeByVehicle(%item, %vehicle)
{
	return IDRPickups::takeByRiders(%item, %vehicle, "Health");
}
