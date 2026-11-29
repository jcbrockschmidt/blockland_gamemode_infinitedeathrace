//-----------------------------------------------------------------------------
// TEMPORARY: spawn stress test (plans/stage-4-6-spawn-stress-test.md, part B).
//
// It simulates up to 64 players who enter the track, drive with the logic of the
// bots, die and enter again. It measures each spawn.
//
// Commands (admins only):
//   /dstress <count>       adds fake players, one each $IDR::Stress::JoinGapMS
//   /dstressburst <count>  all of them start racing in the same tick
//   /dstressreport         writes the totals to console.log
//   /dstressclear          deletes all fake players and their jeeps
//   /dstresscam            puts you in a free camera above the road, behind the
//                          rows where players spawn now
//   /dstresscamoff         gives you your player body again
//
// A FAKE PLAYER is a ScriptObject (class IDRFakeClient), not a GameConnection.
// The reason: the spawn code sends messages to its client, and a GameConnection
// that never connected can crash the game when it gets one. commandToClient does
// nothing for an object that is not a connection. The body of a fake player is
// an AIPlayer in %fake.player. A fake player uses the same wait, queue and spawn
// code as a real player (IDRStartWait, IDRVehicleSpawn). It skips only the
// camera and the brick ghosting, which need a real client. Because it is not in
// ClientGroup, this file tests its checkpoints itself. It has no save data, so it
// writes no save file. Its body has no "client" field, so a death gives no score.
//
// MEASUREMENTS, with checks that do not use the spawn rules:
//   - At each spawn (jeep of a fake player, a bot or a real player): the gap
//     between its box and each other vehicle and player (<= 0 is an overlap),
//     the distance to the jeeps that spawned in the last WatchMS, and whether
//     the point is in the path of a moving vehicle.
//   - For WatchMS after each spawn: each vehicle contact of the new jeep (the
//     onCollision callback of the engine) and its damage.
//   - Each second: number of vehicles, queue length.
//   - Each think tick: the real time between two ticks (server load).
//
// CAUSE of a contact: the position of the other jeep at the later of the two
// spawns, across and along the heading of the jeep that spawned then.
//   "steering"    the other jeep was PathHalfWidth or more to the side: the
//                 drivers moved into each other.
//   "same lane"   the other jeep was less than that to the side.
//   "unknown"     no record (the other object was not near at that time).
//
// CONTROL RUN: with $IDR::Stress::KeepLaneMS above 0, a new fake driver first
// drives straight along the lane of its spawn for that time, and then uses the
// bot logic. A contact in that time then does not come from the random targets
// of the bot logic.
//-----------------------------------------------------------------------------

$IDR::Stress::MaxPlayers = 64;
$IDR::Stress::ThinkMS = 100;
$IDR::Stress::JoinGapMS = 200;
// A dead fake player enters again after this time. 0 = never.
$IDR::Stress::RespawnMS = 3000;
$IDR::Stress::WatchMS = 2000;
// See "CONTROL RUN" above. 0 = the fake drivers use only the bot logic.
$IDR::Stress::KeepLaneMS = 0;

// Globals and global schedules stay after a server stop and start.
cancel($IDR::Stress::Schedule);
cancel($IDR::Stress::LoadSchedule);
$IDR::Stress::Active = false;

//-----------------------------------------------------------------------------
// Fake client
//-----------------------------------------------------------------------------

// A plain function: no IDRFakeClient::* call before the first object exists.
function IDRFakeClient(%name)
{
	return new ScriptObject()
	{
		class = "IDRFakeClient";
		name = %name;
		isIDRFake = true;
		miniGame = IDRMinigame();
	};
}

// Blockland refuses a script method with the name getPlayerName ("function
// declaration failed", measured 2026-11-29). Thus, each log line of the add-on
// that uses the name of a fake player also prints "Unknown command
// getPlayerName" with an IDRFakeClient object. This is expected and has no other
// effect.
function IDRFakeClient::isAIControlled(%this) { return true; }
function IDRFakeClient::getGhostID(%this, %obj) { return 0; }
function IDRFakeClient::getControlObject(%this) { return 0; }
function IDRFakeClient::setControlObject(%this, %obj) {}
function IDRFakeClient::applyBodyParts(%this) {}
function IDRFakeClient::applyBodyColors(%this) {}
function IDRFakeClient::idrStartWaitTick(%this) { IDRStartWait::tick(%this); }
function IDRFakeClient::idrStartWaitFailSafe(%this) { IDRStartWait::failSafe(%this); }

// Only the fail-safe of the wait calls this.
function IDRFakeClient::spawnPlayer(%this)
{
	$IDR::Stress::FailSafes++;
	error("IDRStress: fail-safe for" SPC %this.name);
}

//-----------------------------------------------------------------------------
// Start and stop
//-----------------------------------------------------------------------------

function IDRStress::resetTotals()
{
	$IDR::Stress::StartTime = getSimTime();
	$IDR::Stress::Spawns["fake"] = 0;
	$IDR::Stress::Spawns["bot"] = 0;
	$IDR::Stress::Spawns["real"] = 0;
	$IDR::Stress::Overlaps = 0;
	$IDR::Stress::MinGap = 1000;
	$IDR::Stress::MinRecentDist = 1000;
	$IDR::Stress::InPathFull = 0;
	$IDR::Stress::InPathRelaxed = 0;
	$IDR::Stress::Relaxed = 0;
	$IDR::Stress::Waited = 0;
	$IDR::Stress::MaxWait = 0;
	$IDR::Stress::Contacts = 0;
	$IDR::Stress::ContactsRelaxed = 0;
	$IDR::Stress::FootContacts = 0;
	$IDR::Stress::Damaged = 0;
	$IDR::Stress::Deaths = 0;
	$IDR::Stress::Refused = 0;
	$IDR::Stress::FailSafes = 0;
	$IDR::Stress::LoadSamples = 0;
	$IDR::Stress::TickSamples = 0;
	$IDR::Stress::TickSum = 0;
	$IDR::Stress::TickMax = 0;
	$IDR::Stress::LastTickReal = "";
	$IDR::Stress::Cause["steering"] = 0;
	$IDR::Stress::Cause["same lane"] = 0;
	$IDR::Stress::Cause["unknown"] = 0;
	$IDR::Stress::MaxVehicles = 0;
	$IDR::Stress::MaxQueue = 0;
	$IDR::Stress::MaxDriving = 0;
}

function IDRStress::start(%count, %gapMS)
{
	if (!isObject(IDRMinigame()) || !IDRVehicleSpawn::isTrackReady())
	{
		echo("IDRStress: the track is not ready.");
		return;
	}
	if (!$IDR::Stress::Active)
	{
		$IDR::Stress::Active = true;
		$IDR::Stress::Set = new SimSet();
		$IDR::Stress::Fresh = new SimSet();
		IDRStress::resetTotals();
		activatePackage(IDRStressPackage);
		$IDR::Stress::ThinkCount = 0;
		$IDR::Stress::Entered = 0;
		$IDR::Stress::FirstStart = getSimTime();
		IDRStressTick();
		$IDR::Stress::LoadSchedule = schedule(1000, 0, "IDRStressLoad");
	}
	%count = getMin(%count, $IDR::Stress::MaxPlayers - $IDR::Stress::Set.getCount());
	for (%i = 0; %i < %count; %i++)
	{
		%number = $IDR::Stress::Set.getCount() + 1;
		%fake = IDRFakeClient("Stress" @ %number);
		%fake.number = %number;
		%fake.state = "out";
		%fake.outTime = getSimTime() + %i * %gapMS;
		%fake.joinPending = true;
		$IDR::Stress::Set.add(%fake);
		if (%gapMS <= 0)
			IDRStress::enter(%fake);
	}
	echo("IDRStress: added" SPC %count SPC "fake player(s), gap" SPC %gapMS SPC "ms. Total" SPC $IDR::Stress::Set.getCount());
}

function IDRStress::clear()
{
	cancel($IDR::Stress::Schedule);
	cancel($IDR::Stress::LoadSchedule);
	%count = 0;
	if (isObject($IDR::Stress::Set))
	{
		%count = $IDR::Stress::Set.getCount();
		for (%i = %count - 1; %i >= 0; %i--)
		{
			%fake = $IDR::Stress::Set.getObject(%i);
			IDRStartWait::cancel(%fake);
			cancel(%fake.idrWaitSchedule);
			cancel(%fake.idrWaitFailSafe);
			IDRStress::removeBody(%fake.player);
			if (isObject(%fake.idrVehicle))
				%fake.idrVehicle.delete();
			%fake.delete();
		}
		$IDR::Stress::Set.delete();
	}
	// Wrecks and jeeps of earlier lives.
	%jeeps = 0;
	if (isObject($IDR::Vehicles))
	{
		for (%i = $IDR::Vehicles.getCount() - 1; %i >= 0; %i--)
		{
			%vehicle = $IDR::Vehicles.getObject(%i);
			if (%vehicle.stressFake)
			{
				%vehicle.delete();
				%jeeps++;
			}
		}
	}
	if (isObject($IDR::Stress::Fresh))
		$IDR::Stress::Fresh.delete();
	deactivatePackage(IDRStressPackage);
	$IDR::Stress::Active = false;

	// Check that nothing remains.
	%bodies = 0;
	%left = 0;
	initContainerRadiusSearch("0 0 0", 100000, $TypeMasks::VehicleObjectType | $TypeMasks::PlayerObjectType);
	while (isObject(%obj = containerSearchNext()))
	{
		if (%obj.isIDRFake)
			%bodies++;
		if (%obj.stressFake)
			%left++;
	}
	echo("IDRStress: cleared" SPC %count SPC "fake player(s) and" SPC %jeeps SPC "old jeep(s). Remaining bodies=" @ %bodies SPC "jeeps=" @ %left SPC "queue=" @ $IDR::SpawnQueue::Count);
}

//-----------------------------------------------------------------------------
// The life of a fake player
//-----------------------------------------------------------------------------

function IDRStress::removeBody(%body)
{
	if (!isObject(%body) || !%body.isIDRFake)
		return;
	if (%body.isMounted())
		%body.unmount();
	%body.delete();
}

// The same as a touch of the Start Racing portal: a new body in the spawn room,
// then the wait. See IDRStartWait::begin.
function IDRStress::enter(%fake)
{
	%fake.joinPending = false;
	IDRStress::removeBody(%fake.player);
	// Waiting bodies are apart from each other, high above the spawn room.
	%x = (%fake.number % 8) * 8;
	%y = mFloor(%fake.number / 8) * 8;
	%z = $IDR::SpawnRoom::HeightOffset + $IDR::StartWait::ParkHeight;
	%body = new AIPlayer()
	{
		dataBlock = $IDR::Spawn::PlayerDatablock;
		position = %x SPC %y SPC %z;
	};
	MissionCleanup.add(%body);
	%body.isIDRFake = true;
	%body.miniGame = %fake.miniGame;
	applyDefaultCharacterPrefs(%body);
	%fake.player = %body;

	if (IDRStartRacing::refusal(%fake) !$= "" || IDRVehicleSpawn::previewPoint(%fake) $= "")
	{
		$IDR::Stress::Refused++;
		%fake.state = "out";
		%fake.outTime = getSimTime();
		return;
	}
	%fake.state = "wait";
	%fake.idrWaiting = true;
	%fake.idrWaitBody = %body;
	%fake.idrWaitHome = %body.getTransform();
	%fake.idrWaitCamera = "";
	%fake.idrWaitBricks = new SimSet();
	%fake.idrWaitScoped = "";
	%fake.idrWaitStart = getSimTime();
	%fake.idrWaitText = "";
	IDRStartWait::armFailSafe(%fake);
	%fake.idrWaitSchedule = %fake.schedule($IDR::StartWait::PollMS, "idrStartWaitTick");
}

// One tick after a spawn, when the body is in its seat.
function IDRStressDrive(%fake, %seg, %offset)
{
	if (!isObject(%fake) || !isObject(%fake.player) || !isObject(%fake.idrVehicle))
		return;
	IDRBots::startDriving(%fake.player, %fake.idrVehicle, %seg);
	%fake.keepUntil = "";
	if ($IDR::Stress::KeepLaneMS > 0)
	{
		%fake.keepUntil = getSimTime() + $IDR::Stress::KeepLaneMS;
		%fake.keepOffset = %offset;
		IDRStress::keepLane(%fake);
	}
}

// Returns the road width of the main chain at %arclen.
function IDRStress::widthAt(%arclen)
{
	%main = $IDR::Road::Main;
	%count = %main.placedCount();
	for (%i = 0; %i < %count - 2; %i++)
	{
		if (%main.placedAt(%i + 1).arclen > %arclen)
			break;
	}
	%a = %main.placedAt(%i);
	%b = %main.placedAt(%i + 1);
	%t = 0;
	if (%b.arclen > %a.arclen)
		%t = mClampF((%arclen - %a.arclen) / (%b.arclen - %a.arclen), 0, 1);
	return %a.width + (%b.width - %a.width) * %t;
}

// Control run: drive to a point straight ahead in the lane of the spawn. After
// the time ends, the bot logic starts again at the next node.
function IDRStress::keepLane(%fake)
{
	%body = %fake.player;
	%pos = %fake.idrVehicle.getPosition();
	%road = IDRVehicleSpawn::roadProject(getWord(%pos, 0), getWord(%pos, 1));
	if (%road $= "none")
	{
		%fake.keepUntil = 0;
		return;
	}
	%arclen = getWord(%road, 0);
	if (getSimTime() < %fake.keepUntil)
	{
		%pose = IDRVehicleSpawn::roadPose(%arclen + 25);
		// Keep inside the road where it is narrower.
		%half = getMax(0, IDRStress::widthAt(%arclen + 25) / 2.0 - $IDR::Spawn::EdgeMargin);
		%offset = mClampF(%fake.keepOffset, -%half, %half);
		%target = IDRMath::pointAtOffset(getWord(%pose, 0), getWord(%pose, 1), getWord(%pose, 2), %offset);
		%body.setMoveDestination(%target SPC ($IDR::Grid::BaseZ * 2.0));
		return;
	}
	%fake.keepUntil = "";
	%main = $IDR::Road::Main;
	for (%i = %main.placedFirstIndex(); %i < %main.placedEndIndex() - 1; %i++)
	{
		if (%main.placedAtIndex(%i).arclen > %arclen + $IDR::Bot::ReachDistance)
			break;
	}
	IDRBots::startDriving(%body, %fake.idrVehicle, %i);
}

function IDRStressTick()
{
	cancel($IDR::Stress::Schedule);
	if (!$IDR::Stress::Active)
		return;
	$IDR::Stress::ThinkCount++;
	%real = getRealTime();
	if ($IDR::Stress::LastTickReal !$= "")
	{
		%gap = %real - $IDR::Stress::LastTickReal;
		$IDR::Stress::TickSamples++;
		$IDR::Stress::TickSum += %gap;
		$IDR::Stress::TickMax = getMax($IDR::Stress::TickMax, %gap);
	}
	$IDR::Stress::LastTickReal = %real;
	%steerEvery = getMax(1, mFloor($IDR::Bot::ThinkMS / $IDR::Stress::ThinkMS));
	%steer = $IDR::Stress::ThinkCount % %steerEvery == 0;
	%now = getSimTime();
	%driving = 0;
	%count = $IDR::Stress::Set.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%fake = $IDR::Stress::Set.getObject(%i);
		if (%fake.state $= "wait")
		{
			if (!%fake.idrWaiting)
			{
				// The wait stopped with no spawn (a reset, for example).
				%fake.state = "out";
				%fake.outTime = %now;
			}
			continue;
		}
		if (%fake.state $= "out")
		{
			if (!$IDR::ResetPending && (%fake.joinPending && %now >= %fake.outTime
				|| !%fake.joinPending && $IDR::Stress::RespawnMS > 0 && %now - %fake.outTime >= $IDR::Stress::RespawnMS))
				IDRStress::enter(%fake);
			continue;
		}
		// state "drive"
		%body = %fake.player;
		%vehicle = %fake.idrVehicle;
		if (!isObject(%body) || %body.getState() $= "Dead" || !isObject(%vehicle)
			|| %vehicle.getDamageState() !$= "Enabled" || %body.getObjectMount() != %vehicle)
		{
			$IDR::Stress::Deaths++;
			%fake.state = "out";
			%fake.outTime = %now;
			continue;
		}
		%driving++;
		// IDRStressDrive runs one tick after the spawn.
		if (%steer && isObject(%body.idrVehicle))
		{
			if (%fake.keepUntil !$= "")
				IDRStress::keepLane(%fake);
			else
				IDRBots::steer(%body);
			IDRStress::checkpoints(%fake);
		}
	}
	$IDR::Stress::MaxDriving = getMax($IDR::Stress::MaxDriving, %driving);
	$IDR::Stress::Driving = %driving;
	IDRStress::watchFresh();
	$IDR::Stress::Schedule = schedule($IDR::Stress::ThinkMS, 0, "IDRStressTick");
}

// As IDRCheckpoints::pollOnce, for one fake player.
function IDRStress::checkpoints(%fake)
{
	if (!isObject($IDR::CP::Set))
		return;
	%pos = %fake.player.getPosition();
	%count = $IDR::CP::Set.getCount();
	%best = 0;
	%bestId = IDRCheckpoints::watermark();
	for (%i = 0; %i < %count; %i++)
	{
		%cp = $IDR::CP::Set.getObject(%i);
		if (!%cp.armed || %cp.sectionId <= %bestId || !IDRCheckpoints::contains(%cp, %pos))
			continue;
		%best = %cp;
		%bestId = %cp.sectionId;
	}
	if (%best)
		IDRCheckpoints::reach(%best, %fake);
}

//-----------------------------------------------------------------------------
// Independent geometry: boxes "x y heading halfWidth back front"
//-----------------------------------------------------------------------------

function IDRStress::jeepBox(%x, %y, %heading)
{
	// Measured jeep box (getObjectBox), 2026-11-29.
	return %x SPC %y SPC %heading SPC 2.02 SPC 3.18 SPC 3.65;
}

function IDRStress::pose(%obj)
{
	%pos = %obj.getPosition();
	%forward = %obj.getForwardVector();
	%heading = mAtan(getWord(%forward, 1), getWord(%forward, 0));
	if (%obj.getType() & $TypeMasks::PlayerObjectType)
		return getWords(%pos, 0, 1) SPC %heading SPC 0.625 SPC 0.625 SPC 0.625;
	return IDRStress::jeepBox(getWord(%pos, 0), getWord(%pos, 1), %heading);
}

// Sets $IDR::Stress::Lo and Hi to the range of box %box on the axis (%ax, %ay).
function IDRStress::project(%box, %ax, %ay)
{
	%h = getWord(%box, 2);
	%fx = mCos(%h);
	%fy = mSin(%h);
	$IDR::Stress::Lo = 1000000;
	$IDR::Stress::Hi = -1000000;
	for (%i = 0; %i < 4; %i++)
	{
		if (%i % 2 == 0)
			%side = getWord(%box, 3);
		else
			%side = -getWord(%box, 3);
		if (%i < 2)
			%along = getWord(%box, 5);
		else
			%along = -getWord(%box, 4);
		%x = getWord(%box, 0) + %fy * %side + %fx * %along;
		%y = getWord(%box, 1) - %fx * %side + %fy * %along;
		%d = %x * %ax + %y * %ay;
		$IDR::Stress::Lo = getMin($IDR::Stress::Lo, %d);
		$IDR::Stress::Hi = getMax($IDR::Stress::Hi, %d);
	}
}

// The largest gap between two boxes over their 4 axes. <= 0 is an overlap.
function IDRStress::gap(%a, %b)
{
	%best = -1000000;
	for (%n = 0; %n < 4; %n++)
	{
		if (%n < 2)
			%h = getWord(%a, 2);
		else
			%h = getWord(%b, 2);
		%h += (%n % 2) * $piOver2;
		%ax = mCos(%h);
		%ay = mSin(%h);
		IDRStress::project(%a, %ax, %ay);
		%lo = $IDR::Stress::Lo;
		%hi = $IDR::Stress::Hi;
		IDRStress::project(%b, %ax, %ay);
		%best = getMax(%best, getMax(%lo - $IDR::Stress::Hi, $IDR::Stress::Lo - %hi));
	}
	return %best;
}

//-----------------------------------------------------------------------------
// Measurements at a spawn
//-----------------------------------------------------------------------------

// IDRVehicleSpawn::reserve calls this at the moment of each spawn.
function IDRStress_onSpawn(%point, %vehicle)
{
	if (!$IDR::Stress::Active)
		return;
	%now = getSimTime();
	%x = getWord(%point, 0);
	%y = getWord(%point, 1);
	%z = getWord(%point, 2);
	%heading = getWord(%point, 3);
	%owner = %vehicle.idrOwner;
	%wait = 0;
	%relaxed = false;
	if (isObject(%vehicle.idrBot))
	{
		%kind = "bot";
		%name = "bot" @ %vehicle.idrBot;
		%road = IDRVehicleSpawn::roadProject(%x, %y);
		%arclen = getWord(%road, 0);
		%offset = getWord(%road, 1);
		%node = "-";
	}
	else
	{
		if (%owner.isIDRFake)
		{
			%kind = "fake";
			%name = %owner.name;
		}
		else
		{
			%kind = "real";
			%name = %owner.getPlayerName();
		}
		%arclen = getWord(%point, 4);
		%offset = getWord(%point, 6);
		%node = $IDR::Road::Main.placedFirstIndex() + getWord(%point, 7);
		if (%owner.idrQueueTime !$= "")
		{
			%wait = %now - %owner.idrQueueTime;
			%relaxed = %wait >= $IDR::Spawn::PathMaxWaitMS;
			%owner.idrQueueTime = "";
		}
	}
	$IDR::Stress::Spawns[%kind]++;
	if (%wait > 0)
		$IDR::Stress::Waited++;
	$IDR::Stress::MaxWait = getMax($IDR::Stress::MaxWait, %wait);
	if (%relaxed)
		$IDR::Stress::Relaxed++;

	// Gap to every other vehicle and every player near the point.
	%box = IDRStress::jeepBox(%x, %y, %heading);
	%minGap = 1000;
	%overlaps = 0;
	%inPath = "";
	initContainerRadiusSearch(%x SPC %y SPC %z, 400, $TypeMasks::VehicleObjectType | $TypeMasks::PlayerObjectType);
	while (isObject(%obj = containerSearchNext()))
	{
		if (%obj == %vehicle)
			continue;
		%isPlayer = %obj.getType() & $TypeMasks::PlayerObjectType;
		// The driver of the new jeep, corpses and seated players do not count.
		if (%isPlayer && (%obj == %owner.player || %obj == %vehicle.idrBot || %obj.getState() $= "Dead" || isObject(%obj.getObjectMount())))
			continue;
		%pos = %obj.getPosition();
		%dx = getWord(%pos, 0) - %x;
		%dy = getWord(%pos, 1) - %y;
		if (%dx * %dx + %dy * %dy < 400 && mAbs(getWord(%pos, 2) - %z) < 6.5)
		{
			%gap = IDRStress::gap(%box, IDRStress::pose(%obj));
			%minGap = getMin(%minGap, %gap);
			if (%gap <= 0)
			{
				%overlaps++;
				echo("IDRStress: OVERLAP at spawn of" SPC %name SPC "with" SPC %obj.getClassName() SPC %obj SPC "gap=" @ %gap);
			}
		}
		if (%isPlayer)
			continue;

		// Where the new jeep is, seen from this vehicle: for the cause of a later
		// contact. And the path rule.
		%velocity = %obj.getVelocity();
		%vx = getWord(%velocity, 0);
		%vy = getWord(%velocity, 1);
		%speed = mSqrt(%vx * %vx + %vy * %vy);
		// "along across speed" in the frame of the new jeep.
		%vehicle.stressRel[%obj] = mFloatLength(%dx * mCos(%heading) + %dy * mSin(%heading), 1)
			SPC mFloatLength(%dy * mCos(%heading) - %dx * mSin(%heading), 1) SPC mFloatLength(%speed, 1);
		if (%speed <= $IDR::Spawn::PathMinSpeed)
			continue;
		%range = getMax(%speed * $IDR::Spawn::PathTimeS, $IDR::Spawn::PathMinDistance);
		%ux = %vx / %speed;
		%uy = %vy / %speed;
		%ahead = -%dx * %ux - %dy * %uy;
		%side = mAbs(%dx * %uy - %dy * %ux);
		%hit = "";
		if (%ahead > 0 && %ahead <= %range && %side < $IDR::Spawn::PathHalfWidth)
			%hit = "line ahead=" @ %ahead SPC "side=" @ %side;
		else
		{
			%road = IDRVehicleSpawn::roadProject(getWord(%pos, 0), getWord(%pos, 1));
			if (%road !$= "none")
			{
				%roadHeading = getWord(%road, 2);
				%along = %arclen - getWord(%road, 0);
				if (%ux * mCos(%roadHeading) + %uy * mSin(%roadHeading) < 0)
					%along = -%along;
				%across = mAbs(%offset - getWord(%road, 1));
				if (%along > 0 && %along <= %range && %across < $IDR::Spawn::PathHalfWidth)
					%hit = "road ahead=" @ %along SPC "side=" @ %across;
			}
		}
		if (%hit !$= "")
		{
			%inPath = %obj;
			echo("IDRStress: IN PATH spawn of" SPC %name SPC "relaxed=" @ %relaxed SPC "vehicle" SPC %obj SPC "speed=" @ %speed SPC "range=" @ %range SPC %hit);
		}
	}
	$IDR::Stress::Overlaps += %overlaps;
	$IDR::Stress::MinGap = getMin($IDR::Stress::MinGap, %minGap);
	if (%inPath !$= "")
	{
		if (%relaxed)
			$IDR::Stress::InPathRelaxed++;
		else
			$IDR::Stress::InPathFull++;
	}

	// Distance to the jeeps that spawned in the last WatchMS.
	%recent = 1000;
	for (%i = 0; %i < $IDR::Stress::Fresh.getCount(); %i++)
	{
		%other = $IDR::Stress::Fresh.getObject(%i);
		if (%other != %vehicle)
			%recent = getMin(%recent, vectorDist(%x SPC %y SPC 0, getWords(%other.getPosition(), 0, 1) SPC 0));
	}
	$IDR::Stress::MinRecentDist = getMin($IDR::Stress::MinRecentDist, %recent);

	%vehicle.stressSpawnTime = %now;
	%vehicle.stressName = %name;
	%vehicle.stressRelaxed = %relaxed;
	%vehicle.stressDamage = %vehicle.getDamageLevel();
	if (%kind $= "fake")
		%vehicle.stressFake = true;
	$IDR::Stress::Fresh.add(%vehicle);

	echo("IDRStress: spawn" SPC %name SPC "pos=" @ %x SPC %y SPC "node=" @ %node SPC "lane=" @ mFloatLength(%offset, 1) SPC "wait=" @ %wait SPC "relaxed=" @ %relaxed SPC "minGap=" @ mFloatLength(%minGap, 2) SPC "recentDist=" @ mFloatLength(%recent, 2));

	if (%kind $= "fake")
	{
		if (!%owner.hasSpawned)
		{
			%owner.hasSpawned = true;
			$IDR::Stress::Entered++;
			if ($IDR::Stress::Entered == $IDR::Stress::Set.getCount())
				echo("IDRStress: ALL" SPC $IDR::Stress::Entered SPC "fake players spawned once, after" SPC (%now - $IDR::Stress::FirstStart) SPC "ms");
		}
		%owner.state = "drive";
		schedule(0, 0, "IDRStressDrive", %owner, %node + 1, %offset);
	}
}

// Ends the watch of each jeep that is older than WatchMS.
function IDRStress::watchFresh()
{
	%now = getSimTime();
	// Backward, because of the removal order of SimSet.
	for (%i = $IDR::Stress::Fresh.getCount() - 1; %i >= 0; %i--)
	{
		%vehicle = $IDR::Stress::Fresh.getObject(%i);
		%damaged = %vehicle.getDamageLevel() > %vehicle.stressDamage;
		if (%damaged && !%vehicle.stressDamaged)
		{
			%vehicle.stressDamaged = true;
			$IDR::Stress::Damaged++;
			echo("IDRStress: DAMAGE on new jeep of" SPC %vehicle.stressName SPC "age=" @ (%now - %vehicle.stressSpawnTime) SPC "damage=" @ (%vehicle.getDamageLevel() - %vehicle.stressDamage) SPC "contact=" @ (%vehicle.stressContact + 0) SPC "pos=" @ %vehicle.getPosition());
		}
		if (%now - %vehicle.stressSpawnTime >= $IDR::Stress::WatchMS)
			$IDR::Stress::Fresh.remove(%vehicle);
	}
}

// Called for each contact of a vehicle. Records the contacts of new jeeps.
function IDRStress::contact(%obj, %col, %speed)
{
	%now = getSimTime();
	// The engine also reports a contact of a jeep with itself.
	if (%col == %obj)
		return;
	%type = %col.getType();
	if (!(%type & ($TypeMasks::VehicleObjectType | $TypeMasks::PlayerObjectType)))
		return;
	// A seated player is a part of their vehicle.
	if (%type & $TypeMasks::PlayerObjectType && (%col.getState() $= "Dead" || isObject(%col.getObjectMount())))
		return;
	%objAge = -1;
	if (%obj.stressSpawnTime !$= "" && %now - %obj.stressSpawnTime < $IDR::Stress::WatchMS)
		%objAge = %now - %obj.stressSpawnTime;
	%colAge = -1;
	if (%col.stressSpawnTime !$= "" && %now - %col.stressSpawnTime < $IDR::Stress::WatchMS)
		%colAge = %now - %col.stressSpawnTime;
	if (%objAge < 0 && %colAge < 0)
		return;

	// %new is the younger jeep.
	if (%colAge < 0 || (%objAge >= 0 && %objAge <= %colAge))
	{
		%new = %obj;
		%other = %col;
		%age = %objAge;
		%otherAge = %colAge;
	}
	else
	{
		%new = %col;
		%other = %obj;
		%age = %colAge;
		%otherAge = %objAge;
	}
	// The engine calls the callback many times, and for both jeeps.
	if (%new.stressHit[%other] || %other.stressHit[%new])
		return;
	%new.stressHit[%other] = true;
	%new.stressContact++;
	%cause = "unknown";
	%rel = %new.stressRel[%other];
	if (%rel $= "")
		%rel = %other.stressRel[%new];
	if (%rel !$= "")
	{
		if (mAbs(getWord(%rel, 1)) >= $IDR::Spawn::PathHalfWidth)
			%cause = "steering";
		else
			%cause = "same lane";
	}
	if (%type & $TypeMasks::PlayerObjectType)
		$IDR::Stress::FootContacts++;
	else
	{
		$IDR::Stress::Contacts++;
		$IDR::Stress::Cause[%cause]++;
		if (%new.stressRelaxed)
			$IDR::Stress::ContactsRelaxed++;
	}

	// The other object as seen from the new jeep.
	%pose = IDRStress::pose(%new);
	%h = getWord(%pose, 2);
	%dx = getWord(%other.getPosition(), 0) - getWord(%pose, 0);
	%dy = getWord(%other.getPosition(), 1) - getWord(%pose, 1);
	%along = %dx * mCos(%h) + %dy * mSin(%h);
	%left = %dy * mCos(%h) - %dx * mSin(%h);
	echo("IDRStress: CONTACT new jeep of" SPC %new.stressName SPC "age=" @ %age SPC "relaxed=" @ (%new.stressRelaxed + 0) SPC "with" SPC %other.getClassName() SPC %other SPC %other.stressName SPC "otherAge=" @ %otherAge
		SPC "speed=" @ mFloatLength(vectorLen(%new.getVelocity()), 1) SPC "otherSpeed=" @ mFloatLength(vectorLen(%other.getVelocity()), 1)
		SPC "otherAhead=" @ mFloatLength(%along, 1) SPC "otherLeft=" @ mFloatLength(%left, 1) SPC "cause=" @ %cause SPC "atSpawn[along across speed:" SPC %rel @ "]");
}

package IDRStressPackage
{
	function WheeledVehicleData::onCollision(%this, %obj, %col, %vec, %speed)
	{
		if (isObject(%col))
			IDRStress::contact(%obj, %col, %speed);
		Parent::onCollision(%this, %obj, %col, %vec, %speed);
	}
};

//-----------------------------------------------------------------------------
// Load and report
//-----------------------------------------------------------------------------

function IDRStressLoad()
{
	cancel($IDR::Stress::LoadSchedule);
	if (!$IDR::Stress::Active)
		return;
	$IDR::Stress::LoadSamples++;
	%vehicles = 0;
	initContainerRadiusSearch("0 0 0", 100000, $TypeMasks::VehicleObjectType);
	while (isObject(containerSearchNext()))
		%vehicles++;
	$IDR::Stress::MaxVehicles = getMax($IDR::Stress::MaxVehicles, %vehicles);
	$IDR::Stress::MaxQueue = getMax($IDR::Stress::MaxQueue, $IDR::SpawnQueue::Count);

	if ($IDR::Stress::LoadSamples % 5 == 0)
	{
		%waiting = 0;
		%out = 0;
		for (%i = 0; %i < $IDR::Stress::Set.getCount(); %i++)
		{
			%state = $IDR::Stress::Set.getObject(%i).state;
			if (%state $= "wait")
				%waiting++;
			else if (%state $= "out")
				%out++;
		}
		echo("IDRStress: load vehicles=" @ %vehicles SPC "drivers=" @ $IDR::Stress::Driving SPC "waiting=" @ %waiting SPC "queue=" @ $IDR::SpawnQueue::Count SPC "out=" @ %out SPC "bots=" @ $IDR::BotSet.getCount() SPC "bricks=" @ $IDR::Grid::BrickSet.getCount() SPC "leader=" @ IDRPipeline::leaderArclen() SPC "iteration=" @ IDRPathGenerator::iteration());
	}
	$IDR::Stress::LoadSchedule = schedule(1000, 0, "IDRStressLoad");
}

function IDRStress::report()
{
	%seconds = mFloor((getSimTime() - $IDR::Stress::StartTime) / 1000);
	%tick = 0;
	if ($IDR::Stress::TickSamples > 0)
		%tick = mFloor($IDR::Stress::TickSum / $IDR::Stress::TickSamples);
	%text = "seconds=" @ %seconds SPC "entered=" @ $IDR::Stress::Entered
		SPC "spawns fake=" @ $IDR::Stress::Spawns["fake"] SPC "bot=" @ $IDR::Stress::Spawns["bot"] SPC "real=" @ $IDR::Stress::Spawns["real"]
		SPC "| overlaps=" @ $IDR::Stress::Overlaps SPC "minGap=" @ $IDR::Stress::MinGap SPC "minRecentDist=" @ $IDR::Stress::MinRecentDist
		SPC "inPath=" @ $IDR::Stress::InPathFull SPC "inPathRelaxed=" @ $IDR::Stress::InPathRelaxed
		SPC "| contacts2s=" @ $IDR::Stress::Contacts SPC "ofRelaxed=" @ $IDR::Stress::ContactsRelaxed
		SPC "steering=" @ $IDR::Stress::Cause["steering"] SPC "sameLane=" @ $IDR::Stress::Cause["same lane"] SPC "unknown=" @ $IDR::Stress::Cause["unknown"]
		SPC "footContacts2s=" @ $IDR::Stress::FootContacts SPC "damaged2s=" @ $IDR::Stress::Damaged
		SPC "| waited=" @ $IDR::Stress::Waited SPC "maxWaitMS=" @ $IDR::Stress::MaxWait SPC "relaxed=" @ $IDR::Stress::Relaxed SPC "maxQueue=" @ $IDR::Stress::MaxQueue
		SPC "| maxDrivers=" @ $IDR::Stress::MaxDriving SPC "deaths=" @ $IDR::Stress::Deaths SPC "refused=" @ $IDR::Stress::Refused SPC "failSafes=" @ $IDR::Stress::FailSafes
		SPC "| maxVehicles=" @ $IDR::Stress::MaxVehicles SPC "physVehicleLimit=" @ $Server::MaxPhysVehicles_Total
		SPC "tickMS(target " @ $IDR::Stress::ThinkMS @ ") avg=" @ %tick SPC "max=" @ $IDR::Stress::TickMax SPC "keepLaneMS=" @ $IDR::Stress::KeepLaneMS;
	echo("IDRStress: REPORT" SPC %text);
	return %text;
}

//-----------------------------------------------------------------------------
// Commands
//-----------------------------------------------------------------------------

function serverCmdDStress(%client, %count)
{
	if (!IDRDebugAllowed(%client, "dstress"))
		return;
	if (!IDRMath::isWholeNumber(%count))
	{
		messageClient(%client, '', "\c0Use: /dstress <count>");
		return;
	}
	IDRStress::start(%count, $IDR::Stress::JoinGapMS);
}

function serverCmdDStressBurst(%client, %count)
{
	if (!IDRDebugAllowed(%client, "dstressburst"))
		return;
	if (!IDRMath::isWholeNumber(%count))
	{
		messageClient(%client, '', "\c0Use: /dstressburst <count>");
		return;
	}
	IDRStress::start(%count, 0);
}

function serverCmdDStressReport(%client)
{
	if (!IDRDebugAllowed(%client, "dstressreport"))
		return;
	IDRStress::report();
	messageClient(%client, '', "\c6The report is in console.log.");
}

function serverCmdDStressCam(%client)
{
	if (!IDRDebugAllowed(%client, "dstresscam"))
		return;
	%point = IDRVehicleSpawn::findSpawnPoint(0, "road");
	if (%point $= "")
		return;
	// The view of the Start Racing camera, higher and farther back.
	%transform = IDRStartWait::cameraTransform(getWord(%point, 4) - 45);
	%transform = setWord(%transform, 2, getWord(%transform, 2) + 12);
	%camera = %client.camera;
	%camera.setFlyMode();
	%camera.setTransform(%transform);
	%client.setControlObject(%camera);
	messageClient(%client, '', "\c6Free camera. /dstresscam goes to the spawn rows again, /dstresscamoff ends it.");
}

function serverCmdDStressCamOff(%client)
{
	if (!IDRDebugAllowed(%client, "dstresscamoff"))
		return;
	if (isObject(%client.player))
		%client.setControlObject(%client.player);
}

function serverCmdDStressClear(%client)
{
	if (!IDRDebugAllowed(%client, "dstressclear"))
		return;
	IDRStress::report();
	IDRStress::clear();
	messageClient(%client, '', "\c6Fake players removed.");
}
