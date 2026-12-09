//-----------------------------------------------------------------------------
// TEMPORARY: test scaffolding only.
//
// Player progress through checkpoints drives generation (see
// scripts/progress/checkpoints.cs). The old simulated leader on a timer
// (/dstart, /dstop), a substitute for this, no longer exists. To move the track
// and not drive, teleport a player into a checkpoint.
//
// The first player spawn starts the generation of the INITIAL track segment,
// with no condition (see hooks.cs). Some engine and minigame state is not
// reliably ready before that spawn.
//
// Every command here writes a line to console.log when a player calls it. The
// line has sufficient state to debug from the log alone. This is intentional
// self-instrumentation, not only feedback for the user.
//
// Only an admin can use a debug command (here and in checkpoint_debug.cs). Each
// one calls IDRDebugAllowed() first.
//-----------------------------------------------------------------------------

// Returns true if %client is an admin. If not, tells the client and writes the
// refusal to console.log. %command is the name without the slash.
function IDRDebugAllowed(%client, %command)
{
	if (%client.isAdmin)
		return true;
	echo("Infinite Death Race: /" @ %command SPC "refused for" SPC %client.getPlayerName() SPC "(not an admin).");
	messageClient(%client, '', "\c0Only an admin can use /" @ %command @ ".");
	return false;
}

// Teleports the caller to the middle control node of the active window of the
// main chain. This excludes branches, because a player considers the main chain
// to be "the track."
function serverCmdDTele(%client)
{
	if (!IDRDebugAllowed(%client, "dtele"))
		return;

	%node = IDRPathGenerator::midControlNode();
	echo("Infinite Death Race: /dtele called by" SPC %client.name SPC "-- midControlNode=" @ %node SPC "placedCount=" @ (isObject($IDR::Road::Main) ? $IDR::Road::Main.placedCount() : "N/A"));

	if (!isObject(%node))
	{
		commandToClient(%client, 'centerPrint', "Infinite Death Race: no track generated yet.", 3);
		return;
	}

	%player = %client.player;
	if (!isObject(%player))
	{
		commandToClient(%client, 'centerPrint', "Infinite Death Race: no player body to teleport.", 3);
		return;
	}

	%z = $IDR::Grid::BaseZ + 3.0;  // small offset above the brick surface

	// If the window has a next control node, try to face toward it.
	%midIndex = mFloor($IDR::Road::Main.placedCount() / 2);
	%heading = 0.0;
	if (%midIndex + 1 < $IDR::Road::Main.placedCount())
	{
		%nextNode = $IDR::Road::Main.placedAt(%midIndex + 1);
		%heading = mAtan(%nextNode.y - %node.y, %nextNode.x - %node.x);
	}

	echo("Infinite Death Race: /dtele intended target" SPC %node.x SPC %node.y SPC %z SPC "heading=" @ %heading);
	%player.setTransform(%node.x SPC %node.y SPC %z SPC "0 0 1" SPC %heading);
	// Read the ACTUAL position after the teleport. If it differs from the
	// intended target above, setTransform or physics moved the player
	// afterward. If it agrees, the intended target itself was wrong. In that
	// case, the fault is in the road generation coordinates, not in the
	// teleport mechanism.
	echo("Infinite Death Race: /dtele actual position after teleport:" SPC %player.getTransform());
}

// TEMPORARY debug tool: only IDRPipeline::resetAndRegenerate() (see
// generation_loop.cs), with the log lines and feedback of a command. Use it
// when a fix needs a new run without a full restart of the game. This code
// intentionally does NOT change $IDR::Initialized. That flag only controls if
// the FIRST player spawn starts a reset (see hooks.cs). It is safe to call
// resetAndRegenerate at any time, any number of times.
function serverCmdDReset(%client)
{
	if (!IDRDebugAllowed(%client, "dreset"))
		return;

	echo("Infinite Death Race: /dreset called by" SPC %client.name SPC "-- bricks before=" @ (isObject($IDR::Grid::BrickSet) ? $IDR::Grid::BrickSet.getCount() : "N/A"));
	// This is the same path as a minigame reset (hooks.cs). It deletes the
	// vehicles, regenerates, and then spawns every racer again in the spawn room.
	IDRScheduledReset();
	commandToClient(%client, 'centerPrint', "Infinite Death Race: reset and regenerated fresh.", 3);
}

// TEMPORARY debug tool: puts the caller in a new vehicle on the track, at the
// usual spawn point (see scripts/gameplay/vehicle_spawn.cs), also from the
// track. If the caller has no live body, it spawns one first.
function serverCmdDSpawn(%client)
{
	if (!IDRDebugAllowed(%client, "dspawn"))
		return;

	echo("Infinite Death Race: /dspawn called by" SPC %client.name SPC "-- trackReady=" @ IDRRoad::isTrackReady() SPC "hasPlayer=" @ isObject(%client.player) SPC "resetPending=" @ $IDR::ResetPending);

	if (!IDRRoad::isTrackReady())
	{
		commandToClient(%client, 'centerPrint', "Infinite Death Race: no track generated yet.", 3);
		return;
	}

	if (!IDRMinigame::isMember(%client))
	{
		commandToClient(%client, 'centerPrint', "Infinite Death Race: join the minigame to get a vehicle.", 3);
		return;
	}

	if (!isObject(%client.player) || %client.player.getState() $= "Dead")
		%client.spawnPlayer();
	%vehicle = IDRVehicleSpawn::spawnClient(%client);

	if (!isObject(%vehicle))
		commandToClient(%client, 'centerPrint', "Infinite Death Race: vehicle spawn failed -- see console.", 3);
}

// TEMPORARY debug tool: deletes each stray brick from earlier isolated test
// scripts, if it is not part of the tracked real track ($IDR::Grid::BrickSet).
// Those scripts are ztest.cs, and runs of geomtest.cs from before that file
// deleted its own bricks. Stray test bricks can be outside mainBrickGroup,
// where /clearallbricks cannot reach them. Thus, this command searches the
// known area of the test scripts by position, and does not depend on a tracking
// group. It is safe to run at any time. It never changes the real track.
function serverCmdDClearTest(%client)
{
	if (!IDRDebugAllowed(%client, "dcleartest"))
		return;

	%center = "330 375 50";
	%halfSize = "250 300 400";  // large: includes the ztest area (~200-320,200) and the geomtest area (~340-460,340-460), with a margin
	initContainerBoxSearch(%center, %halfSize, $TypeMasks::FxBrickAlwaysObjectType);

	%found = 0;
	%deleted = 0;
	while (isObject(%brick = containerSearchNext()))
	{
		%found++;
		if (isObject($IDR::Grid::BrickSet) && $IDR::Grid::BrickSet.isMember(%brick))
			continue;  // a real track brick: never change it
		%brick.delete();
		%deleted++;
	}

	echo("Infinite Death Race: /dcleartest called by" SPC %client.name SPC "-- found=" @ %found SPC "deleted=" @ %deleted);
	commandToClient(%client, 'centerPrint', "Infinite Death Race: cleared" SPC %deleted SPC "stray test brick(s).", 3);
}

// TEMPORARY debug tool: writes one line for each bot (see
// scripts/gameplay/bots.cs) to console.log: position, speed, segment, road
// position, placement, target and wait state.
function serverCmdDBots(%client)
{
	if (!IDRDebugAllowed(%client, "dbots"))
		return;

	%count = isObject($IDR::BotSet) ? $IDR::BotSet.getCount() : 0;
	echo("Infinite Death Race: /dbots called by" SPC %client.name SPC "-- alive=" @ %count SPC "target=" @ IDRBots::targetCount() SPC "spawned=" @ $IDR::Bot::SpawnCount SPC "spawnFails=" @ $IDR::Bot::SpawnFailCount SPC "removed=" @ $IDR::Bot::RemoveCount SPC "leaderArclen=" @ IDRPipeline::leaderArclen() SPC "trail=" @ IDRRacers::trailBehind());
	for (%i = 0; %i < %count; %i++)
	{
		%bot = $IDR::BotSet.getObject(%i);
		%vehicle = %bot.idrVehicle;
		if (isObject(%vehicle))
			%speed = vectorLen(%vehicle.getVelocity());
		else
			%speed = vectorLen(%bot.getVelocity());
		%arclen = $IDR::Road::Main.placedAtIndex(%bot.idrSeg).arclen;
		echo("  bot" SPC %bot SPC "pos=" @ %bot.getPosition() SPC "speed=" @ %speed SPC "seg=" @ %bot.idrSeg SPC "segEndArclen=" @ %arclen SPC "arclen=" @ %bot.idrArclen SPC "place=" @ %bot.idrPlace SPC "target=" @ %bot.idrTargetX SPC %bot.idrTargetY SPC "waiting=" @ %bot.idrWaiting SPC "vehicle=" @ %vehicle);
	}
	commandToClient(%client, 'centerPrint', "Infinite Death Race:" SPC %count SPC "bot(s) -- see console.", 3);
}
