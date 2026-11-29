//-----------------------------------------------------------------------------
// IDRBots: AI drivers in jeeps.
//
// A bot is an AIPlayer in the driver seat (mount node 0) of a jeep. The base
// Armor::onMount gives the AIPlayer control of the vehicle
// (setControlObject). Thus, the AI moves of the AIPlayer (setMoveDestination,
// setMoveSpeed) drive the jeep. Bot_Hole drives vehicles in the same way.
//
// Bots are NOT players:
//   - They have no client, so they are not in ClientGroup and not minigame
//     members. The checkpoints poll only real clients (see checkpoints.cs).
//     Thus, a bot never advances the track.
//   - Their vehicles are not in $IDR::Vehicles. They are in no player count.
//     Their owner is the public owner (IDRVehicleSpawn::publicOwnerBrick in
//     BrickGroup_888888), the same as for the road bricks.
//   - hazards.cs treats a body with no client as not safe. Thus, water
//     explodes the jeep of a bot, and water kills a bot, the same as for a
//     member.
//
// Spawn: the code keeps $IDR::Bot::Count bots alive. When fewer are alive, it
// spawns one bot each $IDR::Bot::SpawnStaggerMS at most. The spawn point is a
// placed control node of the main chain, about $IDR::Bot::SpawnAhead (plus or
// minus $IDR::Bot::SpawnSpread) ahead of the leader
// (IDRPipeline::leaderArclen), at a random lateral position.
//
// Navigation (simple, for now): the bot drives to a random point in the next
// road segment. A segment is the road between two consecutive placed control
// nodes of the main chain. The point has a random position along the segment
// and a random lateral offset. Thus, bots do not all drive on the same line.
// When the bot is near the point, or has passed it, it selects a random point
// in the segment after that. The bot uses only segments whose checkpoint is
// armed, because then all bricks of the segment exist. If the next segment is
// not ready, the bot stops and waits. Bots stay on the main chain (they never
// take a fork branch). They do not avoid obstacles.
//
// On foot: a bot does not die with its jeep. When the jeep is destroyed (it
// burns and then explodes), the bot hops out (IDRBots::bail) and continues the
// same navigation on foot. A package on WheeledVehicleData::Damage does this at
// the moment of the destruction. The update loop does it for every other way to
// lose the jeep (the jeep is deleted, or the bot is not in its seat). The bot
// takes no damage until the jeep exploded, never gets into a vehicle again, and
// still dies in water. A vehicle can run over and kill a bot on foot, the same
// as a player.
//
// A bot is removed (and later replaced) when it dies or is more than
// $IDR::Bot::DespawnAhead ahead of the leader (no player moves forward). There is intentionally no rule for a bot that is far
// behind or stuck (user decision, 2026-11-28). Such a bot can catch up later. If it does
// not, the prune deletes the road under it (TrailBehind), and it dies in the
// water. A bot whose segments were pruned only waits (segmentReady is false
// for a pruned segment).
//
// Health: a bot jeep spawns with only $IDR::Bot::VehicleHealthFraction of the
// health of its datablock (setDamageLevel).
//
// Abandoned jeeps: the jeep of a bot that died or left it goes to
// $IDR::BotWrecks. It is not part of the bot, so it does not count toward
// $IDR::Bot::Count. A jeep that still works stays for
// $IDR::Bot::VehicleLingerMS. If a player gets in during that time, the jeep is
// "taken": it moves to $IDR::Vehicles (a minigame reset deletes it) and the
// code never deletes it for age. Else the code deletes it when the time ends.
// A jeep that is destroyed explodes on its own.
//
// The segment reference is an ABSOLUTE index into the placed nodes of the main
// chain (IDRChain::placedAtIndex). It stays valid while older nodes are pruned.
//-----------------------------------------------------------------------------

// Globals and global schedules stay after a server stop and start in the same
// game process, and this file runs again at every server start.
cancel($IDR::Bot::TickSchedule);
$IDR::Bot::TickSchedule = 0;
$IDR::Bot::NextSpawnTime = 0;
$IDR::Bot::SpawnCount = 0;
$IDR::Bot::RemoveCount = 0;

// Makes the set and starts the update loop. It is safe to call again.
function IDRBots::init()
{
	if (!isObject($IDR::BotSet))
		$IDR::BotSet = new SimSet();
	if (!isObject($IDR::BotWrecks))
		$IDR::BotWrecks = new SimSet();
	$IDR::Bot::NextSpawnTime = getSimTime() + $IDR::Bot::SpawnStaggerMS;
	cancel($IDR::Bot::TickSchedule);
	$IDR::Bot::TickSchedule = schedule($IDR::Bot::ThinkMS, 0, "IDRBotTick");
	if ($IDR::Bot::DespawnAhead <= $IDR::Bot::SpawnAhead + $IDR::Bot::SpawnSpread)
		error("Infinite Deathrace: $IDR::Bot::DespawnAhead (" @ $IDR::Bot::DespawnAhead @ ") must be more than SpawnAhead + SpawnSpread (" @ ($IDR::Bot::SpawnAhead + $IDR::Bot::SpawnSpread) @ "), else new bots can be deleted immediately.");
	echo("Infinite Deathrace: IDRBots::init() -- count=" @ $IDR::Bot::Count SPC "spawnAhead=" @ $IDR::Bot::SpawnAhead SPC "staggerMS=" @ $IDR::Bot::SpawnStaggerMS SPC "moveSpeed=" @ $IDR::Bot::MoveSpeed);
}

// A plain name (no namespace), so that schedule() can call it.
function IDRBotTick()
{
	cancel($IDR::Bot::TickSchedule);
	IDRBots::update();
	$IDR::Bot::TickSchedule = schedule($IDR::Bot::ThinkMS, 0, "IDRBotTick");
}

// Deletes every bot and its vehicle, also the abandoned jeeps that no player
// took. A minigame reset calls this (hooks.cs). The next spawn is one stagger time later.
function IDRBots::clearAll()
{
	%count = 0;
	if (isObject($IDR::BotSet))
	{
		%count = $IDR::BotSet.getCount();
		for (%i = %count - 1; %i >= 0; %i--)
			IDRBots::destroy($IDR::BotSet.getObject(%i));
	}
	if (isObject($IDR::BotWrecks))
	{
		for (%i = $IDR::BotWrecks.getCount() - 1; %i >= 0; %i--)
			$IDR::BotWrecks.getObject(%i).delete();
	}
	$IDR::Bot::NextSpawnTime = getSimTime() + $IDR::Bot::SpawnStaggerMS;
	echo("Infinite Deathrace: IDRBots::clearAll() deleted" SPC %count SPC "bot(s).");
}

//-----------------------------------------------------------------------------
// Update loop
//-----------------------------------------------------------------------------

function IDRBots::update()
{
	if (!isObject($IDR::BotSet))
		return;
	if ($IDR::ResetPending || !IDRVehicleSpawn::isTrackReady())
		return;

	// Backward, so that a removal does not skip a bot (see the SimSet note in
	// chain.cs: a removal moves the last element into the removed slot).
	for (%i = $IDR::BotSet.getCount() - 1; %i >= 0; %i--)
	{
		%bot = $IDR::BotSet.getObject(%i);
		%reason = IDRBots::removeReason(%bot);
		if (%reason !$= "")
		{
			IDRBots::remove(%bot, %reason);
			continue;
		}
		if (!%bot.idrOnFoot && IDRBots::hasLostVehicle(%bot))
			IDRBots::bail(%bot);
		// The engine reports the entry into a liquid only once. A bot that was
		// still mounted at that moment can get no damage then. Thus, test here
		// too.
		if (%bot.idrOnFoot && %bot.getWaterCoverage() > 0)
		{
			IDRHazards::killPlayer(%bot);
			continue;  // the next update removes it
		}
		IDRBots::steer(%bot);
	}

	IDRBots::updateWrecks();

	if ($IDR::BotSet.getCount() < $IDR::Bot::Count && getSimTime() >= $IDR::Bot::NextSpawnTime && IDRBots::hasMembers())
	{
		$IDR::Bot::NextSpawnTime = getSimTime() + $IDR::Bot::SpawnStaggerMS;
		IDRBots::spawn();
	}
}

// Returns true if the gamemode minigame has a member. Without a player, there
// is no leader to spawn ahead of.
function IDRBots::hasMembers()
{
	%mg = IDRMinigame();
	return isObject(%mg) && %mg.numMembers > 0;
}

// Returns "" if %bot can stay, else a short reason for its removal.
function IDRBots::removeReason(%bot)
{
	if (%bot.getState() $= "Dead")
		return "dead";
	// The position of the bot along the road: the start node of its target
	// segment. That node is "" when it was pruned (the bot is far behind).
	%start = $IDR::Road::Main.placedAtIndex(%bot.idrSeg - 1);
	if (isObject(%start) && %start.arclen > IDRPipeline::leaderArclen() + $IDR::Bot::DespawnAhead)
		return "too far ahead";
	return "";
}

// Removes %bot from the set. A dead body stays until the base game removes it
// (Armor::onDisabled schedules RemoveBody), and its vehicle, if it still has
// one, becomes an abandoned jeep (see leaveVehicle). Else the bot and its
// vehicle are deleted at once.
function IDRBots::remove(%bot, %reason)
{
	$IDR::Bot::RemoveCount++;
	echo("Infinite Deathrace: bot" SPC %bot SPC "removed (" @ %reason @ ") at" SPC %bot.getPosition() SPC "seg=" @ %bot.idrSeg SPC "leaderArclen=" @ IDRPipeline::leaderArclen() SPC "alive=" @ ($IDR::BotSet.getCount() - 1) SPC "spawned=" @ $IDR::Bot::SpawnCount SPC "removed=" @ $IDR::Bot::RemoveCount);
	if (%reason $= "dead")
	{
		$IDR::BotSet.remove(%bot);
		IDRBots::leaveVehicle(%bot.idrVehicle);
		return;
	}
	IDRBots::destroy(%bot);
}

// Deletes %bot and its vehicle at once.
function IDRBots::destroy(%bot)
{
	%vehicle = %bot.idrVehicle;
	if (%bot.isMounted())
		%bot.unmount();
	%bot.delete();
	if (isObject(%vehicle))
		%vehicle.delete();
}

//-----------------------------------------------------------------------------
// Leaving the jeep
//-----------------------------------------------------------------------------

// Returns true if %bot cannot continue to drive.
function IDRBots::hasLostVehicle(%bot)
{
	%vehicle = %bot.idrVehicle;
	if (!isObject(%vehicle))
		return true;
	return %vehicle.getDamageState() !$= "Enabled" || %bot.getObjectMount() != %vehicle;
}

// Makes %bot leave its jeep and continue on foot. If the jeep is destroyed, the
// bot hops out of it.
function IDRBots::bail(%bot)
{
	if (%bot.idrOnFoot || %bot.getState() $= "Dead")
		return;
	%bot.idrOnFoot = true;
	%vehicle = %bot.idrVehicle;
	%bot.idrVehicle = 0;

	if (%bot.isMounted())
		%bot.unmount();
	if (isObject(%vehicle))
	{
		%vehicle.idrBot = 0;
		// A jeep that still works can be here only if the bot already left it.
		// Then the bot is not at the jeep, and the code does not move it.
		if (%vehicle.getDamageState() !$= "Enabled")
		{
			%pos = vectorAdd(%vehicle.getPosition(), "0 0" SPC $IDR::Bot::BailHeight);
			%bot.setTransform(%pos SPC "0 0 1 0");
			%bot.setVelocity("0 0" SPC $IDR::Bot::BailUpSpeed);
			// The explosions of the jeep must not kill the bot.
			%bot.invulnerable = true;
			schedule(%vehicle.getDataBlock().burnTime + $IDR::Bot::BailProtectExtraMS, %bot, "IDRBotEndProtection", %bot);
		}
		IDRBots::leaveVehicle(%vehicle);
	}

	// Control its own body again, not the jeep.
	%bot.setControlObject(%bot);
	%bot.playThread(0, "root");

	%bot.setMoveSpeed($IDR::Bot::FootMoveSpeed);
	// A new move command, now for the body. A waiting bot gets one at its next
	// segment.
	if (!%bot.idrWaiting)
		%bot.setMoveDestination(%bot.idrTargetX SPC %bot.idrTargetY SPC ($IDR::Grid::BaseZ * 2.0));
	echo("Infinite Deathrace: bot" SPC %bot SPC "left jeep" SPC %vehicle SPC "-- on foot at" SPC %bot.getPosition() SPC "seg=" @ %bot.idrSeg);
}

// A plain name, so that schedule() can call it.
function IDRBotEndProtection(%bot)
{
	if (isObject(%bot))
		%bot.invulnerable = false;
}

// Records %vehicle as an abandoned jeep.
function IDRBots::leaveVehicle(%vehicle)
{
	if (!isObject(%vehicle))
		return;
	%vehicle.idrExpireTime = getSimTime() + $IDR::Bot::VehicleLingerMS;
	$IDR::BotWrecks.add(%vehicle);
}

// Returns true if a live player with a client is in %vehicle.
function IDRBots::hasPlayerRider(%vehicle)
{
	for (%i = 0; %i < %vehicle.getMountedObjectCount(); %i++)
	{
		%rider = %vehicle.getMountedObject(%i);
		if (isObject(%rider.client) && %rider.getState() !$= "Dead")
			return true;
	}
	return false;
}

// Hands taken jeeps to $IDR::Vehicles, and deletes working jeeps whose time
// ended. A destroyed jeep stays in the set until it explodes, so that
// clearAll can delete it.
function IDRBots::updateWrecks()
{
	// Backward, because of the removal order of SimSet (see chain.cs).
	for (%i = $IDR::BotWrecks.getCount() - 1; %i >= 0; %i--)
	{
		%vehicle = $IDR::BotWrecks.getObject(%i);
		if (IDRBots::hasPlayerRider(%vehicle))
		{
			$IDR::BotWrecks.remove(%vehicle);
			$IDR::Vehicles.add(%vehicle);
			echo("Infinite Deathrace: a player took the abandoned jeep" SPC %vehicle);
		}
		else if (%vehicle.getDamageState() $= "Enabled" && getSimTime() >= %vehicle.idrExpireTime)
		{
			echo("Infinite Deathrace: abandoned jeep" SPC %vehicle SPC "expired");
			%vehicle.delete();
		}
	}
}

//-----------------------------------------------------------------------------
// Navigation
//-----------------------------------------------------------------------------

// Returns true if the segment that ends at absolute index %seg exists and all
// of its bricks exist (its checkpoint is armed).
function IDRBots::segmentReady(%seg)
{
	%main = $IDR::Road::Main;
	if (%seg < %main.placedFirstIndex() + 1 || %seg >= %main.placedEndIndex())
		return false;
	%cp = %main.placedAtIndex(%seg).checkpoint;
	return isObject(%cp) && %cp.armed;
}

// Returns a point of the segment that ends at absolute index %seg, as
// "x y dirX dirY". %t (0 to 1) is the position along the segment. %side (-1 to
// 1) is the lateral position, as a fraction of the permitted half width
// (positive = left). dir is the unit direction of the road at the point. The
// curve is the same centripetal Catmull-Rom spline as IDRChain::sampleSegment.
function IDRBots::segmentPoint(%seg, %t, %side)
{
	%main = $IDR::Road::Main;
	%first = %main.placedFirstIndex();
	%end = %main.placedEndIndex();
	%p1 = %main.placedAtIndex(%seg - 1);
	%p2 = %main.placedAtIndex(%seg);
	if (%seg - 2 >= %first)
		%p0 = %main.placedAtIndex(%seg - 2);
	else
		%p0 = %p1;
	if (%seg + 1 < %end)
		%p3 = %main.placedAtIndex(%seg + 1);
	else
		%p3 = %p2;

	%knots = IDRMath::centripetalKnots(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y);
	%t0 = getWord(%knots, 0);
	%t1 = getWord(%knots, 1);
	%t2 = getWord(%knots, 2);
	%t3 = getWord(%knots, 3);

	%step = $IDR::Spawn::TangentStep;
	%ta = %t;
	%tb = %t + %step;
	if (%tb > 1.0)
	{
		%ta = %t - %step;
		%tb = %t;
	}
	// Relative to p1, for precision (see IDRMath::centripetalEvalRel).
	%pt = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %t);
	%pt = (%p1.x + getWord(%pt, 0)) SPC (%p1.y + getWord(%pt, 1));
	%pa = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %ta);
	%pb = IDRMath::centripetalEvalRel(%p0.x, %p0.y, %p1.x, %p1.y, %p2.x, %p2.y, %p3.x, %p3.y, %t0, %t1, %t2, %t3, %tb);
	%dx = getWord(%pb, 0) - getWord(%pa, 0);
	%dy = getWord(%pb, 1) - getWord(%pa, 1);
	if (%dx == 0 && %dy == 0)
		%heading = mAtan(%p2.y - %p1.y, %p2.x - %p1.x);  // degenerate case: use the chord
	else
		%heading = mAtan(%dy, %dx);

	%width = %p1.width + (%p2.width - %p1.width) * %t;
	%half = getMax(0, %width / 2.0 - $IDR::Bot::EdgeMargin) * $IDR::Bot::LateralFraction;
	%xy = IDRMath::pointAtOffset(getWord(%pt, 0), getWord(%pt, 1), %heading, %side * %half);
	return %xy SPC mCos(%heading) SPC mSin(%heading);
}

// Sends %bot to a random point in the segment that ends at absolute index %seg.
function IDRBots::setTarget(%bot, %seg)
{
	%point = IDRBots::segmentPoint(%seg, getRandom(), IDRMath::randRange(-1.0, 1.0));
	%bot.idrSeg = %seg;
	%bot.idrWaiting = false;
	%bot.idrTargetX = getWord(%point, 0);
	%bot.idrTargetY = getWord(%point, 1);
	%bot.idrDirX = getWord(%point, 2);
	%bot.idrDirY = getWord(%point, 3);
	%bot.setMoveDestination(%bot.idrTargetX SPC %bot.idrTargetY SPC ($IDR::Grid::BaseZ * 2.0));
}

// One update of %bot: if it reached or passed its point, select the next one.
function IDRBots::steer(%bot)
{
	if (%bot.idrOnFoot)
		%pos = %bot.getPosition();
	else
		%pos = %bot.idrVehicle.getPosition();
	%dx = %bot.idrTargetX - getWord(%pos, 0);
	%dy = %bot.idrTargetY - getWord(%pos, 1);
	%reached = (%dx * %dx + %dy * %dy) < $IDR::Bot::ReachDistance * $IDR::Bot::ReachDistance;
	%passed = (%dx * %bot.idrDirX + %dy * %bot.idrDirY) < 0;
	if (!%reached && !%passed)
		return;

	%next = %bot.idrSeg + 1;
	if (IDRBots::segmentReady(%next))
	{
		IDRBots::setTarget(%bot, %next);
		return;
	}

	// The road ahead is not ready: stop, and do not turn back to the point.
	if (!%bot.idrWaiting)
	{
		%bot.idrWaiting = true;
		%bot.stop();
		echo("Infinite Deathrace: bot" SPC %bot SPC "waits at seg=" @ %bot.idrSeg SPC "-- the next segment is not ready");
	}
}

// Makes the AIPlayer %body, which drives %vehicle, follow the road. Its first
// target is in the segment that ends at absolute index %seg. If that segment is
// not ready, the body waits. After this call, call steer() for the body each
// $IDR::Bot::ThinkMS. Bots and the test drivers of spawn_stress.cs use this.
function IDRBots::startDriving(%body, %vehicle, %seg)
{
	%body.idrVehicle = %vehicle;
	%body.setMoveTolerance($IDR::Bot::MoveTolerance);
	%body.setMoveSlowdown(0);
	%body.setMoveSpeed($IDR::Bot::MoveSpeed);
	%body.clearAim();
	if (IDRBots::segmentReady(%seg))
	{
		IDRBots::setTarget(%body, %seg);
		return;
	}
	// A target at the position of the vehicle: steer() then asks for segment
	// %seg and waits until it is ready.
	%body.idrSeg = %seg - 1;
	%body.idrWaiting = true;
	%body.idrTargetX = getWord(%vehicle.getPosition(), 0);
	%body.idrTargetY = getWord(%vehicle.getPosition(), 1);
}

//-----------------------------------------------------------------------------
// Spawn
//-----------------------------------------------------------------------------

// Returns "index x y z heading" for a new bot, or "". index is the absolute
// index of the spawn node. The segment after it must be ready. The point obeys
// the same rules as a player spawn (IDRVehicleSpawn::testPoint). A bot never
// ignores the path rule: if no point passes, the code tries again later.
function IDRBots::findSpawnPoint()
{
	%main = $IDR::Road::Main;
	%first = %main.placedFirstIndex();
	%end = %main.placedEndIndex();
	%tail = %main.placedAtIndex(%first).arclen;
	%target = getMax(%tail, IDRPipeline::leaderArclen()) + $IDR::Bot::SpawnAhead + IDRMath::randRange(-$IDR::Bot::SpawnSpread, $IDR::Bot::SpawnSpread);

	%best = %first;
	%bestDist = -1;
	for (%i = %first; %i < %end; %i++)
	{
		%dist = mAbs(%main.placedAtIndex(%i).arclen - %target);
		if (%bestDist < 0 || %dist < %bestDist)
		{
			%best = %i;
			%bestDist = %dist;
		}
	}

	%node = %main.placedAtIndex(%best);
	IDRVehicleSpawn::scan(0, %node.x SPC %node.y SPC ($IDR::Grid::BaseZ * 2.0));

	// Try the nearest node first, then its neighbors (best, best+1, best-1,
	// best+2, ...).
	for (%k = 0; %k <= 2 * $IDR::Spawn::SearchNodes; %k++)
	{
		%step = mCeil(%k / 2);
		if (%k % 2 == 0)
			%step = -%step;
		%index = %best + %step;
		if (%index < %first || !IDRBots::segmentReady(%index + 1))
			continue;

		%node = %main.placedAtIndex(%index);
		%heading = IDRVehicleSpawn::headingAt(%index - %first);
		%half = getMax(0, %node.width / 2.0 - $IDR::Bot::EdgeMargin) * $IDR::Bot::LateralFraction;
		%offset = IDRMath::randRange(-%half, %half);
		%xy = IDRMath::pointAtOffset(%node.x, %node.y, %heading, %offset);
		%x = getWord(%xy, 0);
		%y = getWord(%xy, 1);
		%z = IDRVehicleSpawn::testPoint(%x, %y, %heading, %node.arclen, %offset, "full");
		if (%z $= "")
			continue;
		return %index SPC %x SPC %y SPC %z SPC %heading;
	}
	return "";
}

// Spawns one bot in a jeep. Returns the bot, or 0.
function IDRBots::spawn()
{
	%point = IDRBots::findSpawnPoint();
	if (%point $= "")
	{
		echo("Infinite Deathrace: IDRBots::spawn() found no clear spawn point -- leaderArclen=" @ IDRPipeline::leaderArclen() SPC "frontArclen=" @ IDRPathGenerator::frontArclen());
		return 0;
	}
	%index = getWord(%point, 0);
	%pos = getWords(%point, 1, 3);
	%rot = IDRVehicleSpawn::headingRotation(getWord(%point, 4));

	%vehicleData = $IDR::Spawn::VehicleDatablock;
	%botData = $IDR::Bot::PlayerDatablock;
	if (!isObject(%vehicleData) || !isObject(%botData))
	{
		error("Infinite Deathrace: IDRBots::spawn() -- datablock missing: vehicle" SPC %vehicleData SPC "=" SPC isObject(%vehicleData) SPC "bot" SPC %botData SPC "=" SPC isObject(%botData));
		return 0;
	}

	// As in IDRVehicleSpawn::spawnClient: no current quota object.
	%oldQuotaObject = getCurrentQuotaObject();
	if (isObject(%oldQuotaObject))
		clearCurrentQuotaObject();
	%vehicle = new WheeledVehicle()
	{
		dataBlock = %vehicleData;
		initialPosition = %pos;
	};
	%bot = new AIPlayer()
	{
		dataBlock = %botData;
		position = %pos;
	};
	if (isObject(%oldQuotaObject))
		setCurrentQuotaObject(%oldQuotaObject);

	if (!isObject(%vehicle) || !isObject(%bot))
	{
		error("Infinite Deathrace: IDRBots::spawn() -- object creation failed: vehicle=" @ %vehicle SPC "bot=" @ %bot);
		if (isObject(%vehicle))
			%vehicle.delete();
		if (isObject(%bot))
			%bot.delete();
		return 0;
	}
	MissionCleanup.add(%vehicle);
	MissionCleanup.add(%bot);
	$IDR::BotSet.add(%bot);

	%vehicle.color = IDRVehicleSpawn::randomColor();
	%vehicle.setNodeColor("ALL", %vehicle.color);
	%vehicle.setTransform(%pos SPC %rot);
	%vehicle.setVelocity("0 0 0");
	%vehicle.miniGame = IDRMinigame();
	%vehicle.spawnBrick = IDRVehicleSpawn::publicOwnerBrick();  // public owner, as for the road bricks
	%vehicle.idrBot = %bot;
	// At least 1% health: a full damage level would leave a destroyed jeep.
	%health = mClampF($IDR::Bot::VehicleHealthFraction, 0.01, 1.0);
	%vehicle.setDamageLevel(%vehicleData.maxDamage * (1.0 - %health));

	%bot.isIDRBot = true;
	%bot.idrVehicle = %vehicle;
	%bot.miniGame = IDRMinigame();
	%bot.color = %vehicle.color;  // applyDefaultCharacterPrefs colors the shirt with it
	applyDefaultCharacterPrefs(%bot);
	%bot.setTransform(%pos SPC %rot);
	%vehicle.mountObject(%bot, 0);
	IDRVehicleSpawn::reserve(%pos SPC getWord(%point, 4), %vehicle);
	IDRVehicleSpawn::spawnEffect(%vehicle);

	IDRBots::startDriving(%bot, %vehicle, %index + 1);

	$IDR::Bot::SpawnCount++;
	echo("Infinite Deathrace: bot" SPC %bot SPC "spawned in" SPC %vehicle SPC "at" SPC %pos SPC "node=" @ %index SPC "nodeArclen=" @ $IDR::Road::Main.placedAtIndex(%index).arclen SPC "leaderArclen=" @ IDRPipeline::leaderArclen() SPC "mounted=" @ (%bot.getObjectMount() == %vehicle) SPC "alive=" @ $IDR::BotSet.getCount() SPC "spawned=" @ $IDR::Bot::SpawnCount);
	return %bot;
}

//-----------------------------------------------------------------------------
// Hook
//-----------------------------------------------------------------------------

package IDRBotsPackage
{
	// Makes a bot hop out at the moment its jeep is destroyed, before the first
	// explosion of the jeep does damage.
	function WheeledVehicleData::Damage(%this, %obj, %sourceObject, %position, %damage, %damageType)
	{
		Parent::Damage(%this, %obj, %sourceObject, %position, %damage, %damageType);
		if (isObject(%obj) && isObject(%obj.idrBot) && %obj.getDamageState() !$= "Enabled")
			IDRBots::bail(%obj.idrBot);
	}

	// A bot on foot never gets into a vehicle, but a vehicle can run it over.
	// The base game seats a body only if the vehicle datablock is rideAble. If
	// it is not, the base code goes directly to its run-over damage. Thus,
	// turn rideAble off for this one collision. Do NOT use lastMountTime to
	// stop the mount: while MinMountTime has not passed since that time, the
	// base code also skips the run-over damage.
	function WheeledVehicleData::onCollision(%this, %obj, %col, %vec, %speed)
	{
		if (!%col.idrOnFoot)
		{
			Parent::onCollision(%this, %obj, %col, %vec, %speed);
			return;
		}
		%rideAble = %this.rideAble;
		%this.rideAble = 0;
		Parent::onCollision(%this, %obj, %col, %vec, %speed);
		%this.rideAble = %rideAble;
	}
};
activatePackage(IDRBotsPackage);
