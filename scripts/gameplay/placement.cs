//-----------------------------------------------------------------------------
// IDRPlacement: the placement (1st, 2nd, 3rd ...) of each racer.
//
// placement = 1 + the number of other racers who are farther along the main
// road. Racers are players and bots (see racers.cs). The distance is the arclen
// of the position of the body (IDRRacers::measure). A racer whose body is not on
// the main road keeps the last distance. The values are in config/hud.cs.
//
// State:
//   %body.idrArclen        the last distance of the body. It goes away with the
//                          body. Thus, a death or a track reset leaves no old
//                          value.
//   %body.idrPlace         the placement of a racer.
//   %client.idrPlace       the placement, or "" for a client who does not race.
//                          The HUD reads it.
//   $IDR::Placement::Count the number of racers with a placement.
//-----------------------------------------------------------------------------

// Measures the distance of each racer, and then sets each placement.
function IDRPlacement::update()
{
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
		ClientGroup.getObject(%i).idrPlace = "";

	%main = $IDR::Road::Main;
	%hasRoad = isObject(%main) && %main.placedCount() >= 2;
	%racers = 0;
	%listed = IDRRacers::list();
	for (%i = 0; %i < %listed; %i++)
	{
		%body = $IDR::Racer::Body[%i];
		if (%hasRoad)
			IDRRacers::measure(%body);
		if (%body.idrArclen $= "")
			continue;
		%racer[%racers] = %body;
		%client[%racers] = $IDR::Racer::Client[%i];
		%racers++;
	}

	for (%i = 0; %i < %racers; %i++)
	{
		%place = 1;
		for (%j = 0; %j < %racers; %j++)
		{
			if (%racer[%j].idrArclen > %racer[%i].idrArclen)
				%place++;
		}
		%racer[%i].idrPlace = %place;
		if (isObject(%client[%i]))
			%client[%i].idrPlace = %place;
	}
	$IDR::Placement::Count = %racers;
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
$IDR::Placement::Count = 0;
$IDR::Placement::Schedule = schedule($IDR::Placement::PollMS, 0, "IDRPlacement_tick");
