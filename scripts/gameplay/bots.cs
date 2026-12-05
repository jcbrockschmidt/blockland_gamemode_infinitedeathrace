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
//     Their owner is the public owner (IDRVehicle::publicOwnerBrick in
//     BrickGroup_888888), the same as for the road bricks.
//   - hazards.cs treats a body with no client as not safe. Thus, water
//     explodes the jeep of a bot, and water kills a bot, the same as for a
//     member.
//
// Spawn: the code keeps $IDR::Bot::Count bots alive. When fewer are alive, it
// spawns one bot each $IDR::Bot::SpawnStaggerMS at most. The spawn point is a
// placed control node of the main chain, about $IDR::Bot::SpawnAhead (plus or
// minus $IDR::Bot::SpawnSpread) ahead of a racer, at a random lateral
// position. The racer with the fewest bots ahead comes first. Thus, racers
// behind the front racer also get bots. No bot spawns near a racer
// ($IDR::Bot::ClearAhead, ClearBehind). If no racer is on the main road, the
// code uses the leader (IDRPipeline::leaderArclen).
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
// $IDR::Bot::DespawnAhead ahead of the leader (no player moves forward). There
// is intentionally no rule for a bot that is only far behind: it can catch up.
//
// Stuck: a bot that does not move for $IDR::Bot::StuckMS (IDRBots::isStuck)
// kills itself, and a driver also blows up its jeep. Without this rule, stuck
// bots fill all of $IDR::Bot::Count. The deletion of the road does not free them:
// a stuck jeep does not always fall into the water. A bot that waits for the
// next segment is not stuck, unless its own road is already pruned. An abandoned
// jeep that a gunner keeps alive also blows up after this time.
//
// Health: a bot jeep spawns with only $IDR::Bot::VehicleHealthFraction of the
// health of its datablock (setDamageLevel).
//
// Gunners: some bot jeeps also carry a hostile bot with a gun (gunners.cs).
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
		error("Infinite Death Race: $IDR::Bot::DespawnAhead (" @ $IDR::Bot::DespawnAhead @ ") must be more than SpawnAhead + SpawnSpread (" @ ($IDR::Bot::SpawnAhead + $IDR::Bot::SpawnSpread) @ "), else new bots can be deleted immediately.");
	echo("Infinite Death Race: IDRBots::init() -- count=" @ $IDR::Bot::Count SPC "spawnAhead=" @ $IDR::Bot::SpawnAhead SPC "staggerMS=" @ $IDR::Bot::SpawnStaggerMS SPC "moveSpeed=" @ $IDR::Bot::MoveSpeed);
}

// A plain name (no namespace), so that schedule() can call it.
function IDRBotTick()
{
	cancel($IDR::Bot::TickSchedule);
	IDRBots::update();
	$IDR::Bot::TickSchedule = schedule($IDR::Bot::ThinkMS, 0, "IDRBotTick");
}

// Deletes every bot and its vehicle, also the abandoned jeeps that no player
// took. A minigame reset calls this (hooks.cs). The next spawn is one stagger
// time later.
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
	IDRGunners::clearAll();
	$IDR::Bot::NextSpawnTime = getSimTime() + $IDR::Bot::SpawnStaggerMS;
	echo("Infinite Death Race: IDRBots::clearAll() deleted" SPC %count SPC "bot(s).");
}

//-----------------------------------------------------------------------------
// Update loop
//-----------------------------------------------------------------------------

function IDRBots::update()
{
	if (!isObject($IDR::BotSet))
		return;
	if ($IDR::ResetPending || !IDRRoad::isTrackReady())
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
		if (IDRBots::isStuck(IDRBots::mover(%bot), IDRBots::isWaitingForRoad(%bot)))
		{
			IDRBots::suicide(%bot);
			continue;  // the next update removes it
		}
		IDRBots::steer(%bot);
	}

	IDRBots::updateWrecks();

	if ($IDR::BotSet.getCount() < $IDR::Bot::Count && getSimTime() >= $IDR::Bot::NextSpawnTime && IDRMinigame::hasMembers())
	{
		$IDR::Bot::NextSpawnTime = getSimTime() + $IDR::Bot::SpawnStaggerMS;
		IDRBots::spawn();
	}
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
	echo("Infinite Death Race: bot" SPC %bot SPC "removed (" @ %reason @ ") at" SPC %bot.getPosition() SPC "seg=" @ %bot.idrSeg SPC "leaderArclen=" @ IDRPipeline::leaderArclen() SPC "alive=" @ ($IDR::BotSet.getCount() - 1) SPC "spawned=" @ $IDR::Bot::SpawnCount SPC "removed=" @ $IDR::Bot::RemoveCount);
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
// Stuck bots and jeeps
//-----------------------------------------------------------------------------

// Returns the object that moves %bot along the road: itself on foot, else its
// jeep.
function IDRBots::mover(%bot)
{
	if (%bot.idrOnFoot)
		return %bot;
	return %bot.idrVehicle;
}

// Returns true if %bot stands still on purpose: it waits for the next segment,
// and its own road still exists.
function IDRBots::isWaitingForRoad(%bot)
{
	return %bot.idrWaiting && isObject($IDR::Road::Main.placedAtIndex(%bot.idrSeg - 1));
}

// Returns true if %obj (a bot or a jeep) stayed within $IDR::Bot::StuckDistance
// of one point for $IDR::Bot::StuckMS. Call it at each update. %excused is true
// while %obj is permitted to stand still: the time then starts again.
function IDRBots::isStuck(%obj, %excused)
{
	%pos = %obj.getPosition();
	if (%excused || %obj.idrStuckPos $= "" || vectorDist(%pos, %obj.idrStuckPos) > $IDR::Bot::StuckDistance)
	{
		%obj.idrStuckPos = %pos;
		%obj.idrStuckTime = getSimTime();
		return false;
	}
	return getSimTime() - %obj.idrStuckTime >= $IDR::Bot::StuckMS;
}

// Destroys a jeep: an initial explosion, then it burns, then its final
// explosion. The bots in it hop out (the packages on WheeledVehicleData::Damage).
function IDRBots::blowUp(%vehicle)
{
	%vehicle.damage(%vehicle, %vehicle.getPosition(), 10000, $DamageType::Default);
}

// Kills a stuck bot. If it is still the driver, its jeep also blows up.
function IDRBots::suicide(%bot)
{
	echo("Infinite Death Race: bot" SPC %bot SPC "is stuck at" SPC %bot.getPosition() SPC "seg=" @ %bot.idrSeg SPC "onFoot=" @ (%bot.idrOnFoot + 0) SPC "waiting=" @ (%bot.idrWaiting + 0) SPC "jeepRot=" @ (isObject(%bot.idrVehicle) ? getWords(%bot.idrVehicle.getTransform(), 3, 6) : "none"));
	if (!%bot.idrOnFoot && isObject(%bot.idrVehicle))
		IDRBots::blowUp(%bot.idrVehicle);
	IDRHazards::killPlayer(%bot);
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
		%bot.setMoveDestination(%bot.idrTargetX SPC %bot.idrTargetY SPC $IDR::Grid::RoadTopZ);
	echo("Infinite Death Race: bot" SPC %bot SPC "left jeep" SPC %vehicle SPC "-- on foot at" SPC %bot.getPosition() SPC "seg=" @ %bot.idrSeg);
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

// Returns true if a live gunner (gunners.cs) is in %vehicle.
function IDRBots::hasGunner(%vehicle)
{
	%rider = %vehicle.getMountNodeObject($IDR::Gunner::Seat);
	return isObject(%rider) && %rider.idrGunner && %rider.getState() !$= "Dead";
}

// Hands taken jeeps to $IDR::Vehicles, deletes working jeeps whose time ended,
// and blows up stuck jeeps that a gunner keeps. A destroyed jeep stays in the
// set until it explodes, so that clearAll can delete it.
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
			echo("Infinite Death Race: a player took the abandoned jeep" SPC %vehicle);
		}
		else if (%vehicle.getDamageState() !$= "Enabled")
			continue;
		else if (IDRBots::hasGunner(%vehicle))
		{
			if (IDRBots::isStuck(%vehicle, false))
			{
				echo("Infinite Death Race: abandoned jeep" SPC %vehicle SPC "with a gunner is stuck -- blowing up");
				IDRBots::blowUp(%vehicle);
			}
		}
		else if (getSimTime() >= %vehicle.idrExpireTime)
		{
			echo("Infinite Death Race: abandoned jeep" SPC %vehicle SPC "expired");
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
// (positive = left). dir is the unit direction of the road at the point.
function IDRBots::segmentPoint(%seg, %t, %side)
{
	%main = $IDR::Road::Main;
	%p1 = %main.placedAtIndex(%seg - 1);
	%p2 = %main.placedAtIndex(%seg);
	%pose = IDRRoad::segmentPose(%seg - 1 - %main.placedFirstIndex(), %t);
	%heading = getWord(%pose, 2);

	%width = %p1.width + (%p2.width - %p1.width) * %t;
	%half = getMax(0, %width / 2.0 - $IDR::Bot::EdgeMargin) * $IDR::Bot::LateralFraction;
	%xy = IDRMath::pointAtOffset(getWord(%pose, 0), getWord(%pose, 1), %heading, %side * %half);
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
	%bot.setMoveDestination(%bot.idrTargetX SPC %bot.idrTargetY SPC $IDR::Grid::RoadTopZ);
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
		echo("Infinite Death Race: bot" SPC %bot SPC "waits at seg=" @ %bot.idrSeg SPC "-- the next segment is not ready");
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

// Records the position of each racer: a tracked player (see checkpoints.cs) who
// is not in the spawn room. $IDR::BotRacer::Arclen is "" for a racer who is not
// on the main road.
function IDRBots::scanRacers()
{
	%n = 0;
	for (%c = 0; %c < ClientGroup.getCount(); %c++)
	{
		%client = ClientGroup.getObject(%c);
		if (!IDRCheckpoints::isTracked(%client) || %client.player.inSpawnRoom)
			continue;
		%pos = %client.player.getPosition();
		%road = IDRVehicleSpawn::roadProject(getWord(%pos, 0), getWord(%pos, 1));
		$IDR::BotRacer::X[%n] = getWord(%pos, 0);
		$IDR::BotRacer::Y[%n] = getWord(%pos, 1);
		$IDR::BotRacer::Arclen[%n] = "";
		if (%road !$= "none")
			$IDR::BotRacer::Arclen[%n] = getWord(%road, 0);
		%n++;
	}
	$IDR::BotRacer::Count = %n;
}

// Returns true if the point (%x, %y), at %arclen of the main road, is too near
// to a racer of the last scanRacers().
function IDRBots::isNearRacer(%x, %y, %arclen)
{
	for (%i = 0; %i < $IDR::BotRacer::Count; %i++)
	{
		%dx = $IDR::BotRacer::X[%i] - %x;
		%dy = $IDR::BotRacer::Y[%i] - %y;
		if (%dx * %dx + %dy * %dy < $IDR::Bot::ClearBehind * $IDR::Bot::ClearBehind)
			return true;
		if ($IDR::BotRacer::Arclen[%i] $= "")
			continue;
		%ahead = %arclen - $IDR::BotRacer::Arclen[%i];
		if (%ahead > -$IDR::Bot::ClearBehind && %ahead < $IDR::Bot::ClearAhead)
			return true;
	}
	return false;
}

// Returns the number of bots in the spawn range ahead of %arclen.
function IDRBots::countAhead(%arclen)
{
	%count = 0;
	for (%i = 0; %i < $IDR::BotSet.getCount(); %i++)
	{
		%start = $IDR::Road::Main.placedAtIndex($IDR::BotSet.getObject(%i).idrSeg - 1);
		if (!isObject(%start))
			continue;
		%ahead = %start.arclen - %arclen;
		if (%ahead >= 0 && %ahead <= $IDR::Bot::SpawnAhead + $IDR::Bot::SpawnSpread)
			%count++;
	}
	return %count;
}

// Records the road positions that new bots can spawn ahead of: one for each
// racer on the main road, or the leader if there is none. Each has the number of
// bots ahead of it. Call scanRacers() first.
function IDRBots::listAnchors()
{
	%n = 0;
	for (%i = 0; %i < $IDR::BotRacer::Count; %i++)
	{
		if ($IDR::BotRacer::Arclen[%i] $= "")
			continue;
		$IDR::BotAnchor::Arclen[%n] = $IDR::BotRacer::Arclen[%i];
		%n++;
	}
	if (%n == 0)
	{
		$IDR::BotAnchor::Arclen[0] = IDRPipeline::leaderArclen();
		%n = 1;
	}
	for (%i = 0; %i < %n; %i++)
		$IDR::BotAnchor::Bots[%i] = IDRBots::countAhead($IDR::BotAnchor::Arclen[%i]);
	$IDR::BotAnchor::Count = %n;
}

// Removes the anchor with the fewest bots ahead from the list and returns its
// arclen. A random one wins a tie. The list must not be empty.
function IDRBots::takeAnchor()
{
	%ties = 0;
	for (%i = 0; %i < $IDR::BotAnchor::Count; %i++)
	{
		%bots = $IDR::BotAnchor::Bots[%i];
		if (%ties == 0 || %bots < %fewest)
		{
			%fewest = %bots;
			%best = %i;
			%ties = 1;
		}
		else if (%bots == %fewest)
		{
			%ties++;
			if (getRandom(1, %ties) == 1)
				%best = %i;
		}
	}
	%arclen = $IDR::BotAnchor::Arclen[%best];
	%last = $IDR::BotAnchor::Count - 1;
	$IDR::BotAnchor::Arclen[%best] = $IDR::BotAnchor::Arclen[%last];
	$IDR::BotAnchor::Bots[%best] = $IDR::BotAnchor::Bots[%last];
	$IDR::BotAnchor::Count = %last;
	return %arclen;
}

// Returns "index x y z heading" for a new bot, or "". index is the absolute
// index of the spawn node. The segment after it must be ready. The point is not
// near a racer, and obeys the same rules as a player spawn
// (IDRVehicleSpawn::testPoint). A bot never ignores the path rule: if no point
// passes, the code tries again later.
function IDRBots::findSpawnPoint()
{
	IDRBots::scanRacers();
	IDRBots::listAnchors();
	for (%try = 0; %try < $IDR::Bot::SpawnTries && $IDR::BotAnchor::Count > 0; %try++)
	{
		%point = IDRBots::findSpawnPointAhead(IDRBots::takeAnchor());
		if (%point !$= "")
			return %point;
	}
	return "";
}

// As findSpawnPoint(), but only near the spawn distance ahead of %anchor (an
// arclen of the main road).
function IDRBots::findSpawnPointAhead(%anchor)
{
	%main = $IDR::Road::Main;
	%first = %main.placedFirstIndex();
	%tail = %main.placedAtIndex(%first).arclen;
	%target = getMax(%tail, %anchor) + $IDR::Bot::SpawnAhead + IDRMath::randRange(-$IDR::Bot::SpawnSpread, $IDR::Bot::SpawnSpread);

	%best = %first + IDRRoad::nearestNode(%target);

	%node = %main.placedAtIndex(%best);
	IDRVehicleSpawn::scan(0, %node.x SPC %node.y SPC $IDR::Grid::RoadTopZ);

	// Try the nearest node first, then its neighbors (best, best+1, best-1,
	// best+2, ...).
	for (%k = 0; %k <= 2 * $IDR::Spawn::SearchNodes; %k++)
	{
		%index = %best + IDRMath::outwardStep(%k);
		if (%index < %first || !IDRBots::segmentReady(%index + 1))
			continue;

		%node = %main.placedAtIndex(%index);
		%heading = IDRRoad::headingAt(%index - %first);
		%half = getMax(0, %node.width / 2.0 - $IDR::Bot::EdgeMargin) * $IDR::Bot::LateralFraction;
		%offset = IDRMath::randRange(-%half, %half);
		%xy = IDRMath::pointAtOffset(%node.x, %node.y, %heading, %offset);
		%x = getWord(%xy, 0);
		%y = getWord(%xy, 1);
		if (IDRBots::isNearRacer(%x, %y, %node.arclen))
			continue;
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
		echo("Infinite Death Race: IDRBots::spawn() found no clear spawn point -- leaderArclen=" @ IDRPipeline::leaderArclen() SPC "frontArclen=" @ IDRPathGenerator::frontArclen());
		return 0;
	}
	%index = getWord(%point, 0);
	%pos = getWords(%point, 1, 3);
	%heading = getWord(%point, 4);

	%botData = $IDR::Bot::PlayerDatablock;
	if (!isObject(%botData))
	{
		error("Infinite Death Race: IDRBots::spawn() -- bot datablock" SPC %botData SPC "does not exist.");
		return 0;
	}
	%vehicle = IDRVehicle::create(%pos, %heading, IDRMinigame());
	if (!isObject(%vehicle))
		return 0;
	// As in IDRVehicle::create: no current quota object.
	%oldQuota = IDRQuota::suspend();
	%bot = new AIPlayer()
	{
		dataBlock = %botData;
		position = %pos;
	};
	IDRQuota::restore(%oldQuota);
	if (!isObject(%bot))
	{
		error("Infinite Death Race: IDRBots::spawn() -- failed to create the bot.");
		%vehicle.delete();
		return 0;
	}
	MissionCleanup.add(%bot);
	$IDR::BotSet.add(%bot);

	%vehicle.spawnBrick = IDRVehicle::publicOwnerBrick();  // public owner, as for the road bricks
	%vehicle.idrBot = %bot;
	// At least 1% health: a full damage level would leave a destroyed jeep.
	%health = mClampF($IDR::Bot::VehicleHealthFraction, 0.01, 1.0);
	%vehicle.setDamageLevel(%vehicle.getDataBlock().maxDamage * (1.0 - %health));

	%bot.isIDRBot = true;
	%bot.idrBotType = "Driver";  // for its points
	%bot.idrVehicle = %vehicle;
	%bot.miniGame = IDRMinigame();
	%bot.color = %vehicle.color;  // applyDefaultCharacterPrefs colors the shirt with it
	applyDefaultCharacterPrefs(%bot);
	%bot.setTransform(%pos SPC IDRVehicle::headingRotation(%heading));
	%vehicle.mountObject(%bot, 0);
	IDRVehicleSpawn::reserve(%pos SPC %heading, %vehicle);
	IDRVehicle::spawnEffect(%vehicle);

	IDRBots::startDriving(%bot, %vehicle, %index + 1);
	IDRGunners::maybeAdd(%vehicle, %index + 1);

	$IDR::Bot::SpawnCount++;
	echo("Infinite Death Race: bot" SPC %bot SPC "spawned in" SPC %vehicle SPC "at" SPC %pos SPC "node=" @ %index SPC "nodeArclen=" @ $IDR::Road::Main.placedAtIndex(%index).arclen SPC "leaderArclen=" @ IDRPipeline::leaderArclen() SPC "mounted=" @ (%bot.getObjectMount() == %vehicle) SPC "alive=" @ $IDR::BotSet.getCount() SPC "spawned=" @ $IDR::Bot::SpawnCount);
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
