//-----------------------------------------------------------------------------
// TEMPORARY: launch test. It reproduces the physics glitch that launches a jeep
// into the air (see gameplay/launch_guard.cs), and measures the flight of the
// racer jeeps.
//
// A pair:
//   - the target drives as usual: a bot follows the road at
//     $IDR::Bot::MoveSpeed. With "/dlaunchtest me", the target is the vehicle
//     of the caller (a player racer), who drives it.
//   - the rammer is a bot. It drives at full throttle (1.0, the speed of a
//     player), and its destination is always a point a short time ahead of the
//     target. Thus, it rams the target again and again.
// At the start, the rammer moves to RamStartBehind units behind the target, in
// the same lane, at the speed of the target. Both jeeps get full health at each
// tick, so that the collisions do not destroy them. When the pair is lost (a
// bot died or left its jeep, or the player is not in a vehicle), the test makes
// a new pair.
//
// The guard watches only vehicles with a player racer. While the test runs, it
// sets $IDR::Launch::DebugBots, so that the guard also puts bot jeeps back.
//
// Measurements, each TickMS, for every racer jeep (the test pair and all other
// racers): the largest height above the road, upward speed and speed. The log
// has a line for each tick in which a jeep of the pair is above FlightHeight or
// faster than FlightSpeed, and a line for each launch that the guard handles
// (IDRLaunchTest_onLaunch).
//
// Commands (admins only):
//   /dlaunchtest [me]    starts the test (me: the rammer rams the caller)
//   /dlaunchtestreport   writes the totals to console.log
//   /dlaunchtestend      ends the test; the rammer drives as usual again
//-----------------------------------------------------------------------------

$IDR::LaunchTest::TickMS = 100;
$IDR::LaunchTest::RamStartBehind = 20.0;
$IDR::LaunchTest::RamSpeed = 1.0;
// The rammer aims at the position of the target this many seconds later.
$IDR::LaunchTest::RamLeadSeconds = 0.3;
$IDR::LaunchTest::FlightHeight = 3.0;
$IDR::LaunchTest::FlightSpeed = 35.0;

// Globals and global schedules stay after a server stop and start.
cancel($IDR::LaunchTest::Schedule);
$IDR::LaunchTest::Active = false;

// %client is the target player, or 0 for a bot target.
function IDRLaunchTest::start(%client)
{
	$IDR::LaunchTest::TargetClient = %client;
	$IDR::Launch::DebugBots = true;
	$IDR::LaunchTest::StartTime = getSimTime();
	$IDR::LaunchTest::Pairs = 0;
	$IDR::LaunchTest::Launches = 0;
	$IDR::LaunchTest::PairLaunches = 0;
	$IDR::LaunchTest::MaxHeight = -1000;
	$IDR::LaunchTest::MaxUp = -1000;
	$IDR::LaunchTest::MaxSpeed = 0;
	$IDR::LaunchTest::OtherMaxHeight = -1000;
	$IDR::LaunchTest::OtherMaxUp = -1000;
	$IDR::LaunchTest::OtherMaxSpeed = 0;
	$IDR::LaunchTest::Target = 0;
	$IDR::LaunchTest::Rammer = 0;
	$IDR::LaunchTest::Active = true;
	echo("IDRLaunchTest: start");
	IDRLaunchTestTick();
}

function IDRLaunchTest::end()
{
	IDRLaunchTest::report();
	cancel($IDR::LaunchTest::Schedule);
	$IDR::LaunchTest::Active = false;
	$IDR::Launch::DebugBots = false;
	IDRLaunchTest::releaseRammer();
}

// The rammer drives as usual again.
function IDRLaunchTest::releaseRammer()
{
	%rammer = $IDR::LaunchTest::Rammer;
	$IDR::LaunchTest::Rammer = 0;
	$IDR::LaunchTest::Target = 0;
	$IDR::LaunchTest::TargetVehicle = 0;
	if (!IDRLaunchTest::isDriving(%rammer))
		return;
	%rammer.setMoveSpeed($IDR::Bot::MoveSpeed);
	%arclen = IDRRacers::measure(%rammer);
	if (%arclen !$= "")
		IDRBots::startDriving(%rammer, %rammer.idrVehicle, IDRRoad::nodeAfter(%arclen));
}

// Returns true if %bot is a bot racer in a jeep that works.
function IDRLaunchTest::isDriving(%bot)
{
	return isObject(%bot) && $IDR::BotSet.isMember(%bot) && %bot.getState() !$= "Dead"
		&& !IDRBots::hasLostVehicle(%bot) && !%bot.idrWaiting;
}

// Selects a new pair, and puts the rammer behind the target. Returns true if it
// found a pair.
function IDRLaunchTest::makePair()
{
	IDRLaunchTest::releaseRammer();
	%n = 0;
	for (%i = 0; %i < $IDR::BotSet.getCount(); %i++)
	{
		%bot = $IDR::BotSet.getObject(%i);
		if (IDRLaunchTest::isDriving(%bot) && IDRRacers::measure(%bot) !$= "")
		{
			%list[%n] = %bot;
			%n++;
		}
	}
	%client = $IDR::LaunchTest::TargetClient;
	if (isObject(%client))
	{
		if (%n < 1 || !IDRLaunchTest::isPlayerTargetReady(%client))
			return false;
		%target = %client.player;
		%targetVehicle = %target.getObjectMount();
		// The rammer is the bot nearest to the player along the road.
		%rammer = %list[0];
		%arclen = IDRRacers::measure(%target);
		for (%i = 1; %i < %n; %i++)
		{
			if (mAbs(%list[%i].idrArclen - %arclen) < mAbs(%rammer.idrArclen - %arclen))
				%rammer = %list[%i];
		}
	}
	else
	{
		if (%n < 2)
			return false;
		// The target is the bot farthest behind on the road: the road behind it
		// exists for the start position of the rammer.
		%target = %list[0];
		for (%i = 1; %i < %n; %i++)
		{
			if (%list[%i].idrArclen < %target.idrArclen)
				%target = %list[%i];
		}
		%rammer = (%target == %list[0]) ? %list[1] : %list[0];
		%targetVehicle = %target.idrVehicle;
	}

	%road = IDRRoad::project(getWord(%targetVehicle.getPosition(), 0), getWord(%targetVehicle.getPosition(), 1));
	if (%road $= "none")
		return false;
	%arclen = getWord(%road, 0) - $IDR::LaunchTest::RamStartBehind;
	%pose = IDRRoad::pose(%arclen);
	%heading = getWord(%pose, 2);
	%xy = IDRMath::pointAtOffset(getWord(%pose, 0), getWord(%pose, 1), %heading, getWord(%road, 1));
	%z = IDRVehicleSpawn::roadSurfaceZ(getWord(%xy, 0), getWord(%xy, 1));
	if (%z $= "")
		return false;

	%vehicle = %rammer.idrVehicle;
	%vehicle.setTransform(%xy SPC (%z + $IDR::Spawn::HeightAboveRoad) SPC IDRVehicle::headingRotation(%heading));
	%vehicle.setAngularVelocity("0 0 0");
	%vehicle.setVelocity(%targetVehicle.getVelocity());
	%rammer.setMoveSpeed($IDR::LaunchTest::RamSpeed);

	$IDR::LaunchTest::Target = %target;
	$IDR::LaunchTest::TargetVehicle = %targetVehicle;
	$IDR::LaunchTest::Rammer = %rammer;
	$IDR::LaunchTest::Pairs++;
	echo("IDRLaunchTest: pair" SPC $IDR::LaunchTest::Pairs SPC "target=" @ IDRRacers::name(%target) SPC "jeep" SPC %targetVehicle SPC "rammer=bot" @ %rammer SPC "jeep" SPC %vehicle SPC "at arclen=" @ mFloatLength(%arclen, 1));
	return true;
}

// Returns true if the player of %client races and is in a vehicle that works.
function IDRLaunchTest::isPlayerTargetReady(%client)
{
	if (!IDRRacers::isPlayerRacer(%client))
		return false;
	%vehicle = %client.player.getObjectMount();
	return isObject(%vehicle) && (%vehicle.getType() & $TypeMasks::VehicleObjectType) && %vehicle.getDamageState() $= "Enabled";
}

// Returns true if the target of the pair can still be rammed.
function IDRLaunchTest::isTargetReady()
{
	%target = $IDR::LaunchTest::Target;
	if (isObject($IDR::LaunchTest::TargetClient))
		return IDRLaunchTest::isPlayerTargetReady($IDR::LaunchTest::TargetClient)
			&& $IDR::LaunchTest::TargetClient.player == %target && %target.getObjectMount() == $IDR::LaunchTest::TargetVehicle;
	return IDRLaunchTest::isDriving(%target);
}

function IDRLaunchTestTick()
{
	cancel($IDR::LaunchTest::Schedule);
	if (!$IDR::LaunchTest::Active)
		return;
	$IDR::LaunchTest::Schedule = schedule($IDR::LaunchTest::TickMS, 0, "IDRLaunchTestTick");
	if ($IDR::ResetPending || !IDRRoad::isTrackReady())
		return;

	%rammer = $IDR::LaunchTest::Rammer;
	if (!IDRLaunchTest::isTargetReady() || !IDRLaunchTest::isDriving(%rammer))
	{
		if (!IDRLaunchTest::makePair())
			return;
		%rammer = $IDR::LaunchTest::Rammer;
	}
	%targetVehicle = $IDR::LaunchTest::TargetVehicle;
	%rammerVehicle = %rammer.idrVehicle;
	%targetVehicle.setDamageLevel(0);
	%rammerVehicle.setDamageLevel(0);

	// The rammer aims a short time ahead of the target. Its own navigation
	// target is far ahead on the same line, so that steer() does not select a
	// new road point.
	%aim = vectorAdd(%targetVehicle.getPosition(), vectorScale(%targetVehicle.getVelocity(), $IDR::LaunchTest::RamLeadSeconds));
	%rammer.setMoveDestination(getWords(%aim, 0, 1) SPC $IDR::Grid::RoadTopZ);
	%from = %rammerVehicle.getPosition();
	%dx = getWord(%aim, 0) - getWord(%from, 0);
	%dy = getWord(%aim, 1) - getWord(%from, 1);
	%len = mSqrt(%dx * %dx + %dy * %dy);
	if (%len > 0.01)
	{
		%rammer.idrDirX = %dx / %len;
		%rammer.idrDirY = %dy / %len;
		%rammer.idrTargetX = getWord(%from, 0) + %rammer.idrDirX * 1000;
		%rammer.idrTargetY = getWord(%from, 1) + %rammer.idrDirY * 1000;
	}

	// Measurements of every racer jeep.
	%racers = IDRRacers::list();
	for (%i = 0; %i < %racers; %i++)
	{
		%vehicle = $IDR::Racer::Body[%i].getObjectMount();
		if (!isObject(%vehicle) || !(%vehicle.getType() & $TypeMasks::VehicleObjectType))
			continue;
		%velocity = %vehicle.getVelocity();
		%up = getWord(%velocity, 2);
		%speed = vectorLen(%velocity);
		%height = getWord(%vehicle.getPosition(), 2) - $IDR::Grid::RoadTopZ;
		%pair = (%vehicle == %targetVehicle || %vehicle == %rammerVehicle);
		if (%pair)
		{
			$IDR::LaunchTest::MaxHeight = getMax($IDR::LaunchTest::MaxHeight, %height);
			$IDR::LaunchTest::MaxUp = getMax($IDR::LaunchTest::MaxUp, %up);
			$IDR::LaunchTest::MaxSpeed = getMax($IDR::LaunchTest::MaxSpeed, %speed);
		}
		else
		{
			$IDR::LaunchTest::OtherMaxHeight = getMax($IDR::LaunchTest::OtherMaxHeight, %height);
			$IDR::LaunchTest::OtherMaxUp = getMax($IDR::LaunchTest::OtherMaxUp, %up);
			$IDR::LaunchTest::OtherMaxSpeed = getMax($IDR::LaunchTest::OtherMaxSpeed, %speed);
		}
		if (%pair &&(%height > $IDR::LaunchTest::FlightHeight || %speed > $IDR::LaunchTest::FlightSpeed))
			echo("IDRLaunchTest: FLIGHT" SPC ((%vehicle == %targetVehicle) ? "target" : "rammer") SPC %vehicle SPC "height=" @ mFloatLength(%height, 2) SPC "up=" @ mFloatLength(%up, 1) SPC "speed=" @ mFloatLength(%speed, 1) SPC "pos=" @ %vehicle.getPosition());
	}
}

// launch_guard.cs calls this for each launch that it handles.
function IDRLaunchTest_onLaunch(%vehicle, %why)
{
	if (!$IDR::LaunchTest::Active)
		return;
	$IDR::LaunchTest::Launches++;
	%pair = isObject($IDR::LaunchTest::Rammer) && (%vehicle == $IDR::LaunchTest::TargetVehicle || %vehicle == $IDR::LaunchTest::Rammer.idrVehicle);
	if (%pair)
		$IDR::LaunchTest::PairLaunches++;
	echo("IDRLaunchTest: LAUNCH" SPC %vehicle SPC "pair=" @ %pair SPC %why);
}

function IDRLaunchTest::report()
{
	%seconds = mFloor((getSimTime() - $IDR::LaunchTest::StartTime) / 1000);
	%text = "seconds=" @ %seconds SPC "pairs=" @ $IDR::LaunchTest::Pairs SPC "launches=" @ $IDR::LaunchTest::Launches SPC "pairLaunches=" @ $IDR::LaunchTest::PairLaunches
		SPC "| pair max height=" @ mFloatLength($IDR::LaunchTest::MaxHeight, 2) SPC "up=" @ mFloatLength($IDR::LaunchTest::MaxUp, 1) SPC "speed=" @ mFloatLength($IDR::LaunchTest::MaxSpeed, 1)
		SPC "| others max height=" @ mFloatLength($IDR::LaunchTest::OtherMaxHeight, 2) SPC "up=" @ mFloatLength($IDR::LaunchTest::OtherMaxUp, 1) SPC "speed=" @ mFloatLength($IDR::LaunchTest::OtherMaxSpeed, 1);
	echo("IDRLaunchTest: REPORT" SPC %text);
	return %text;
}

//-----------------------------------------------------------------------------
// Commands
//-----------------------------------------------------------------------------

function serverCmdDLaunchTest(%client, %who)
{
	if (!IDRDebugAllowed(%client, "dlaunchtest"))
		return;
	IDRLaunchTest::start(%who $= "me" ? %client : 0);
	messageClient(%client, '', "\c6Launch test started. /dlaunchtestreport, /dlaunchtestend.");
}

function serverCmdDLaunchTestReport(%client)
{
	if (!IDRDebugAllowed(%client, "dlaunchtestreport"))
		return;
	IDRLaunchTest::report();
	messageClient(%client, '', "\c6The report is in console.log.");
}

function serverCmdDLaunchTestEnd(%client)
{
	if (!IDRDebugAllowed(%client, "dlaunchtestend"))
		return;
	IDRLaunchTest::end();
	messageClient(%client, '', "\c6Launch test ended.");
}
