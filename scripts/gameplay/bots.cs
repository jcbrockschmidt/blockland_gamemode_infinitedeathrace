//-----------------------------------------------------------------------------
// IDRBots: AI drivers in jeeps. All values are in config/bots.cs.
//
// A bot is an AIPlayer in the driver seat (mount node 0) of a jeep. The base
// Armor::onMount gives the AIPlayer control of the vehicle
// (setControlObject). Thus, the AI moves of the AIPlayer (setMoveDestination,
// setMoveSpeed) drive the jeep. Bot_Hole drives vehicles in the same way.
//
// Bots are racers, the same as players (see racers.cs, .idrBotRacer): they have
// a placement, they advance the track through the checkpoints, gunners shoot
// them, and new spawns keep away from them. They are not clients and not
// minigame members:
//   - Their vehicles are not in $IDR::Vehicles. Their owner is the public owner
//     (IDRVehicle::publicOwnerBrick in BrickGroup_888888), the same as for the
//     road bricks.
//   - hazards.cs treats a body with no client as not safe. Thus, water
//     explodes the jeep of a bot, and water kills a bot, the same as for a
//     member.
//
// Number: the code keeps targetCount() bots: the bots that fill the race up to
// $IDR::Bot::MinRacers racers (players in the minigame count, also in the spawn
// room). When fewer bots are alive, the spawn queue (spawn_queue.cs) spawns them,
// after the players in the queue, one racer each $IDR::Spawn::IntervalMS. When
// more are alive (a player joined), it
// deletes one bot at each update: the one farthest from the player racers
// (excessBot).
//
// Spawn: the same search as for players (IDRVehicleSpawn::findSpawnPoint). If no
// point is clear, the queue tries again after $IDR::Spawn::RetryMS.
//
// Team: the bots of one jeep (the driver and a gunner, see gunners.cs) are a
// team. .idrTeam is the id of the jeep, also after the jeep is gone. A gunner
// never shoots or damages its own team.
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
// Lost jeep: a bot does not die with its jeep. When the jeep is destroyed (it
// burns and then explodes), the bot hops out (IDRBots::bail) and becomes a
// gunner on foot (IDRGunners::takeDriver): it is no longer a racer, and the code
// spawns a new bot for its place. A package on WheeledVehicleData::Damage does
// this at the moment of the destruction. The update loop does it for every
// other way to lose the jeep (the jeep is deleted, or the bot is not in its
// seat). A vehicle can run over and kill a bot on foot, the same as a player.
//
// A bot is removed (and later replaced) when it dies. There is intentionally no
// rule for a bot that is only far behind: it can catch up, or the deletion of
// the road behind the leader drops it into the water.
//
// Stuck: a bot that does not move for $IDR::Bot::StuckMS (IDRBots::isStuck)
// kills itself, and a driver also blows up its jeep. Without this rule, stuck
// bots fill all bot places. The deletion of the road does not free them: a stuck
// jeep does not always fall into the water. A bot that waits for the next
// segment is not stuck, unless its own road is already pruned. An abandoned
// jeep that a gunner keeps alive also blows up after this time.
//
// Health: a bot jeep spawns with only $IDR::Bot::VehicleHealthFraction of the
// health of its datablock (setDamageLevel).
//
// Abandoned jeeps: the jeep of a bot that died or left it goes to
// $IDR::BotWrecks. It is not part of the bot, so it does not count as a bot. A
// jeep that still works stays for $IDR::Bot::VehicleLingerMS. If a player gets
// in during that time, the jeep is "taken": it moves to $IDR::Vehicles (a
// minigame reset deletes it) and the code never deletes it for age. Else the
// code deletes it when the time ends. A jeep that is destroyed explodes on its
// own.
//
// The segment reference is an ABSOLUTE index into the placed nodes of the main
// chain (IDRChain::placedAtIndex). It stays valid while older nodes are pruned.
//-----------------------------------------------------------------------------

// Globals and global schedules stay after a server stop and start in the same
// game process, and this file runs again at every server start.
cancel($IDR::Bot::TickSchedule);
$IDR::Bot::TickSchedule = 0;
$IDR::Bot::SpawnCount = 0;
$IDR::Bot::SpawnFailCount = 0;
$IDR::Bot::RemoveCount = 0;

// Makes the set and starts the update loop. It is safe to call again.
function IDRBots::init()
{
	if (!isObject($IDR::BotSet))
		$IDR::BotSet = new SimSet();
	if (!isObject($IDR::BotWrecks))
		$IDR::BotWrecks = new SimSet();
	IDRSpawnQueue::delay($IDR::Spawn::IntervalMS);
	cancel($IDR::Bot::TickSchedule);
	$IDR::Bot::TickSchedule = schedule($IDR::Bot::ThinkMS, 0, "IDRBotTick");
	echo("Infinite Death Race: IDRBots::init() -- minRacers=" @ $IDR::Bot::MinRacers SPC "moveSpeed=" @ $IDR::Bot::MoveSpeed);
}

// A plain name (no namespace), so that schedule() can call it.
function IDRBotTick()
{
	cancel($IDR::Bot::TickSchedule);
	IDRBots::update();
	$IDR::Bot::TickSchedule = schedule($IDR::Bot::ThinkMS, 0, "IDRBotTick");
}

// Deletes every bot and its vehicle, also the abandoned jeeps that no player
// took. A minigame reset calls this (hooks.cs). The next spawn is one queue
// interval later.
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
	IDRSpawnQueue::delay($IDR::Spawn::IntervalMS);
	echo("Infinite Death Race: IDRBots::clearAll() deleted" SPC %count SPC "bot(s).");
}

// Returns the number of bots that the race needs: the racers that are missing
// to $IDR::Bot::MinRacers. With no player in the minigame, it is 0.
function IDRBots::targetCount()
{
	%players = IDRRacers::playerCount();
	if (%players == 0)
		return 0;
	return getMax(0, $IDR::Bot::MinRacers - %players);
}

//-----------------------------------------------------------------------------
// Update loop
//-----------------------------------------------------------------------------

// Returns true if fewer bots are alive than the race needs. The spawn queue asks
// this when no player waits in it.
function IDRBots::needsSpawn()
{
	if (!isObject($IDR::BotSet) || $IDR::ResetPending || !IDRRoad::isTrackReady())
		return false;
	return $IDR::BotSet.getCount() < IDRBots::targetCount();
}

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
		if (%bot.getState() $= "Dead")
		{
			IDRBots::remove(%bot, "dead");
			continue;
		}
		if (IDRBots::hasLostVehicle(%bot))
		{
			IDRBots::bail(%bot);
			continue;  // it is a gunner now
		}
		if (IDRBots::isStuck(%bot.idrVehicle, IDRBots::isWaitingForRoad(%bot)))
		{
			IDRBots::suicide(%bot);
			continue;  // the next update removes it
		}
		IDRBots::steer(%bot);
	}

	IDRBots::updateWrecks();

	%target = IDRBots::targetCount();
	%alive = $IDR::BotSet.getCount();
	if (%alive > %target)
		IDRBots::remove(IDRBots::excessBot(), "not needed");
	else if (%alive < %target)
		IDRSpawnQueue::serve();
}

// Returns the bot to delete when there are too many: the one that is farthest
// (along the road) from every player racer, so that no player sees it go. With no
// player racer, the last bot. A bot with no distance comes first.
function IDRBots::excessBot()
{
	%players = 0;
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%player = ClientGroup.getObject(%i).player;
		if (IDRRacers::isPlayerRacer(ClientGroup.getObject(%i)) && %player.idrArclen !$= "")
		{
			%playerArclen[%players] = %player.idrArclen;
			%players++;
		}
	}

	%best = 0;
	%bestScore = -1;
	for (%i = 0; %i < $IDR::BotSet.getCount(); %i++)
	{
		%bot = $IDR::BotSet.getObject(%i);
		if (%bot.idrArclen $= "")
			return %bot;
		if (%players == 0)
			%score = 1000000 - %bot.idrArclen;
		else
		{
			%score = 1000000;
			for (%p = 0; %p < %players; %p++)
				%score = getMin(%score, mAbs(%bot.idrArclen - %playerArclen[%p]));
		}
		if (%score > %bestScore)
		{
			%best = %bot;
			%bestScore = %score;
		}
	}
	return %best;
}

// Removes %bot from the set. A dead body stays until the base game removes it
// (Armor::onDisabled schedules RemoveBody), and its vehicle, if it still has
// one, becomes an abandoned jeep (see leaveVehicle). Else the bot, its vehicle
// and its team are deleted at once.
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

// Deletes %bot, its vehicle and the gunner in that vehicle at once.
function IDRBots::destroy(%bot)
{
	%vehicle = %bot.idrVehicle;
	if (%bot.isMounted())
		%bot.unmount();
	%bot.delete();
	if (!isObject(%vehicle))
		return;
	%gunner = %vehicle.getMountNodeObject($IDR::Gunner::Seat);
	if (isObject(%gunner) && %gunner.idrGunner)
		IDRGunners::destroy(%gunner);
	%vehicle.delete();
}

//-----------------------------------------------------------------------------
// Stuck bots and jeeps
//-----------------------------------------------------------------------------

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

// Makes %bot leave its jeep: it is no longer a racer, and it becomes a gunner on
// foot (IDRGunners::takeDriver). If the jeep is destroyed, the bot hops out of
// it. The jeep becomes an abandoned jeep.
function IDRBots::bail(%bot)
{
	if (!$IDR::BotSet.isMember(%bot) || %bot.getState() $= "Dead")
		return;
	%vehicle = %bot.idrVehicle;
	$IDR::BotSet.remove(%bot);
	%bot.idrBotRacer = false;
	if (isObject(%vehicle))
	{
		%vehicle.idrBot = 0;
		IDRBots::leaveVehicle(%vehicle);
	}
	echo("Infinite Death Race: bot" SPC %bot SPC "left jeep" SPC %vehicle SPC "at" SPC %bot.getPosition() SPC "seg=" @ %bot.idrSeg SPC "alive=" @ $IDR::BotSet.getCount());
	IDRGunners::takeDriver(%bot);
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
// $IDR::Bot::ThinkMS.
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

// Spawns one bot in a jeep, at a point of IDRVehicleSpawn::findSpawnPoint.
// Returns the bot, or 0.
function IDRBots::spawn()
{
	%point = IDRVehicleSpawn::findSpawnPoint(0, "full");
	if (%point $= "")
	{
		$IDR::Bot::SpawnFailCount++;
		echo("Infinite Death Race: IDRBots::spawn() found no clear spawn point -- range=" @ IDRVehicleSpawn::searchRange() SPC "leaderArclen=" @ IDRPipeline::leaderArclen());
		return 0;
	}
	%pos = getWords(%point, 0, 2);
	%heading = getWord(%point, 3);
	%arclen = getWord(%point, 4);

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
	%vehicle.idrTeam = %vehicle.getId();
	// At least 1% health: a full damage level would leave a destroyed jeep.
	%health = mClampF($IDR::Bot::VehicleHealthFraction, 0.01, 1.0);
	%vehicle.setDamageLevel(%vehicle.getDataBlock().maxDamage * (1.0 - %health));

	%bot.isIDRBot = true;
	%bot.idrBotRacer = true;
	%bot.idrBotType = "Driver";  // for its points
	%bot.idrTeam = %vehicle.idrTeam;
	%bot.idrVehicle = %vehicle;
	%bot.idrArclen = %arclen;
	%bot.miniGame = IDRMinigame();
	%bot.color = %vehicle.color;  // applyDefaultCharacterPrefs colors the shirt with it
	applyDefaultCharacterPrefs(%bot);
	%bot.setTransform(%pos SPC IDRVehicle::headingRotation(%heading));
	%vehicle.mountObject(%bot, 0);

	%seg = IDRRoad::nodeAfter(%arclen);
	IDRBots::startDriving(%bot, %vehicle, %seg);
	IDRGunners::maybeAdd(%vehicle, %seg);
	IDRVehicleSpawn::recordSpawn(%point, %vehicle);
	IDRVehicle::spawnEffect(%vehicle);

	$IDR::Bot::SpawnCount++;
	echo("Infinite Death Race: bot" SPC %bot SPC "spawned in" SPC %vehicle SPC "at" SPC %pos SPC "arclen=" @ %arclen SPC "leaderArclen=" @ IDRPipeline::leaderArclen() SPC "tail=" @ $IDR::Road::Main.placedAt(0).arclen SPC "alive=" @ $IDR::BotSet.getCount() SPC "target=" @ IDRBots::targetCount() SPC "spawned=" @ $IDR::Bot::SpawnCount);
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
