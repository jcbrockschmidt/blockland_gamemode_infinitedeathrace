//-----------------------------------------------------------------------------
// TEMPORARY: spawn test. The bots are the simulated players: they race and
// spawn with the same rules as players (see gameplay/racers.cs and
// vehicle_spawn.cs). The test sets the number of racers, and measures each spawn
// of a racer (bot or player).
//
// Commands (admins only):
//   /dspawntest <racers> [hostile]  starts a test with <racers> racers (the
//                                   players count, bots fill up). With hostile 1,
//                                   every bot jeep has a gunner with the same gun
//                                   and a better aim (see IDRSpawnTest::start).
//   /dspawntestreport               writes the totals to console.log
//   /dspawntestend                  ends the test and loads the config again
//
// MEASUREMENTS, with checks that do not use the spawn rules:
//   - At each spawn: the gap between the box of the new jeep and each vehicle
//     and player (<= 0 is an overlap); the distance along the road to the
//     nearest racer ahead and behind; the distance to the oldest end of the
//     track; the position as a fraction behind the leader.
//   - For WatchMS after each spawn: each contact of the new jeep with a vehicle
//     or a player (the onCollision callback of the engine), damage to the jeep,
//     and the death of its driver.
//   - Each second: the server load (the real time between two ticks).
//
// The relative position of the other jeep at the spawn (along and across the
// heading of the new jeep) is in the log line of each contact.
//-----------------------------------------------------------------------------

$IDR::SpawnTest::WatchMS = 3000;
$IDR::SpawnTest::TickMS = 100;
// The hostile settings (see IDRSpawnTest::start).
$IDR::SpawnTest::HostileGun = "RPX_m4a1Item";
$IDR::SpawnTest::HostileAimError = 0.1;
$IDR::SpawnTest::HostileAimErrorPerUnit = 0.05;

// Globals and global schedules stay after a server stop and start.
cancel($IDR::SpawnTest::Schedule);
$IDR::SpawnTest::Active = false;

function IDRSpawnTest::resetTotals()
{
	$IDR::SpawnTest::StartTime = getSimTime();
	$IDR::SpawnTest::StartBotSpawns = $IDR::Bot::SpawnCount;
	$IDR::SpawnTest::StartBotFails = $IDR::Bot::SpawnFailCount;
	$IDR::SpawnTest::Spawns = 0;
	$IDR::SpawnTest::PlayerSpawns = 0;
	$IDR::SpawnTest::Overlaps = 0;
	$IDR::SpawnTest::MinGap = 1000;
	$IDR::SpawnTest::MinAhead = 100000;
	$IDR::SpawnTest::MinBehind = 100000;
	$IDR::SpawnTest::MinTail = 100000;
	$IDR::SpawnTest::FractionSum = 0;
	$IDR::SpawnTest::FractionMin = 1;
	$IDR::SpawnTest::FractionMax = 0;
	$IDR::SpawnTest::Contacts = 0;
	$IDR::SpawnTest::ContactJeeps = 0;
	$IDR::SpawnTest::FootContacts = 0;
	$IDR::SpawnTest::Damaged = 0;
	$IDR::SpawnTest::EarlyDeaths = 0;
	$IDR::SpawnTest::TickSamples = 0;
	$IDR::SpawnTest::TickSum = 0;
	$IDR::SpawnTest::TickMax = 0;
	$IDR::SpawnTest::LastTickReal = "";
	$IDR::SpawnTest::MaxBricks = 0;
	$IDR::SpawnTest::MaxRacers = 0;
}

// Starts a test with %racers racers. With %hostile, every bot jeep gets a gunner
// with $IDR::SpawnTest::HostileGun and the aim errors of the hostile settings.
// The settings stay until end() loads the config again.
function IDRSpawnTest::start(%racers, %hostile)
{
	$IDR::Bot::MinRacers = %racers;
	if (%hostile)
	{
		$IDR::Gunner::Chance = 1;
		$IDR::Gunner::Gun = $IDR::SpawnTest::HostileGun;
		$IDR::Gunner::AimError = $IDR::SpawnTest::HostileAimError;
		$IDR::Gunner::AimErrorPerUnit = $IDR::SpawnTest::HostileAimErrorPerUnit;
	}
	if (!isObject($IDR::SpawnTest::Fresh))
		$IDR::SpawnTest::Fresh = new SimSet();
	IDRSpawnTest::resetTotals();
	activatePackage(IDRSpawnTestPackage);
	$IDR::SpawnTest::Active = true;
	IDRSpawnTestTick();
	echo("IDRSpawnTest: start racers=" @ %racers SPC "hostile=" @ (%hostile + 0) SPC "trail=" @ IDRRacers::trailBehind());
}

function IDRSpawnTest::end()
{
	IDRSpawnTest::report();
	cancel($IDR::SpawnTest::Schedule);
	deactivatePackage(IDRSpawnTestPackage);
	$IDR::SpawnTest::Active = false;
	if (isObject($IDR::SpawnTest::Fresh))
		$IDR::SpawnTest::Fresh.clear();
	exec("Add-Ons/Gamemode_Infinite_Death_Race/scripts/config/main.cs");
}

function IDRSpawnTestTick()
{
	cancel($IDR::SpawnTest::Schedule);
	if (!$IDR::SpawnTest::Active)
		return;
	%real = getRealTime();
	if ($IDR::SpawnTest::LastTickReal !$= "")
	{
		%gap = %real - $IDR::SpawnTest::LastTickReal;
		$IDR::SpawnTest::TickSamples++;
		$IDR::SpawnTest::TickSum += %gap;
		$IDR::SpawnTest::TickMax = getMax($IDR::SpawnTest::TickMax, %gap);
	}
	$IDR::SpawnTest::LastTickReal = %real;
	$IDR::SpawnTest::MaxBricks = getMax($IDR::SpawnTest::MaxBricks, $IDR::Grid::BrickSet.getCount());
	$IDR::SpawnTest::MaxRacers = getMax($IDR::SpawnTest::MaxRacers, $IDR::Placement::Count);
	IDRSpawnTest::watchFresh();
	$IDR::SpawnTest::Schedule = schedule($IDR::SpawnTest::TickMS, 0, "IDRSpawnTestTick");
}

//-----------------------------------------------------------------------------
// Independent geometry: boxes "x y heading halfWidth back front"
//-----------------------------------------------------------------------------

function IDRSpawnTest::pose(%obj)
{
	%pos = %obj.getPosition();
	%forward = %obj.getForwardVector();
	%heading = mAtan(getWord(%forward, 1), getWord(%forward, 0));
	if (%obj.getType() & $TypeMasks::PlayerObjectType)
		return getWords(%pos, 0, 1) SPC %heading SPC 0.625 SPC 0.625 SPC 0.625;
	// Model bounds of NewJeep.dts.
	return getWords(%pos, 0, 1) SPC %heading SPC 1.9 SPC 3.18 SPC 3.36;
}

// Sets $IDR::SpawnTest::Lo and Hi to the range of box %box on the axis (%ax, %ay).
function IDRSpawnTest::project(%box, %ax, %ay)
{
	%h = getWord(%box, 2);
	%fx = mCos(%h);
	%fy = mSin(%h);
	$IDR::SpawnTest::Lo = 1000000;
	$IDR::SpawnTest::Hi = -1000000;
	for (%i = 0; %i < 4; %i++)
	{
		%side = (%i % 2 == 0) ? getWord(%box, 3) : -getWord(%box, 3);
		%along = (%i < 2) ? getWord(%box, 5) : -getWord(%box, 4);
		%x = getWord(%box, 0) + %fy * %side + %fx * %along;
		%y = getWord(%box, 1) - %fx * %side + %fy * %along;
		%d = %x * %ax + %y * %ay;
		$IDR::SpawnTest::Lo = getMin($IDR::SpawnTest::Lo, %d);
		$IDR::SpawnTest::Hi = getMax($IDR::SpawnTest::Hi, %d);
	}
}

// The largest gap between two boxes over their 4 axes. <= 0 is an overlap.
function IDRSpawnTest::gap(%a, %b)
{
	%best = -1000000;
	for (%n = 0; %n < 4; %n++)
	{
		%h = (%n < 2) ? getWord(%a, 2) : getWord(%b, 2);
		%h += (%n % 2) * $piOver2;
		%ax = mCos(%h);
		%ay = mSin(%h);
		IDRSpawnTest::project(%a, %ax, %ay);
		%lo = $IDR::SpawnTest::Lo;
		%hi = $IDR::SpawnTest::Hi;
		IDRSpawnTest::project(%b, %ax, %ay);
		%best = getMax(%best, getMax(%lo - $IDR::SpawnTest::Hi, $IDR::SpawnTest::Lo - %hi));
	}
	return %best;
}

//-----------------------------------------------------------------------------
// Measurements
//-----------------------------------------------------------------------------

// IDRVehicleSpawn::recordSpawn calls this at the moment of each spawn of a
// racer. The racer snapshot of the spawn search ($IDR::Scan::Racer*) is still
// the one of this spawn.
function IDRSpawnTest_onSpawn(%point, %vehicle)
{
	if (!$IDR::SpawnTest::Active)
		return;
	%x = getWord(%point, 0);
	%y = getWord(%point, 1);
	%z = getWord(%point, 2);
	%heading = getWord(%point, 3);
	%arclen = getWord(%point, 4);
	if (isObject(%vehicle.idrBot))
	{
		%body = %vehicle.idrBot;
		%name = "bot" @ %body;
	}
	else
	{
		%body = %vehicle.idrOwner.player;
		%name = %vehicle.idrOwner.getPlayerName();
		$IDR::SpawnTest::PlayerSpawns++;
	}
	$IDR::SpawnTest::Spawns++;

	// The distance along the road to the nearest racer ahead and behind.
	%ahead = 100000;
	%behind = 100000;
	for (%i = 0; %i < $IDR::Scan::RacerCount; %i++)
	{
		%other = $IDR::Scan::RacerArclen[%i];
		if (%other $= "")
			continue;
		if (%other >= %arclen)
			%ahead = getMin(%ahead, %other - %arclen);
		else
			%behind = getMin(%behind, %arclen - %other);
	}
	$IDR::SpawnTest::MinAhead = getMin($IDR::SpawnTest::MinAhead, %ahead);
	$IDR::SpawnTest::MinBehind = getMin($IDR::SpawnTest::MinBehind, %behind);

	%tail = $IDR::Road::Main.placedAt(0).arclen;
	%leader = IDRPipeline::leaderArclen();
	$IDR::SpawnTest::MinTail = getMin($IDR::SpawnTest::MinTail, %arclen - %tail);
	%fraction = 0;
	if (%leader > %tail)
		%fraction = (%leader - %arclen) / (%leader - %tail);
	$IDR::SpawnTest::FractionSum += %fraction;
	$IDR::SpawnTest::FractionMin = getMin($IDR::SpawnTest::FractionMin, %fraction);
	$IDR::SpawnTest::FractionMax = getMax($IDR::SpawnTest::FractionMax, %fraction);

	// Gap to every other vehicle and every player near the point, and the
	// position of the other vehicles for the log line of a later contact.
	%box = %x SPC %y SPC %heading SPC 1.9 SPC 3.18 SPC 3.36;
	%minGap = 1000;
	initContainerRadiusSearch(%x SPC %y SPC %z, 150, $TypeMasks::VehicleObjectType | $TypeMasks::PlayerObjectType);
	while (isObject(%obj = containerSearchNext()))
	{
		if (%obj == %vehicle)
			continue;
		%isPlayer = %obj.getType() & $TypeMasks::PlayerObjectType;
		// The driver of the new jeep, corpses and seated players do not count.
		if (%isPlayer && (%obj == %body || %obj.getState() $= "Dead" || isObject(%obj.getObjectMount())))
			continue;
		%pos = %obj.getPosition();
		%dx = getWord(%pos, 0) - %x;
		%dy = getWord(%pos, 1) - %y;
		if (!%isPlayer)
			%vehicle.testRel[%obj] = mFloatLength(%dx * mCos(%heading) + %dy * mSin(%heading), 1)
				SPC mFloatLength(%dy * mCos(%heading) - %dx * mSin(%heading), 1) SPC mFloatLength(vectorLen(%obj.getVelocity()), 1);
		if (%dx * %dx + %dy * %dy > 400 || mAbs(getWord(%pos, 2) - %z) > 6.5)
			continue;
		%gap = IDRSpawnTest::gap(%box, IDRSpawnTest::pose(%obj));
		%minGap = getMin(%minGap, %gap);
		if (%gap <= 0)
		{
			$IDR::SpawnTest::Overlaps++;
			echo("IDRSpawnTest: OVERLAP at spawn of" SPC %name SPC "with" SPC %obj.getClassName() SPC %obj SPC "gap=" @ %gap);
		}
	}
	$IDR::SpawnTest::MinGap = getMin($IDR::SpawnTest::MinGap, %minGap);

	%vehicle.testSpawnTime = getSimTime();
	%vehicle.testName = %name;
	%vehicle.testBody = %body;
	%vehicle.testDamage = %vehicle.getDamageLevel();
	$IDR::SpawnTest::Fresh.add(%vehicle);
	echo("IDRSpawnTest: spawn" SPC %name SPC "arclen=" @ mFloatLength(%arclen, 1) SPC "fraction=" @ mFloatLength(%fraction, 2) SPC "tail=" @ mFloatLength(%arclen - %tail, 1)
		SPC "racerAhead=" @ mFloatLength(%ahead, 1) SPC "racerBehind=" @ mFloatLength(%behind, 1) SPC "minGap=" @ mFloatLength(%minGap, 2) SPC "lane=" @ mFloatLength(getWord(%point, 6), 1));
}

// Ends the watch of each jeep older than WatchMS. Records damage and early deaths.
function IDRSpawnTest::watchFresh()
{
	%now = getSimTime();
	// Backward, because of the removal order of SimSet.
	for (%i = $IDR::SpawnTest::Fresh.getCount() - 1; %i >= 0; %i--)
	{
		%vehicle = $IDR::SpawnTest::Fresh.getObject(%i);
		%age = %now - %vehicle.testSpawnTime;
		if (!%vehicle.testDamaged && %vehicle.getDamageLevel() > %vehicle.testDamage)
		{
			%vehicle.testDamaged = true;
			$IDR::SpawnTest::Damaged++;
			echo("IDRSpawnTest: DAMAGE on new jeep of" SPC %vehicle.testName SPC "age=" @ %age SPC "damage=" @ mFloatLength(%vehicle.getDamageLevel() - %vehicle.testDamage, 1) SPC "contacts=" @ (%vehicle.testContacts + 0));
		}
		%body = %vehicle.testBody;
		if (!%vehicle.testDied && (!isObject(%body) || %body.getState() $= "Dead"))
		{
			%vehicle.testDied = true;
			$IDR::SpawnTest::EarlyDeaths++;
			echo("IDRSpawnTest: EARLY DEATH of" SPC %vehicle.testName SPC "age=" @ %age SPC "pos=" @ %vehicle.getPosition());
		}
		if (%age >= $IDR::SpawnTest::WatchMS)
			$IDR::SpawnTest::Fresh.remove(%vehicle);
	}
}

// Called for each contact of a vehicle. Records the contacts of new jeeps.
function IDRSpawnTest::contact(%obj, %col)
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
	%objFresh = %obj.testSpawnTime !$= "" && %now - %obj.testSpawnTime < $IDR::SpawnTest::WatchMS;
	%colFresh = %col.testSpawnTime !$= "" && %now - %col.testSpawnTime < $IDR::SpawnTest::WatchMS;
	if (!%objFresh && !%colFresh)
		return;
	// %new is the younger jeep.
	if (%objFresh && (!%colFresh || %obj.testSpawnTime >= %col.testSpawnTime))
	{
		%new = %obj;
		%other = %col;
	}
	else
	{
		%new = %col;
		%other = %obj;
	}
	// The engine calls the callback many times, and for both jeeps.
	if (%new.testHit[%other] || %other.testHit[%new])
		return;
	%new.testHit[%other] = true;
	%new.testContacts++;
	if (%type & $TypeMasks::PlayerObjectType)
		$IDR::SpawnTest::FootContacts++;
	else
	{
		$IDR::SpawnTest::Contacts++;
		if (%other.testSpawnTime !$= "" && %now - %other.testSpawnTime < $IDR::SpawnTest::WatchMS)
			$IDR::SpawnTest::ContactJeeps++;
	}
	%rel = %new.testRel[%other];
	if (%rel $= "")
		%rel = %other.testRel[%new];
	echo("IDRSpawnTest: CONTACT new jeep of" SPC %new.testName SPC "age=" @ (%now - %new.testSpawnTime) SPC "with" SPC %other.getClassName() SPC %other SPC %other.testName
		SPC "speed=" @ mFloatLength(vectorLen(%new.getVelocity()), 1) SPC "otherSpeed=" @ mFloatLength(vectorLen(%other.getVelocity()), 1)
		SPC "atSpawn[along across speed:" SPC %rel @ "]");
}

package IDRSpawnTestPackage
{
	function WheeledVehicleData::onCollision(%this, %obj, %col, %vec, %speed)
	{
		if (isObject(%col))
			IDRSpawnTest::contact(%obj, %col);
		Parent::onCollision(%this, %obj, %col, %vec, %speed);
	}
};

function IDRSpawnTest::report()
{
	%seconds = mFloor((getSimTime() - $IDR::SpawnTest::StartTime) / 1000);
	%spawns = getMax(1, $IDR::SpawnTest::Spawns);
	%tick = 0;
	if ($IDR::SpawnTest::TickSamples > 0)
		%tick = mFloor($IDR::SpawnTest::TickSum / $IDR::SpawnTest::TickSamples);
	%text = "seconds=" @ %seconds SPC "racers=" @ $IDR::Bot::MinRacers SPC "maxPlaced=" @ $IDR::SpawnTest::MaxRacers SPC "trail=" @ IDRRacers::trailBehind()
		SPC "| spawns=" @ $IDR::SpawnTest::Spawns SPC "players=" @ $IDR::SpawnTest::PlayerSpawns SPC "botFails=" @ ($IDR::Bot::SpawnFailCount - $IDR::SpawnTest::StartBotFails)
		SPC "| overlaps=" @ $IDR::SpawnTest::Overlaps SPC "minGap=" @ mFloatLength($IDR::SpawnTest::MinGap, 2)
		SPC "minRacerAhead=" @ mFloatLength($IDR::SpawnTest::MinAhead, 1) SPC "minRacerBehind=" @ mFloatLength($IDR::SpawnTest::MinBehind, 1)
		SPC "| fraction avg=" @ mFloatLength($IDR::SpawnTest::FractionSum / %spawns, 2) SPC "min=" @ mFloatLength($IDR::SpawnTest::FractionMin, 2) SPC "max=" @ mFloatLength($IDR::SpawnTest::FractionMax, 2)
		SPC "minTail=" @ mFloatLength($IDR::SpawnTest::MinTail, 1)
		SPC "| contacts=" @ $IDR::SpawnTest::Contacts SPC "withNewJeep=" @ $IDR::SpawnTest::ContactJeeps SPC "foot=" @ $IDR::SpawnTest::FootContacts
		SPC "damaged=" @ $IDR::SpawnTest::Damaged SPC "earlyDeaths=" @ $IDR::SpawnTest::EarlyDeaths SPC "(watch " @ $IDR::SpawnTest::WatchMS @ " ms)"
		SPC "| maxBricks=" @ $IDR::SpawnTest::MaxBricks SPC "tickMS(target " @ $IDR::SpawnTest::TickMS @ ") avg=" @ %tick SPC "max=" @ $IDR::SpawnTest::TickMax;
	echo("IDRSpawnTest: REPORT" SPC %text);
	return %text;
}

//-----------------------------------------------------------------------------
// Commands
//-----------------------------------------------------------------------------

function serverCmdDSpawnTest(%client, %racers, %hostile)
{
	if (!IDRDebugAllowed(%client, "dspawntest"))
		return;
	if (!IDRMath::isWholeNumber(%racers))
	{
		messageClient(%client, '', "\c0Use: /dspawntest <racers> [hostile 0/1]");
		return;
	}
	IDRSpawnTest::start(%racers, %hostile == 1);
	messageClient(%client, '', "\c6Spawn test started. /dspawntestreport, /dspawntestend.");
}

function serverCmdDSpawnTestReport(%client)
{
	if (!IDRDebugAllowed(%client, "dspawntestreport"))
		return;
	IDRSpawnTest::report();
	messageClient(%client, '', "\c6The report is in console.log.");
}

function serverCmdDSpawnTestEnd(%client)
{
	if (!IDRDebugAllowed(%client, "dspawntestend"))
		return;
	IDRSpawnTest::end();
	messageClient(%client, '', "\c6Spawn test ended. The config is loaded again.");
}
