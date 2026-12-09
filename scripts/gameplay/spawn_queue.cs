//-----------------------------------------------------------------------------
// IDRSpawnQueue: the queue of racer spawns (players and bots).
//
// The queue makes at most one spawn each $IDR::Spawn::IntervalMS, for players and
// bots together. The order:
//   1. Players, in the order in which they entered the queue (oldest first). A
//      player enters the queue when the wait for ghosting of start_wait.cs ends.
//   2. Bots, only when no player is in the queue. A bot has no place in the queue
//      before its turn: when the queue is free to spawn a bot and
//      IDRBots::needsSpawn() is true, the queue calls IDRBots::spawn().
// Thus, a player always goes before a bot, and a player goes before each player
// who entered later.
//
// If the first player has no free spawn point (IDRVehicleSpawn::findSpawnPoint),
// nothing else spawns: the next try is after $IDR::Spawn::RetryMS. A bot that has
// no free point also waits for RetryMS.
//
// serve() does the work. The queue calls it from its own schedule while players
// wait, from enqueue(), and from IDRBots::update (each $IDR::Bot::ThinkMS). It
// does nothing before NextTime, the time of the next permitted spawn.
//
// The queue of players is $IDR::SpawnQueue::Client[0 .. Count - 1], oldest first.
// $IDR::SpawnQueue::Blocked is true while the last try of the first player found
// no free point.
//-----------------------------------------------------------------------------

// Globals and global schedules stay after a server stop and start in the same
// game process, and this file runs again at every server start.
cancel($IDR::SpawnQueue::Schedule);
$IDR::SpawnQueue::Schedule = 0;
$IDR::SpawnQueue::Count = 0;
$IDR::SpawnQueue::Blocked = false;
$IDR::SpawnQueue::NextTime = 0;

// Adds %client to the end of the queue, and tries to serve it.
function IDRSpawnQueue::enqueue(%client)
{
	%client.idrQueued = true;
	%client.idrQueueTime = getSimTime();
	$IDR::SpawnQueue::Client[$IDR::SpawnQueue::Count + 0] = %client;
	$IDR::SpawnQueue::Count++;
	IDRSpawnQueue::serve();
	if (%client.idrQueued)
		echo("Infinite Death Race:" SPC %client.getPlayerName() SPC "waits in the spawn queue. Players in the queue:" SPC $IDR::SpawnQueue::Count);
}

// Removes %client from the queue. It is safe if they are not in it.
function IDRSpawnQueue::dequeue(%client)
{
	%client.idrQueued = false;
	%kept = 0;
	for (%i = 0; %i < $IDR::SpawnQueue::Count; %i++)
	{
		%other = $IDR::SpawnQueue::Client[%i];
		if (%other == %client || !isObject(%other))
			continue;
		$IDR::SpawnQueue::Client[%kept] = %other;
		%kept++;
	}
	$IDR::SpawnQueue::Count = %kept;
}

// Delays the next spawn: it is permitted %ms from now.
function IDRSpawnQueue::delay(%ms)
{
	$IDR::SpawnQueue::NextTime = getSimTime() + %ms;
}

// Makes one spawn if the time permits it and a point is free. See the header
// comment for the order.
function IDRSpawnQueue::serve()
{
	cancel($IDR::SpawnQueue::Schedule);
	$IDR::SpawnQueue::Schedule = 0;

	if (getSimTime() >= $IDR::SpawnQueue::NextTime)
	{
		// Remove the players that cannot spawn. Then the first one is valid.
		while ($IDR::SpawnQueue::Count > 0)
		{
			%client = $IDR::SpawnQueue::Client[0];
			if (!isObject(%client) || !%client.idrQueued)
				IDRSpawnQueue::dequeue(%client);
			else if (!IDRStartWait::canContinue(%client))
				IDRStartWait::cancel(%client);
			else
				break;
		}

		if ($IDR::SpawnQueue::Count > 0)
		{
			%client = $IDR::SpawnQueue::Client[0];
			%point = IDRVehicleSpawn::findSpawnPoint(%client, "full");
			$IDR::SpawnQueue::Blocked = %point $= "";
			if ($IDR::SpawnQueue::Blocked)
				IDRSpawnQueue::delay($IDR::Spawn::RetryMS);
			else
			{
				echo("Infinite Death Race:" SPC %client.getPlayerName() SPC "leaves the spawn queue after" SPC (getSimTime() - %client.idrQueueTime) SPC "ms");
				IDRSpawnQueue::delay($IDR::Spawn::IntervalMS);
				IDRStartWait::finish(%client, %point);
			}
		}
		else
		{
			$IDR::SpawnQueue::Blocked = false;
			if (IDRBots::needsSpawn())
			{
				if (isObject(IDRBots::spawn()))
					IDRSpawnQueue::delay($IDR::Spawn::IntervalMS);
				else
					IDRSpawnQueue::delay($IDR::Spawn::RetryMS);
			}
		}
	}

	if ($IDR::SpawnQueue::Count == 0)
		return;
	// A wait in the queue can be longer than the fail-safe time.
	for (%i = 0; %i < $IDR::SpawnQueue::Count; %i++)
		IDRStartWait::armFailSafe($IDR::SpawnQueue::Client[%i]);
	// No quota object, as for the fail-safe (see IDRStartWait::armFailSafe).
	%oldQuota = IDRQuota::suspend();
	%delay = getMax(1, $IDR::SpawnQueue::NextTime - getSimTime());
	$IDR::SpawnQueue::Schedule = schedule(%delay, 0, "IDRSpawnQueueTick");
	IDRQuota::restore(%oldQuota);
}

// A plain name (no namespace), so that schedule() can call it.
function IDRSpawnQueueTick()
{
	IDRSpawnQueue::serve();
}
