//-----------------------------------------------------------------------------
// IDRWalkers: groups of bots on foot on the track. All values are in
// config/bots.cs. The AI drivers in jeeps are in bots.cs.
//
// The AI is the "hole bot" AI of the base game (Add-Ons/Bot_Hole). Bot_Hole does
// the search for a target, the chase, the aim, the use of the weapon and the
// answer to damage (AIPlayer::hLoop, hFollowPlayer, packages on
// Armor::Damage and Armor::onCollision). A walker is an AIPlayer with the fields
// that fxDTSBrick::spawnHoleBot gives to a hole bot. It has no bot brick: its
// .spawnBrick is the public owner brick (IDRVehicle::publicOwnerBrick), which is
// not a bot brick, so Bot_Hole never respawns a walker.
//
// A group is hostile or passive:
//   - All members of a hostile group hold the same weapon. They attack every
//     player that they see.
//   - A passive group holds nothing. It does not search for players and does not
//     react to damage. It only walks.
//   - Walkers never attack bots in jeeps.
//
// This file adds only what Bot_Hole does not have:
//   - Movement on the road. The wander of Bot_Hole does not know the road, and
//     walks into the water. It is off. A walker with no target walks to random
//     points of the road segment nearest to it.
//   - The group spawn.
//
// Spawn: walkers are part of new road. They do not spawn on a timer near the
// leader, as the bots in jeeps do (bots.cs). generation_loop.cs calls plan() for
// each new checkpoint. One group per SpacingMin to SpacingMax of main road. The
// group appears when the checkpoint is armed (its bricks exist). Fork branches
// and sections with an obstacle get no group.
//   - Damage of the hammer. The base hammer does nothing if its holder has no
//     client.
//
// A walker counts as a bot for scores, ammo drops and hazards (.isIDRBot).
// A vehicle can run it over, and it never gets into one (.idrOnFoot, see the
// package in bots.cs).
//-----------------------------------------------------------------------------

datablock PlayerData(IDRWalkerBot : PlayerStandardArmor)
{
	uiName = "";
	canJet = 0;
	minJetEnergy = 0;
	jetEnergyDrain = 0;
	maxItems = 0;
	maxWeapons = 0;
	maxTools = 0;
	rideable = false;
	canRide = false;
	jumpSound = "";
	maxDamage = 100;

	// Bot_Hole reads these from the datablock.
	isHoleBot = 1;
	hName = "Walker";
	hTickRate = 1500;
	hShootTimes = 3;
};

cancel($IDR::Walker::TickSchedule);
$IDR::Walker::TickSchedule = 0;

// Makes the set and starts the update loop. It is safe to call again.
function IDRWalkers::init()
{
	if (!isObject($IDR::WalkerSet))
		$IDR::WalkerSet = new SimSet();
	cancel($IDR::Walker::TickSchedule);
	$IDR::Walker::TickSchedule = schedule($IDR::Walker::UpdateMS, 0, "IDRWalkerTick");
}

// A plain name (no namespace), so that schedule() can call it.
function IDRWalkerTick()
{
	cancel($IDR::Walker::TickSchedule);
	IDRWalkers::update();
	$IDR::Walker::TickSchedule = schedule($IDR::Walker::UpdateMS, 0, "IDRWalkerTick");
}

// Deletes every walker. A minigame reset calls this (hooks.cs).
function IDRWalkers::clearAll()
{
	if (!isObject($IDR::WalkerSet))
		return;
	%count = $IDR::WalkerSet.getCount();
	for (%i = %count - 1; %i >= 0; %i--)
		$IDR::WalkerSet.getObject(%i).delete();
	echo("Infinite Death Race: IDRWalkers::clearAll() deleted" SPC %count SPC "walker(s).");
}

function IDRWalkers::update()
{
	if (!isObject($IDR::WalkerSet) || $IDR::ResetPending || !IDRRoad::isTrackReady())
		return;

	// Backward, because a removal moves the last element into the removed slot.
	for (%i = $IDR::WalkerSet.getCount() - 1; %i >= 0; %i--)
	{
		%bot = $IDR::WalkerSet.getObject(%i);
		if (%bot.getState() !$= "Dead" && %bot.getWaterCoverage() > 0)
			IDRHazards::killPlayer(%bot);
		// The base game removes a dead body. A walker whose road a prune
		// removed falls into the water and dies.
		if (%bot.getState() $= "Dead")
			$IDR::WalkerSet.remove(%bot);
	}
}

//-----------------------------------------------------------------------------
// Spawn
//-----------------------------------------------------------------------------

// Returns a random word of $IDR::Walker::Weapons that is an item with an image,
// or 0.
function IDRWalkers::randomWeapon()
{
	%count = getWordCount($IDR::Walker::Weapons);
	%valid = 0;
	for (%i = 0; %i < %count; %i++)
	{
		%name = getWord($IDR::Walker::Weapons, %i);
		if (!isObject(%name) || !isObject(%name.image))
			continue;
		%item[%valid] = %name;
		%valid++;
	}
	if (%valid == 0)
		return 0;
	return %item[getRandom(0, %valid - 1)];
}

function IDRWalkers::spacing()
{
	return IDRMath::randRange($IDR::Walker::SpacingMin, $IDR::Walker::SpacingMax);
}

// Decides if the section of checkpoint %cp gets a group, and where. %p2 is the
// end node of the segment, and %sample a road sample near its middle, as
// "x y heading width arclen". The chain keeps the arclen of its next group. Thus,
// the first group is at least SpacingMin from the start of the road.
function IDRWalkers::plan(%chain, %cp, %p2, %sample)
{
	// The walk of a walker knows only the main road.
	if (%chain != $IDR::Road::Main || %sample $= "")
		return;
	%arclen = getWord(%sample, 4);
	if (%chain.idrNextWalkers $= "")
		%chain.idrNextWalkers = %arclen + IDRWalkers::spacing();
	// A section with an obstacle gets no group: the next section gets it.
	if (%arclen < %chain.idrNextWalkers || %p2.obstacleType !$= "")
		return;
	%cp.idrWalkerSample = %sample;
	%chain.idrNextWalkers = %arclen + IDRWalkers::spacing();
}

// Checkpoint listener: the road of the section exists.
function IDRWalkers_onArmed(%cp)
{
	if (%cp.idrWalkerSample !$= "")
		IDRWalkers::spawnGroup(%cp.idrWalkerSample);
}

IDRCheckpoints::addListener("IDRWalkers");

// Spawns one group at the road sample %sample ("x y heading width arclen").
// Returns the number of walkers that it made.
function IDRWalkers::spawnGroup(%sample)
{
	%room = $IDR::Walker::MaxAlive - $IDR::WalkerSet.getCount();
	%min = getMax(1, $IDR::Walker::GroupMin);
	%size = getMin(getRandom(%min, getMax(%min, $IDR::Walker::GroupMax)), %room);
	if (%size <= 0)
		return 0;

	%heading = getWord(%sample, 2);
	%dirX = mCos(%heading);
	%dirY = mSin(%heading);
	%half = getMax(0, getWord(%sample, 3) / 2.0 - $IDR::Walker::EdgeMargin);
	%anchor = IDRMath::pointAtOffset(getWord(%sample, 0), getWord(%sample, 1), %heading, IDRMath::randRange(-%half, %half) * 0.5);

	// One shirt color for the group. A hostile group also has one weapon.
	%color = IDRVehicle::randomColor();
	%weapon = 0;
	if (getRandom() < $IDR::Walker::HostileChance)
	{
		%weapon = IDRWalkers::randomWeapon();
		if (!isObject(%weapon))
		{
			error("Infinite Death Race: $IDR::Walker::Weapons has no item that exists:" SPC $IDR::Walker::Weapons);
			return 0;
		}
	}

	// The members stand in rows of two around the anchor.
	%made = 0;
	%spacing = $IDR::Walker::MemberSpacing;
	for (%i = 0; %i < %size; %i++)
	{
		%along = mFloor(%i / 2) * %spacing;
		%side = ((%i % 2) - 0.5) * %spacing;
		%x = getWord(%anchor, 0) + %dirX * %along - %dirY * %side;
		%y = getWord(%anchor, 1) + %dirY * %along + %dirX * %side;
		%z = IDRVehicleSpawn::testPoint(%x, %y, %heading, 0, 0, "road");
		if (%z $= "")
			continue;
		if (isObject(IDRWalkers::spawn(%x SPC %y SPC %z, %color, %weapon)))
			%made++;
	}
	if (%made > 0)
		echo("Infinite Death Race: spawned" SPC %made SPC (isObject(%weapon) ? "hostile (" @ %weapon.getName() @ ")" : "passive") SPC "walker(s) at arclen=" @ getWord(%sample, 4) SPC "alive=" @ $IDR::WalkerSet.getCount());
	return %made;
}

// Spawns one walker at %pos. %weapon is the item of a hostile walker, or 0 for a
// passive walker. Returns the walker, or 0.
function IDRWalkers::spawn(%pos, %color, %weapon)
{
	%brick = IDRVehicle::publicOwnerBrick();
	if (!isObject(%brick))
		return 0;
	%hostile = isObject(%weapon);

	// As in IDRVehicle::create: no current quota object.
	%oldQuota = IDRQuota::suspend();
	// Armor::onAdd of Bot_Hole starts the AI loop in this call. Thus, give all
	// fields here.
	%bot = new AIPlayer()
	{
		dataBlock = IDRWalkerBot;
		position = %pos;
		spawnBrick = %brick;
		miniGame = IDRMinigame();

		isHoleBot = 1;
		idrWalker = 1;
		name = "Walker";
		hName = "Walker";
		hType = %hostile ? "enemy" : "neutral";
		hNeutralAttackChance = 0;
		// A passive walker has no search. Then Bot_Hole also ignores damage to it.
		hSearch = %hostile;
		hSearchRadius = $IDR::Walker::SightRadius;
		hSight = 1;
		hSearchFOV = 0;
		hHearing = 0;
		hAlertOtherBots = %hostile;
		hShoot = %hostile;
		hMaxShootRange = $IDR::Walker::ShootRange;
		hMelee = 0;
		hEmote = 1;
		hMoveSlowdown = 0;
		hMaxMoveSpeed = 1.0;

		// Off: these move a bot with no knowledge of the road edges, or only
		// imitate an idle player.
		hWander = 0;
		hSmoothWander = 0;
		hGridWander = 0;
		hReturnToSpawn = 0;
		hSpawnDist = 0;
		hStrafe = 0;
		hSpazJump = 0;
		hAvoidCloseRange = 0;
		hAvoidObstacles = 0;
		hIdle = 0;
		hIdleAnimation = 0;
		hIdleLookAtOthers = 0;
		hIdleSpam = 0;
		hSpasticLook = 0;
		hAFKOmeter = 1;
	};
	IDRQuota::restore(%oldQuota);
	if (!isObject(%bot))
	{
		error("Infinite Death Race: IDRWalkers::spawn() -- failed to create a walker.");
		return 0;
	}
	MissionCleanup.add(%bot);
	$IDR::WalkerSet.add(%bot);

	%bot.isIDRBot = true;
	%bot.idrBotType = "Walker";  // for its points
	%bot.idrOnFoot = true;
	// The base game and Bot_Hole must not give points for this bot: IDRScore does.
	%bot.hCalledBotDeath = 1;
	%bot.hState = "Wandering";
	%bot.color = %color;  // applyDefaultCharacterPrefs colors the shirt with it
	applyDefaultCharacterPrefs(%bot);
	%bot.setTransform(%pos SPC "0 0 1" SPC (getRandom() * 2 * $pi));
	if (%hostile)
	{
		%bot.mountImage(%weapon.image, 0);
		fixArmReady(%bot);
	}
	return %bot;
}

//-----------------------------------------------------------------------------
// Movement with no target. Bot_Hole calls these two datablock methods.
//-----------------------------------------------------------------------------

// Bot_Hole calls this when the walker chases or flees from a target.
function IDRWalkerBot::onBotFollow(%this, %obj, %target)
{
	%obj.idrFollowTime = getSimTime();
	%obj.setMoveSpeed(1.0);
}

// Bot_Hole calls this once in each AI loop, after its search for a target.
function IDRWalkerBot::onBotLoop(%this, %obj)
{
	// The search of this loop found a target.
	if (%obj.idrFollowTime == getSimTime())
		return;

	// No target now: Bot_Hole does not stop the chase if wander is off.
	%obj.hFollowing = "";
	%obj.hState = "Wandering";
	%obj.setMoveObject(0);
	%obj.setImageTrigger(0, 0);
	%obj.clearAim();

	%seg = IDRWalkers::nearestSegment(%obj.getPosition());
	if (%seg $= "")
	{
		%obj.stop();
		return;
	}
	if (getRandom() >= $IDR::Walker::WalkChance)
	{
		%obj.stop();
		return;
	}
	// A point near the walker, so that the straight line to it stays on the road.
	%t = mClampF(IDRWalkers::segmentFraction(%seg, %obj.getPosition()) + IDRMath::randRange(-0.2, 0.2), 0, 1);
	%point = IDRBots::segmentPoint(%seg, %t, IDRMath::randRange(-1.0, 1.0));
	%obj.setMoveSpeed($IDR::Walker::WalkSpeed);
	%obj.setMoveDestination(getWords(%point, 0, 1) SPC $IDR::Grid::RoadTopZ);
}

// Returns the position of %pos along the chord of the segment that ends at
// absolute index %seg, from 0 to 1.
function IDRWalkers::segmentFraction(%seg, %pos)
{
	%p1 = $IDR::Road::Main.placedAtIndex(%seg - 1);
	%p2 = $IDR::Road::Main.placedAtIndex(%seg);
	%cx = %p2.x - %p1.x;
	%cy = %p2.y - %p1.y;
	%len2 = %cx * %cx + %cy * %cy;
	if (%len2 <= 0)
		return 0;
	return mClampF(((getWord(%pos, 0) - %p1.x) * %cx + (getWord(%pos, 1) - %p1.y) * %cy) / %len2, 0, 1);
}

// Returns the absolute index of the ready segment nearest to %pos, or "" if no
// ready segment is near.
function IDRWalkers::nearestSegment(%pos)
{
	%main = $IDR::Road::Main;
	%best = "";
	%bestDist = $IDR::Walker::MaxReturnDistance;
	for (%seg = %main.placedFirstIndex() + 1; %seg < %main.placedEndIndex(); %seg++)
	{
		if (!IDRBots::segmentReady(%seg))
			continue;
		%p1 = %main.placedAtIndex(%seg - 1);
		%p2 = %main.placedAtIndex(%seg);
		%f = IDRWalkers::segmentFraction(%seg, %pos);
		%dx = %p1.x + (%p2.x - %p1.x) * %f - getWord(%pos, 0);
		%dy = %p1.y + (%p2.y - %p1.y) * %f - getWord(%pos, 1);
		%dist = mSqrt(%dx * %dx + %dy * %dy);
		if (%dist < %bestDist)
		{
			%best = %seg;
			%bestDist = %dist;
		}
	}
	return %best;
}

//-----------------------------------------------------------------------------
// Hooks
//-----------------------------------------------------------------------------

package IDRWalkersPackage
{
	function checkHoleBotTeams(%obj, %target, %neutralAttack, %melee)
	{
		if (%obj.idrWalker && %target.isIDRBot && !%target.idrWalker)
			return 0;
		return Parent::checkHoleBotTeams(%obj, %target, %neutralAttack, %melee);
	}

	// The base function returns early if the holder has no client.
	function hammerImage::onHitObject(%this, %player, %slot, %hitObj, %hitPos, %hitNormal)
	{
		Parent::onHitObject(%this, %player, %slot, %hitObj, %hitPos, %hitNormal);
		if (%player.idrWalker && (%hitObj.getType() & $TypeMasks::PlayerObjectType) && miniGameCanDamage(%player, %hitObj) == 1)
			%hitObj.damage(%player, %hitPos, hammerProjectile.directDamage, $DamageType::HammerDirect);
	}
};
activatePackage(IDRWalkersPackage);
