//-----------------------------------------------------------------------------
// IDRGunners: hostile bots with a gun in a passenger seat of bot jeeps. All
// values are in config/bots.cs.
//
// IDRBots::spawn calls maybeAdd() for each new bot jeep. A gunner is an
// AIPlayer in mount node $IDR::Gunner::Seat. It does not drive. It shoots the
// nearest racer (a player or a bot driver, see racers.cs) that it can see, but
// not the driver of its own jeep: the bots of one jeep are a team (.idrTeam, see
// bots.cs).
//
// The AI is in this file, not in Bot_Hole: Bot_Hole moves its bots, and a gunner
// must stay in its seat.
//
// Gun: $IDR::Gunner::Gun, or a random gun of the shop list, but no grenade. A gun
// with a lower price is more likely (see randomGun). The gunner has unlimited
// reserve ammo, but it must reload.
//
// A gunner does no damage to its own team: its driver, the jeep of the team, and
// itself (package below). This includes the damage of its own explosions.
//
// When its jeep is destroyed or deleted, the gunner hops out, follows the road
// on foot (IDRBots::steer) and continues to shoot. The driver of that jeep also
// becomes a gunner on foot (takeDriver), with a gun. After
// $IDR::Gunner::FootLifeMS on foot, a gunner gives up (giveUp): it makes the
// Hate emote and jumps off the road into the water. A stuck gunner on foot kills
// itself, the same as a driver (IDRBots::isStuck). A jeep with a live gunner is
// not deleted as an abandoned jeep (IDRBots::updateWrecks).
//
// A gunner counts as a bot for scores, ammo drops and hazards (.isIDRBot). It is
// not a racer, and it is not in $IDR::BotSet. A former driver keeps the points
// type "Driver".
//-----------------------------------------------------------------------------

cancel($IDR::Gunner::TickSchedule);
$IDR::Gunner::TickSchedule = 0;

// Makes the set and starts the update loop. It is safe to call again.
function IDRGunners::init()
{
	if (!isObject($IDR::GunnerSet))
		$IDR::GunnerSet = new SimSet();
	cancel($IDR::Gunner::TickSchedule);
	$IDR::Gunner::TickSchedule = schedule($IDR::Gunner::ThinkMS, 0, "IDRGunnerTick");
}

// A plain name (no namespace), so that schedule() can call it.
function IDRGunnerTick()
{
	cancel($IDR::Gunner::TickSchedule);
	IDRGunners::update();
	$IDR::Gunner::TickSchedule = schedule($IDR::Gunner::ThinkMS, 0, "IDRGunnerTick");
}

// Deletes every gunner. IDRBots::clearAll calls this.
function IDRGunners::clearAll()
{
	if (!isObject($IDR::GunnerSet))
		return;
	for (%i = $IDR::GunnerSet.getCount() - 1; %i >= 0; %i--)
		IDRGunners::destroy($IDR::GunnerSet.getObject(%i));
}

function IDRGunners::destroy(%bot)
{
	if (%bot.isMounted())
		%bot.unmount();
	%bot.delete();
}

//-----------------------------------------------------------------------------
// Gun selection
//-----------------------------------------------------------------------------

// Returns the selection weight of a gun with the price %price. PriceOffset keeps
// the weight of a free gun finite.
function IDRGunners::weight(%price)
{
	return 1 / (%price + getMax(1, $IDR::Gunner::PriceOffset));
}

// Returns the gun item of a new gunner, or 0: $IDR::Gunner::Gun, else a random gun.
function IDRGunners::gun()
{
	if ($IDR::Gunner::Gun !$= "")
		return isObject($IDR::Gunner::Gun) ? $IDR::Gunner::Gun.getId() : 0;
	return IDRGunners::randomGun();
}

// Returns a random gun item of the shop list, or 0. The chance of each gun is in
// proportion to 1 / (price + PriceOffset). Grenades are not guns.
function IDRGunners::randomGun()
{
	%count = 0;
	%total = 0;
	for (%i = 0; %i < $IDR::ShopRow::Count; %i++)
	{
		%name = $IDR::ShopRow::Name[%i];
		if (!isObject(%name) || !isObject(%name.image) || IDRInventory::usesCharges(%name))
			continue;
		%item[%count] = %name;
		%total += IDRGunners::weight($IDR::ShopRow::Price[%name]);
		%upTo[%count] = %total;
		%count++;
	}
	if (%count == 0)
		return 0;
	%roll = getRandom() * %total;
	for (%i = 0; %i < %count - 1; %i++)
	{
		if (%roll < %upTo[%i])
			break;
	}
	return %item[%i].getId();
}

//-----------------------------------------------------------------------------
// Spawn
//-----------------------------------------------------------------------------

// With the chance $IDR::Gunner::Chance, puts a gunner into the bot jeep
// %vehicle. %seg is the first road segment of the jeep.
function IDRGunners::maybeAdd(%vehicle, %seg)
{
	if (getRandom() >= $IDR::Gunner::Chance)
		return 0;
	return IDRGunners::add(%vehicle, %seg);
}

// Puts a gunner into the bot jeep %vehicle, in the team of the jeep. Returns the
// gunner, or 0.
function IDRGunners::add(%vehicle, %seg)
{
	%gun = IDRGunners::gun();
	%seat = $IDR::Gunner::Seat;
	if (!isObject(%gun) || !isObject($IDR::GunnerSet) || isObject(%vehicle.getMountNodeObject(%seat)))
		return 0;

	// As in IDRVehicle::create: no current quota object.
	%oldQuota = IDRQuota::suspend();
	%bot = new AIPlayer()
	{
		dataBlock = $IDR::Bot::PlayerDatablock;
		position = %vehicle.getPosition();
	};
	IDRQuota::restore(%oldQuota);
	if (!isObject(%bot))
	{
		error("Infinite Death Race: IDRGunners::add() -- failed to create the gunner.");
		return 0;
	}
	MissionCleanup.add(%bot);
	$IDR::GunnerSet.add(%bot);

	%bot.isIDRBot = true;
	%bot.idrGunner = true;
	// Without this field, ProjectileData::onCollision of the base game ignores a
	// hit from a body with no client: the bullets would do no damage.
	%bot.isBot = true;
	%bot.idrBotType = "Gunner";  // for its points
	%bot.idrTeam = %vehicle.idrTeam;
	%bot.idrVehicle = %vehicle;
	%bot.idrSeg = %seg;
	%bot.miniGame = IDRMinigame();
	%bot.color = %vehicle.color;
	applyDefaultCharacterPrefs(%bot);
	%vehicle.mountObject(%bot, %seat);
	// Weapon_AEBase: a reload never runs out of ammo.
	%bot.AEInfReserve = true;
	%bot.mountImage(%gun.image, 0);
	fixArmReady(%bot);

	echo("Infinite Death Race: gunner" SPC %bot SPC "with" SPC %gun.getName() SPC "in" SPC %vehicle);
	return %bot;
}

//-----------------------------------------------------------------------------
// Update loop
//-----------------------------------------------------------------------------

function IDRGunners::update()
{
	if (!isObject($IDR::GunnerSet) || $IDR::ResetPending || !IDRRoad::isTrackReady())
		return;

	// The targets of findTarget.
	IDRRacers::list();
	// Backward, because of the removal order of SimSet (see chain.cs).
	for (%i = $IDR::GunnerSet.getCount() - 1; %i >= 0; %i--)
	{
		%bot = $IDR::GunnerSet.getObject(%i);
		// The base game removes a dead body.
		if (%bot.getState() $= "Dead")
		{
			%bot.setImageTrigger(0, false);
			$IDR::GunnerSet.remove(%bot);
			continue;
		}
		if (!%bot.idrOnFoot && IDRBots::hasLostVehicle(%bot))
			IDRGunners::bail(%bot);
		if (%bot.getWaterCoverage() > 0)
		{
			IDRHazards::killPlayer(%bot);
			continue;
		}
		if (%bot.idrOnFoot && $IDR::Gunner::FootLifeMS > 0 && getSimTime() - %bot.idrFootTime >= $IDR::Gunner::FootLifeMS)
		{
			IDRGunners::giveUp(%bot);
			continue;
		}
		if (%bot.idrOnFoot && IDRBots::isStuck(%bot, IDRBots::isWaitingForRoad(%bot)))
		{
			IDRBots::suicide(%bot);
			continue;  // the next update removes it
		}
		if (%bot.idrOnFoot)
			IDRBots::steer(%bot);
		// A mounted gunner has the road position of its driver.
		else if (isObject(%bot.idrVehicle.idrBot))
			%bot.idrSeg = %bot.idrVehicle.idrBot.idrSeg;
		IDRGunners::fight(%bot);
	}
}

// Makes %bot leave its jeep and continue on foot.
function IDRGunners::bail(%bot)
{
	%vehicle = %bot.idrVehicle;
	%bot.idrOnFoot = true;
	%bot.idrFootTime = getSimTime();
	%bot.idrVehicle = 0;
	if (%bot.isMounted())
		%bot.unmount();
	if (isObject(%vehicle) && %vehicle.getDamageState() !$= "Enabled")
	{
		%pos = vectorAdd(%vehicle.getPosition(), "0 0" SPC $IDR::Bot::BailHeight);
		%bot.setTransform(%pos SPC "0 0 1 0");
		%bot.setVelocity("0 0" SPC $IDR::Bot::BailUpSpeed);
		%bot.invulnerable = true;
		schedule(%vehicle.getDataBlock().burnTime + $IDR::Bot::BailProtectExtraMS, %bot, "IDRBotEndProtection", %bot);
	}
	%bot.setControlObject(%bot);
	%bot.playThread(0, "root");
	%bot.setMoveTolerance($IDR::Bot::MoveTolerance);
	%bot.setMoveSlowdown(0);
	%bot.setMoveSpeed($IDR::Bot::FootMoveSpeed);
	// A target at its own position: steer() then selects the next segment.
	%pos = %bot.getPosition();
	%bot.idrTargetX = getWord(%pos, 0);
	%bot.idrTargetY = getWord(%pos, 1);
	%bot.idrWaiting = false;
}

// Makes %bot, a driver whose jeep is lost (IDRBots::bail), a gunner on foot in
// its own team. It gets a gun (gun()). It is no longer a racer.
function IDRGunners::takeDriver(%bot)
{
	$IDR::GunnerSet.add(%bot);
	%bot.idrGunner = true;
	// See add(): without this field, its bullets do no damage.
	%bot.isBot = true;
	IDRGunners::bail(%bot);
	%gun = IDRGunners::gun();
	if (isObject(%gun))
	{
		%bot.AEInfReserve = true;
		%bot.mountImage(%gun.image, 0);
		fixArmReady(%bot);
	}
	echo("Infinite Death Race: driver" SPC %bot SPC "is now a gunner on foot with" SPC (isObject(%gun) ? %gun.getName() : "no gun"));
}

// One update of %bot, a gunner on foot whose time ended (FootLifeMS): it stops
// to shoot, makes the Hate emote, then runs off the nearest edge of the road and
// jumps into the water. The water kills it (update). If it is still alive after
// GiveUpMaxMS, the code kills it.
function IDRGunners::giveUp(%bot)
{
	%now = getSimTime();
	if (%bot.idrGiveUpTime $= "")
	{
		%bot.idrGiveUpTime = %now;
		%bot.idrTarget = 0;
		%bot.setImageTrigger(0, false);
		%bot.clearAim();
		%bot.stop();
		if (isObject(HateImage))
			%bot.emote(HateImage);
		echo("Infinite Death Race: gunner" SPC %bot SPC "gives up at" SPC %bot.getPosition());
		return;
	}
	%age = %now - %bot.idrGiveUpTime;
	if (%age >= $IDR::Gunner::GiveUpMaxMS)
	{
		IDRHazards::killPlayer(%bot);
		return;
	}
	if (%age < $IDR::Gunner::GiveUpEmoteMS || %bot.idrJumpOff)
		return;

	// To the nearest edge, and past it.
	%bot.idrJumpOff = true;
	%pos = %bot.getPosition();
	%project = IDRRoad::project(getWord(%pos, 0), getWord(%pos, 1));
	if (%project $= "none")
		return;
	%pose = IDRRoad::pose(getWord(%project, 0));
	%side = getWord(%project, 1) >= 0 ? 1 : -1;
	%offset = %side * (getWord(%pose, 3) / 2 + $IDR::Gunner::GiveUpRunPast);
	%xy = IDRMath::pointAtOffset(getWord(%pose, 0), getWord(%pose, 1), getWord(%pose, 2), %offset);
	%bot.setMoveSpeed(1.0);
	%bot.setMoveDestination(%xy SPC $IDR::Grid::RoadTopZ);
	%bot.setJumping(true);
}

//-----------------------------------------------------------------------------
// Combat
//-----------------------------------------------------------------------------

// Makes %bot aim at the world point %point.
//
// For a mounted body, the engine adds the turn of the vehicle to the aim
// (measured 2026-12-05 in a jeep). Thus, give it a point that has the direction
// to %point in the frame of the vehicle: x = right, y = forward.
function IDRGunners::aimAt(%bot, %point)
{
	%vehicle = %bot.idrVehicle;
	if (isObject(%vehicle))
	{
		%eye = %bot.getEyePoint();
		%d = vectorSub(%point, %eye);
		%f = %vehicle.getForwardVector();
		%fx = getWord(%f, 0);
		%fy = getWord(%f, 1);
		%len = mSqrt(%fx * %fx + %fy * %fy);
		if (%len > 0)
		{
			%fx /= %len;
			%fy /= %len;
			%right = getWord(%d, 0) * %fy - getWord(%d, 1) * %fx;
			%ahead = getWord(%d, 0) * %fx + getWord(%d, 1) * %fy;
			%point = vectorAdd(%eye, %right SPC %ahead SPC getWord(%d, 2));
		}
	}
	%bot.setAimLocation(%point);
}

// Returns the nearest racer body of the last IDRRacers::list() that %bot can see
// within SightRange and that is not in its team, or 0. getHackPosition is the
// middle of a body. getWorldBoxCenter is above its head.
function IDRGunners::findTarget(%bot)
{
	%eye = %bot.getEyePoint();
	%best = 0;
	%bestDist = $IDR::Gunner::SightRange;
	%count = $IDR::Racer::Count;
	for (%i = 0; %i < %count; %i++)
	{
		%player = $IDR::Racer::Body[%i];
		// A racer can die during the update.
		if (!isObject(%player) || %player.getState() $= "Dead")
			continue;
		if (%player.idrTeam !$= "" && %player.idrTeam == %bot.idrTeam)
			continue;
		%center = %player.getHackPosition();
		%dist = vectorDist(%eye, %center);
		if (%dist >= %bestDist)
			continue;
		// Only bricks and terrain block the view.
		if (isObject(firstWord(containerRayCast(%eye, %center, $TypeMasks::FxBrickObjectType | $TypeMasks::TerrainObjectType))))
			continue;
		%best = %player;
		%bestDist = %dist;
	}
	return %best;
}

// Returns the point at which %bot aims at %target: it leads the target, which
// moves while the bullet flies, and it adds the aim error of the gunner.
function IDRGunners::aimPoint(%bot, %target)
{
	%image = %bot.getMountedImage(0);
	%center = %target.getHackPosition();
	%velocity = %target.getVelocity();
	%mount = %target.getObjectMount();
	if (isObject(%mount))
		%velocity = %mount.getVelocity();
	if (isObject(%bot.idrVehicle))
		%velocity = vectorSub(%velocity, vectorScale(%bot.idrVehicle.getVelocity(), %image.projectileInheritance));
	%speed = %image.projectileVelocity > 0 ? %image.projectileVelocity : 200;
	%dist = vectorDist(%bot.getEyePoint(), %center);
	%point = vectorAdd(%center, vectorScale(%velocity, %dist / %speed));
	%scale = IDRGunners::gunScale("AimErrorScale", %image);
	return vectorAdd(%point, vectorScale(IDRGunners::aimError(%bot), ($IDR::Gunner::AimError + $IDR::Gunner::AimErrorPerUnit * %dist) * %scale));
}

// Returns the scale of the gun of image %image from the config array
// $IDR::Gunner::<%name>[item name]. A gun with no entry returns 1.
function IDRGunners::gunScale(%name, %image)
{
	if (!isObject(%image) || !isObject(%image.item))
		return 1;
	// Torque stores an array entry as the name plus the index, with no brackets.
	%value = getVariable("$IDR::Gunner::" @ %name @ %image.item.getName());
	return %value $= "" ? 1 : %value;
}

// Returns the direction and relative size of the aim error of %bot, as "x y z"
// with each value from -1 to 1. It stays for AimErrorMS. Thus, the gunner misses
// for some shots in sequence, and not only by a small shake around the target.
function IDRGunners::aimError(%bot)
{
	if (%bot.idrAimError $= "" || getSimTime() - %bot.idrAimErrorTime >= $IDR::Gunner::AimErrorMS)
	{
		%bot.idrAimError = IDRMath::randRange(-1, 1) SPC IDRMath::randRange(-1, 1) SPC IDRMath::randRange(-1, 1);
		%bot.idrAimErrorTime = getSimTime();
	}
	return %bot.idrAimError;
}

// One combat update of %bot: aim, and press or release the trigger. The gunner
// holds the trigger for a short burst, then waits for a random pause. A gun that
// is not automatic fires once for each burst. .idrTriggerNext is the time of the
// next press or release.
function IDRGunners::fight(%bot)
{
	%now = getSimTime();
	%target = IDRGunners::findTarget(%bot);
	if (!isObject(%target))
	{
		%bot.idrTarget = 0;
		%bot.idrTriggerDown = false;
		%bot.setImageTrigger(0, false);
		%bot.clearAim();
		return;
	}
	if (%target != %bot.idrTarget)
	{
		%bot.idrTarget = %target;
		// A new target does not end a pause early.
		%bot.idrTriggerNext = getMax(%bot.idrTriggerNext, %now + $IDR::Gunner::ReactionMS);
		%bot.idrTriggerDown = false;
		%bot.setImageTrigger(0, false);
	}
	IDRGunners::aimAt(%bot, IDRGunners::aimPoint(%bot, %target));

	if (%now < %bot.idrTriggerNext)
		return;
	%bot.idrTriggerDown = !%bot.idrTriggerDown;
	if (%bot.idrTriggerDown)
		%bot.idrTriggerNext = %now + $IDR::Gunner::BurstMS;
	else
		%bot.idrTriggerNext = %now + IDRMath::randRange($IDR::Gunner::PauseMinMS, $IDR::Gunner::PauseMaxMS) * IDRGunners::gunScale("PauseScale", %bot.getMountedImage(0));
	%bot.setImageTrigger(0, %bot.idrTriggerDown);
}

//-----------------------------------------------------------------------------
// Hooks
//-----------------------------------------------------------------------------

// Returns the gunner that caused damage with %sourceObject (the gunner, or its
// projectile), or 0.
function IDRGunners::shooter(%sourceObject)
{
	if (!isObject(%sourceObject))
		return 0;
	if (%sourceObject.idrGunner)
		return %sourceObject;
	%source = %sourceObject.sourceObject;
	if (isObject(%source) && %source.idrGunner)
		return %source;
	return 0;
}

// Returns true if the damage from %sourceObject to %obj (a body or a vehicle) is
// the damage of a gunner to its own team.
function IDRGunners::isTeamDamage(%obj, %sourceObject)
{
	if (!isObject(%obj) || %obj.idrTeam $= "")
		return false;
	%shooter = IDRGunners::shooter(%sourceObject);
	return isObject(%shooter) && %shooter.idrTeam == %obj.idrTeam;
}

package IDRGunnersPackage
{
	function Armor::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType)
	{
		// Damage with the body itself as the source (water, a hazard) stays.
		if (%sourceObject != %obj && IDRGunners::isTeamDamage(%obj, %sourceObject))
			return;
		Parent::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType);
	}

	function WheeledVehicleData::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType)
	{
		if (IDRGunners::isTeamDamage(%obj, %sourceObject))
			return;
		Parent::Damage(%data, %obj, %sourceObject, %position, %damage, %damageType);
	}
};
activatePackage(IDRGunnersPackage);
