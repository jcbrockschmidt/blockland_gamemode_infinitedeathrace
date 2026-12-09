//-----------------------------------------------------------------------------
// IDRRacers: the racers. Players and bots race with the same rules.
//
// A racer is a living body on the track:
//   - the player body of a member of the gamemode minigame (IDRMinigame::isMember)
//     that is not in the spawn room, or
//   - a bot driver (scripts/gameplay/bots.cs), in its jeep or on foot.
// Gunners and walkers are not racers.
//
// Racers advance the track (scripts/progress/checkpoints.cs), have a placement
// (placement.cs), are targets of the gunners (gunners.cs), and new spawns keep
// away from them (vehicle_spawn.cs).
//
// The number of racers (count) is not the number of racers on the track now. It
// is the number of players in the minigame (also the players in the spawn room)
// plus the number of bots that the code keeps (IDRBots::targetCount). Thus, it
// does not go down for a moment when a racer dies. The trail length of the road
// depends on it (trailBehind).
//
// list() writes the racers to $IDR::Racer::Body[0 .. Count - 1], and their client
// to $IDR::Racer::Client[i] ("" for a bot). The caller must not keep the list
// over a schedule.
//-----------------------------------------------------------------------------

// Returns true if the body %body of %client (0 for a bot) is a racer now. A
// player who waits to go on the track (start_wait.cs) is not a racer yet.
function IDRRacers::isRacer(%body, %client)
{
	if (!isObject(%body) || %body.getState() $= "Dead")
		return false;
	if (%body.idrBotRacer)
		return true;
	return isObject(%client) && !%client.isAIControlled() && IDRMinigame::isMember(%client)
		&& %client.player == %body && !%body.inSpawnRoom && !%client.idrWaiting;
}

// Returns true if %client has a player body that races now.
function IDRRacers::isPlayerRacer(%client)
{
	return IDRRacers::isRacer(%client.player, %client);
}

// Writes the racers of now to $IDR::Racer::*. Returns their number.
function IDRRacers::list()
{
	%n = 0;
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%client = ClientGroup.getObject(%i);
		if (!IDRRacers::isPlayerRacer(%client))
			continue;
		$IDR::Racer::Body[%n] = %client.player;
		$IDR::Racer::Client[%n] = %client;
		%n++;
	}
	if (isObject($IDR::BotSet))
	{
		%count = $IDR::BotSet.getCount();
		for (%i = 0; %i < %count; %i++)
		{
			%bot = $IDR::BotSet.getObject(%i);
			if (!IDRRacers::isRacer(%bot, 0))
				continue;
			$IDR::Racer::Body[%n] = %bot;
			$IDR::Racer::Client[%n] = "";
			%n++;
		}
	}
	$IDR::Racer::Count = %n;
	return %n;
}

// Measures where %body is on the main road. Returns its arclen, or "" if it is not
// on the main road. It also records the arclen in %body.idrArclen. A body off the
// main road keeps its last arclen there (for its placement).
function IDRRacers::measure(%body)
{
	%pos = %body.getPosition();
	%road = IDRRoad::project(getWord(%pos, 0), getWord(%pos, 1));
	if (%road $= "none")
		return "";
	%body.idrArclen = getWord(%road, 0);
	return %body.idrArclen;
}

// Returns the name of the racer %body, for log lines.
function IDRRacers::name(%body)
{
	if (isObject(%body.client))
		return %body.client.getPlayerName();
	return "bot" SPC %body;
}

// Returns the number of players in the gamemode minigame, also the players in the
// spawn room.
function IDRRacers::playerCount()
{
	%mg = IDRMinigame();
	return isObject(%mg) ? %mg.numMembers : 0;
}

// Returns the number of racers that the race has: the players plus the bots that
// fill up to $IDR::Bot::MinRacers. See the header comment.
function IDRRacers::count()
{
	return IDRRacers::playerCount() + IDRBots::targetCount();
}

// Returns the trail length: the code deletes road that is more than this distance
// behind the leader (see config/track.cs).
function IDRRacers::trailBehind()
{
	%extra = getMax(0, IDRRacers::count() - 1);
	return getMin($IDR::TrailBehindMax, $IDR::TrailBehindBase + %extra * $IDR::TrailBehindPerRacer);
}
