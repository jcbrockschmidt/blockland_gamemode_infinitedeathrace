//-----------------------------------------------------------------------------
// IDRPlacement: the placement (1st, 2nd, 3rd ...) of each racer.
//
// placement = 1 + the number of other racers who are farther along the main
// road. The distance is the arclen of the position of the player body (see
// IDRVehicleSpawn::roadProject). The values are in config/hud.cs.
//
// Racers: real (not AI) clients in the gamemode minigame, with a living body
// that is out of the spawn room. Bots do not count. A racer whose body is not on
// the main road keeps the last distance.
//
// State:
//   %player.idrArclen   the last distance of the body. It goes away with the
//                       body. Thus, a death or a track reset leaves no old value.
//   %client.idrPlace    the placement, or "" for a client who does not race. The
//                       HUD reads it.
//-----------------------------------------------------------------------------

// Returns true if %client gets a placement.
function IDRPlacement::isRacer(%client)
{
	return IDRCheckpoints::isTracked(%client) && !%client.player.inSpawnRoom;
}

// Gives the body of %client its distance along the road. vehicle_spawn.cs calls
// this for a new racer, so that a spawn off the projected road has a distance.
function IDRPlacement::setDistance(%client, %arclen)
{
	%client.player.idrArclen = %arclen;
}

// Measures the distance of each racer, and then sets each placement.
function IDRPlacement::update()
{
	%main = $IDR::Road::Main;
	%hasRoad = isObject(%main) && %main.placedCount() >= 2;

	%racers = 0;
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%client = ClientGroup.getObject(%i);
		%client.idrPlace = "";
		if (!IDRPlacement::isRacer(%client))
			continue;
		%player = %client.player;
		if (%hasRoad)
		{
			%pos = %player.getPosition();
			%road = IDRVehicleSpawn::roadProject(getWord(%pos, 0), getWord(%pos, 1));
			if (%road !$= "none")
				%player.idrArclen = getWord(%road, 0);
		}
		if (%player.idrArclen $= "")
			continue;
		%racer[%racers] = %client;
		%distance[%racers] = %player.idrArclen;
		%racers++;
	}

	for (%i = 0; %i < %racers; %i++)
	{
		%place = 1;
		for (%j = 0; %j < %racers; %j++)
		{
			if (%distance[%j] > %distance[%i])
				%place++;
		}
		%racer[%i].idrPlace = %place;
	}
}

// Returns %number with its English ordinal ending: 1st, 2nd, 3rd, 4th, 11th ...
function IDRPlacement::ordinal(%number)
{
	%tens = %number % 100;
	if (%tens >= 11 && %tens <= 13)
		return %number @ "th";
	%ones = %number % 10;
	if (%ones == 1)
		return %number @ "st";
	if (%ones == 2)
		return %number @ "nd";
	if (%ones == 3)
		return %number @ "rd";
	return %number @ "th";
}

// A plain function, because schedule() calls it by its name.
function IDRPlacement_tick()
{
	cancel($IDR::Placement::Schedule);
	IDRPlacement::update();
	$IDR::Placement::Schedule = schedule($IDR::Placement::PollMS, 0, "IDRPlacement_tick");
}

// A global schedule stays after a server stop and start in the same game
// process, and this file runs again at every server start.
cancel($IDR::Placement::Schedule);
$IDR::Placement::Schedule = schedule($IDR::Placement::PollMS, 0, "IDRPlacement_tick");
