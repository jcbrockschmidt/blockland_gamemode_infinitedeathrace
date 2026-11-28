//-----------------------------------------------------------------------------
// TEMPORARY -- Stage 2 test scaffolding only.
//
// Real generation should be driven by actual player progress (checkpoints,
// per rough-plan.txt's CONCERNS section) -- that's Stage 3. Until then, this
// file simulates a "leader" position that advances on a timer so the track
// can be watched streaming in/out without a real player. Everything here
// should be deleted/replaced once Stage 3 exists.
//
// The INITIAL track segment is generated unconditionally, triggered by the
// first player spawning (see hooks.cs -- some engine/minigame state isn't
// reliably ready any earlier than that) -- /dstart and /dstop only ever gate
// the repeating simulated-leader tick, never that first generation.
//
// Every command here echoes to console.log when called, with enough state
// to debug from the log alone -- this is deliberate self-instrumentation
// while Stage 2 is still being brought up end to end (2026-09-16), not just
// user-facing feedback.
//-----------------------------------------------------------------------------

// Globals and global schedule()s survive a server stop/start in the same
// game process, so a loop left running by /dstart must be cancelled here
// (this file runs again on every server start).
cancel($IDR::Debug::TickSchedule);
$IDR::Debug::LeaderArclen = 0.0;
$IDR::Debug::TickSchedule = 0;

function serverCmdDStart(%client)
{
	echo("Infinite Deathrace: /dstart called by" SPC %client.name SPC "-- Main exists:" SPC isObject($IDR::Road::Main) SPC "bricks=" @ (isObject($IDR::Grid::BrickSet) ? $IDR::Grid::BrickSet.getCount() : "N/A"));

	if (!isObject($IDR::Road::Main))
	{
		commandToClient(%client, 'centerPrint', "Infinite Deathrace: generation hasn't initialized yet (still loading?). Try again in a moment.", 4);
		return;
	}

	// Always cancel any prior pending schedule first -- calling /dstart
	// twice must never create a second, overlapping loop.
	cancel($IDR::Debug::TickSchedule);
	$IDR::Debug::TickSchedule = schedule($IDR::Debug::TickIntervalMS, 0, "IDRDebugTick");
	commandToClient(%client, 'centerPrint', "Infinite Deathrace: continuous generation started.", 3);
}

function serverCmdDStop(%client)
{
	echo("Infinite Deathrace: /dstop called by" SPC %client.name SPC "-- bricks=" @ (isObject($IDR::Grid::BrickSet) ? $IDR::Grid::BrickSet.getCount() : "N/A") SPC "leaderArclen=" @ $IDR::Debug::LeaderArclen);

	cancel($IDR::Debug::TickSchedule);
	$IDR::Debug::TickSchedule = 0;
	commandToClient(%client, 'centerPrint', "Infinite Deathrace: continuous generation stopped.", 3);
}

// Plain (non-namespaced) function name -- schedule("IDRDebug::tick") was
// confirmed NOT to fire repeatedly (the exact same dynamically-dispatched-
// name bug found earlier with IDRPipeline::init and chain.cs's allocId/hook
// calls; see the memory notes on this). Renamed from IDRDebug::tick to a
// flat name specifically so schedule() can find it reliably.
function IDRDebugTick()
{
	// Self-cancelling idiom -- cancel before doing work and again before
	// rescheduling, so a stray double-fire can never occur.
	cancel($IDR::Debug::TickSchedule);

	// The road is gone (server stopped, or mid-reset): stop the loop
	// instead of ticking deleted objects every 100 ms.
	if (!isObject($IDR::Road::Main))
	{
		echo("Infinite Deathrace: IDRDebugTick -- no road, stopping the /dstart loop.");
		$IDR::Debug::TickSchedule = 0;
		return;
	}

	$IDR::Debug::LeaderArclen +=$IDR::Debug::LeaderSpeed * ($IDR::Debug::TickIntervalMS / 1000.0);
	IDRPipeline::tick($IDR::Debug::LeaderArclen);  // IDRPipeline::tick() itself echoes a per-tick summary -- see generation_loop.cs

	$IDR::Debug::TickSchedule = schedule($IDR::Debug::TickIntervalMS, 0, "IDRDebugTick");
}

// Teleports the caller to the mid-most control node of the main chain's
// currently active window -- branches are excluded, since the main chain is
// what a player would consider "the track."
function serverCmdDTele(%client)
{
	%node = IDRPathGenerator::midControlNode();
	echo("Infinite Deathrace: /dtele called by" SPC %client.name SPC "-- midControlNode=" @ %node SPC "placedCount=" @ (isObject($IDR::Road::Main) ? $IDR::Road::Main.placedCount() : "N/A"));

	if (!isObject(%node))
	{
		commandToClient(%client, 'centerPrint', "Infinite Deathrace: no track generated yet.", 3);
		return;
	}

	%player = %client.player;
	if (!isObject(%player))
	{
		commandToClient(%client, 'centerPrint', "Infinite Deathrace: no player body to teleport.", 3);
		return;
	}

	%z = $IDR::Grid::BaseZ + 3.0;  // small offset above the brick surface

	// Best-effort facing: point toward the next control node in the window,
	// if one exists.
	%midIndex = mFloor($IDR::Road::Main.placedCount() / 2);
	%heading = 0.0;
	if (%midIndex + 1 < $IDR::Road::Main.placedCount())
	{
		%nextNode = $IDR::Road::Main.placedAt(%midIndex + 1);
		%heading = mAtan(%nextNode.y - %node.y, %nextNode.x - %node.x);
	}

	echo("Infinite Deathrace: /dtele intended target" SPC %node.x SPC %node.y SPC %z SPC "heading=" @ %heading);
	%player.setTransform(%node.x SPC %node.y SPC %z SPC "0 0 1" SPC %heading);
	// Read back the ACTUAL resulting position -- if this differs from the
	// intended target above, setTransform/physics moved the player after
	// the fact; if it matches, the intended target itself was wrong (points
	// at the road-generation coordinates, not the teleport mechanism).
	echo("Infinite Deathrace: /dtele actual position after teleport:" SPC %player.getTransform());
}

// TEMPORARY debug utility -- just IDRPipeline::resetAndRegenerate() (see
// generation_loop.cs) with command-style logging/feedback. Reusable any
// time a fix needs a fresh run without a full relaunch. Note $IDR::
// Initialized is deliberately NOT touched here -- it only guards whether
// the FIRST player spawn triggers a reset (see hooks.cs); resetAndRegenerate
// itself is safe to call unconditionally any number of times.
function serverCmdDReset(%client)
{
	echo("Infinite Deathrace: /dreset called by" SPC %client.name SPC "-- bricks before=" @ (isObject($IDR::Grid::BrickSet) ? $IDR::Grid::BrickSet.getCount() : "N/A"));
	// Same path as a minigame reset (hooks.cs): delete the vehicles,
	// regenerate, then put every member back on the new road in a vehicle.
	IDRScheduledReset();
	commandToClient(%client, 'centerPrint', "Infinite Deathrace: reset and regenerated fresh.", 3);
}

// TEMPORARY debug utility -- (re)spawns the caller in a new vehicle on the
// track, at the normal spawn point (see scripts/gameplay/vehicle_spawn.cs).
// With no living body, it spawns one; the GameConnection::spawnPlayer hook
// (hooks.cs) then puts it in a vehicle.
function serverCmdDSpawn(%client)
{
	echo("Infinite Deathrace: /dspawn called by" SPC %client.name SPC "-- trackReady=" @ IDRVehicleSpawn::isTrackReady() SPC "hasPlayer=" @ isObject(%client.player) SPC "resetPending=" @ $IDR::ResetPending);

	if (!IDRVehicleSpawn::isTrackReady())
	{
		commandToClient(%client, 'centerPrint', "Infinite Deathrace: no track generated yet.", 3);
		return;
	}

	if (!IDRVehicleSpawn::isMember(%client))
	{
		commandToClient(%client, 'centerPrint', "Infinite Deathrace: join the minigame to get a vehicle.", 3);
		return;
	}

	if (isObject(%client.player) && %client.player.getState() !$= "Dead")
		%vehicle = IDRVehicleSpawn::spawnClient(%client);
	else
	{
		%client.spawnPlayer();
		%vehicle = %client.idrVehicle;
	}

	if (!isObject(%vehicle))
		commandToClient(%client, 'centerPrint', "Infinite Deathrace: vehicle spawn failed -- see console.", 3);
}

// TEMPORARY debug utility -- deletes any stray brick left over from earlier
// isolated test scripts (ztest.cs, older geomtest.cs runs before it was
// made self-cleaning) that isn't part of the tracked real track
// ($IDR::Grid::BrickSet). Stray test bricks can be outside mainBrickGroup,
// where /clearallbricks doesn't reach them -- this does a spatial search
// over the known test-script area instead of relying on any tracking
// group. Safe to run any time; never touches the real track.
function serverCmdDClearTest(%client)
{
	%center = "330 375 50";
	%halfSize = "250 300 400";  // generous -- covers both the ztest (~200-320,200) and geomtest (~340-460,340-460) areas with margin
	initContainerBoxSearch(%center, %halfSize, $TypeMasks::FxBrickAlwaysObjectType);

	%found = 0;
	%deleted = 0;
	while (isObject(%brick = containerSearchNext()))
	{
		%found++;
		if (isObject($IDR::Grid::BrickSet) && $IDR::Grid::BrickSet.isMember(%brick))
			continue;  // real track brick -- never touch
		%brick.delete();
		%deleted++;
	}

	echo("Infinite Deathrace: /dcleartest called by" SPC %client.name SPC "-- found=" @ %found SPC "deleted=" @ %deleted);
	commandToClient(%client, 'centerPrint', "Infinite Deathrace: cleared" SPC %deleted SPC "stray test brick(s).", 3);
}
