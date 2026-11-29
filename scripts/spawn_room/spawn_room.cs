//-----------------------------------------------------------------------------
// IDRSpawnRoom: the room where players spawn, high above the track.
//
// The room comes from a save file ($IDR::SpawnRoom::File). The base game loader
// (serverDirectSaveFileLoad) adds the global $LoadOffset to the position of
// every brick. This file sets that offset to put the room at
// $IDR::SpawnRoom::HeightOffset. The loader keeps the events and the items of
// the bricks.
//
// The bricks are public (BrickGroup_888888), the same owner as the road bricks.
// They are also in $IDR::SpawnRoom::BrickSet, so that /reloadSpawn can delete
// them. A track reset deletes only the road bricks ($IDR::Grid::BrickSet), and
// a minigame reset deletes no bricks. Thus, both keep the room.
//
// The server loads the room one time, when the game mode starts. Admins can
// load it again with /reloadSpawn.
//
// %player.inSpawnRoom is 1 from a spawn until Start Racing. Players spawn with
// the player type of the minigame (invincible, see slayer.mgame.csv). Water
// cannot kill them, so a player who falls out of the room dies at a set height
// (killStrays).
//-----------------------------------------------------------------------------

// Globals and global schedules stay after a server stop and start in the same
// game process, and this file runs again at every server start.
cancel($IDR::SpawnRoom::LoadSchedule);
cancel($IDR::SpawnRoom::CheckSchedule);
cancel($IDR::SpawnRoom::RespawnSchedule);
$IDR::SpawnRoom::LoadSchedule = 0;
$IDR::SpawnRoom::CheckSchedule = 0;
$IDR::SpawnRoom::RespawnSchedule = 0;
$IDR::SpawnRoom::Loading = false;
$IDR::SpawnRoom::Requester = 0;

// Makes the brick set and starts the height check. It is safe to call again.
function IDRSpawnRoom::init()
{
	if (!isObject($IDR::SpawnRoom::BrickSet))
		$IDR::SpawnRoom::BrickSet = new SimSet();
	cancel($IDR::SpawnRoom::CheckSchedule);
	$IDR::SpawnRoom::CheckSchedule = schedule($IDR::SpawnRoom::CheckMS, 0, "IDRSpawnRoomCheck");
}

function IDRSpawnRoom::brickCount()
{
	if (!isObject($IDR::SpawnRoom::BrickSet))
		return 0;
	return $IDR::SpawnRoom::BrickSet.getCount();
}

//-----------------------------------------------------------------------------
// Load and reload
//-----------------------------------------------------------------------------

// Returns "" if a load can start now, else the reason.
function IDRSpawnRoom::loadRefusal()
{
	if ($IDR::SpawnRoom::Loading)
		return "The spawn room is loading now.";
	// The loader of the base game uses globals, so only one load can run. Do not
	// test $LoadingBricks_Client: the load of the empty save.bls of this game
	// mode stops early and leaves that global set.
	if (!$missionRunning || !isObject(BrickGroup_888888))
		return "The mission is not ready.";
	if (isEventPending($LoadSaveFile_Tick_Schedule) || isObject($LoadBrick_FileObj))
		return "Another brick load is in progress.";
	if (!isFile($IDR::SpawnRoom::File))
		return "The spawn room file does not exist:" SPC $IDR::SpawnRoom::File;
	return "";
}

// Starts the load. The loader plants one brick each tick, and onLoaded() runs
// after the last one. Call only when loadRefusal() returns "".
function IDRSpawnRoom::load()
{
	// What an earlier load that stopped early left behind.
	$LoadingBricks_Client = "";
	if (isObject($Server_LoadFileObj))
		$Server_LoadFileObj.delete();

	$IDR::SpawnRoom::Loading = true;
	%oldOffset = $LoadOffset;
	$LoadOffset = "0 0" SPC $IDR::SpawnRoom::HeightOffset;
	// Color method 3: the nearest color of the server colorset. Ownership 2:
	// public bricks. 1: no chat messages. The loader reads $LoadOffset only
	// during this call.
	serverDirectSaveFileLoad($IDR::SpawnRoom::File, 3, "", 2, 1);
	$LoadOffset = %oldOffset;
}

// The first load, when the game mode starts. It waits until the loader is free.
// A plain name (no namespace), so that schedule() can call it.
function IDRSpawnRoomFirstLoad()
{
	cancel($IDR::SpawnRoom::LoadSchedule);
	$IDR::SpawnRoom::LoadSchedule = 0;
	if ($IDR::SpawnRoom::Loading || IDRSpawnRoom::brickCount() > 0)
		return;

	%reason = IDRSpawnRoom::loadRefusal();
	if (%reason $= "")
	{
		IDRSpawnRoom::load();
		return;
	}
	if (!isFile($IDR::SpawnRoom::File))
	{
		error("Infinite Deathrace:" SPC %reason);
		return;
	}
	echo("Infinite Deathrace: spawn room load waits:" SPC %reason);
	$IDR::SpawnRoom::LoadSchedule = schedule(500, 0, "IDRSpawnRoomFirstLoad");
}

// Deletes the spawn room bricks that still exist. Returns their number.
function IDRSpawnRoom::clear()
{
	%count = IDRSpawnRoom::brickCount();
	// Backward: the newest brick goes first, so supports go after the bricks on
	// them.
	for (%i = %count - 1; %i >= 0; %i--)
		$IDR::SpawnRoom::BrickSet.getObject(%i).delete();
	return %count;
}

function IDRSpawnRoom::record(%brick)
{
	if (isObject(%brick))
		$IDR::SpawnRoom::BrickSet.add(%brick);
}

// Runs after the loader finished. %total and %failed are brick counts of the
// loader.
function IDRSpawnRoom::onLoaded(%total, %failed)
{
	%count = IDRSpawnRoom::brickCount();
	%spawns = 0;
	for (%i = 0; %i < %count; %i++)
	{
		if ($IDR::SpawnRoom::BrickSet.getObject(%i).getDataBlock().getName() $= "brickSpawnPointData")
			%spawns++;
	}
	%msg = "Spawn room loaded:" SPC %count SPC "of" SPC (%total + 0) SPC "bricks," SPC %spawns SPC "spawn brick(s), height offset" SPC $IDR::SpawnRoom::HeightOffset @ ".";
	echo("Infinite Deathrace:" SPC %msg SPC "failed=" @ (%failed + 0));
	if (%spawns == 0)
		error("Infinite Deathrace: the spawn room has no spawn brick. Players cannot spawn in it.");
	echo("Infinite Deathrace: the spawn room has" SPC IDRShop::registerAll() SPC "shop item(s).");

	if (isObject($IDR::SpawnRoom::Requester))
		messageClient($IDR::SpawnRoom::Requester, '', "\c6" @ %msg);
	$IDR::SpawnRoom::Requester = 0;

	// A player who spawned while there was no room is not on a spawn brick.
	// Spawn each player of the room again, after Slayer knows the spawn bricks.
	cancel($IDR::SpawnRoom::RespawnSchedule);
	$IDR::SpawnRoom::RespawnSchedule = schedule($IDR::SpawnRoom::RespawnDelayMS, 0, "IDRSpawnRoomRespawn");
}

// A plain name (no namespace), so that schedule() can call it.
function IDRSpawnRoomRespawn()
{
	IDRSpawnRoom::respawnMembers(true);
}

//-----------------------------------------------------------------------------
// Players
//-----------------------------------------------------------------------------

// The game mode calls this at every player spawn (hooks.cs).
function IDRSpawnRoom::onPlayerSpawn(%client)
{
	if (isObject(%client.player))
		%client.player.inSpawnRoom = 1;
	// A normal spawn in the room gives back the loadout of the last Start Racing (4.4).
	IDRLoadout::apply(%client);
}

// Spawns living members again: those in the spawn room (%inRoom true), or those
// on the track (%inRoom false).
function IDRSpawnRoom::respawnMembers(%inRoom)
{
	%mg = IDRMinigame();
	if (!isObject(%mg))
		return;
	for (%i = 0; %i < %mg.numMembers; %i++)
	{
		%client = %mg.member[%i];
		if (!isObject(%client) || !isObject(%client.player) || %client.player.getState() $= "Dead")
			continue;
		if ((%client.player.inSpawnRoom == 1) != %inRoom)
			continue;
		%client.spawnPlayer();
	}
}

// Kills each player from the spawn room who is far below it.
function IDRSpawnRoom::killStrays()
{
	%mg = IDRMinigame();
	if (!isObject(%mg))
		return;
	%minZ = $IDR::SpawnRoom::HeightOffset - $IDR::SpawnRoom::KillDepth;
	for (%i = 0; %i < %mg.numMembers; %i++)
	{
		%client = %mg.member[%i];
		if (!isObject(%client))
			continue;
		%player = %client.player;
		if (!isObject(%player) || !%player.inSpawnRoom || %player.getState() $= "Dead")
			continue;
		if (getWord(%player.getPosition(), 2) >= %minZ)
			continue;
		echo("Infinite Deathrace:" SPC %client.getPlayerName() SPC "left the spawn room, at" SPC %player.getPosition() @ " -- killing the player.");
		// The player type of the room is invincible. Change it first.
		%player.changeDataBlock($IDR::Spawn::PlayerDatablock);
		IDRHazards::killPlayer(%player);
	}
}

// A plain name (no namespace), so that schedule() can call it.
function IDRSpawnRoomCheck()
{
	cancel($IDR::SpawnRoom::CheckSchedule);
	IDRSpawnRoom::killStrays();
	$IDR::SpawnRoom::CheckSchedule = schedule($IDR::SpawnRoom::CheckMS, 0, "IDRSpawnRoomCheck");
}

//-----------------------------------------------------------------------------
// Admin command
//-----------------------------------------------------------------------------

// /reloadSpawn: deletes the spawn room and loads its file again.
function serverCmdReloadSpawn(%client)
{
	if (!%client.isAdmin)
	{
		echo("Infinite Deathrace: /reloadSpawn refused for" SPC %client.getPlayerName() SPC "(not an admin).");
		messageClient(%client, '', "\c0Only an admin can use /reloadSpawn.");
		return;
	}

	%reason = IDRSpawnRoom::loadRefusal();
	if (%reason !$= "")
	{
		echo("Infinite Deathrace: /reloadSpawn by" SPC %client.getPlayerName() SPC "refused:" SPC %reason);
		messageClient(%client, '', "\c0" @ %reason);
		return;
	}

	%deleted = IDRSpawnRoom::clear();
	echo("Infinite Deathrace: /reloadSpawn by" SPC %client.getPlayerName() SPC "-- deleted" SPC %deleted SPC "brick(s), loading" SPC $IDR::SpawnRoom::File);
	$IDR::SpawnRoom::Requester = %client;
	IDRSpawnRoom::load();
}

//-----------------------------------------------------------------------------
// Loader hooks: record the bricks of a spawn room load
//-----------------------------------------------------------------------------

package IDRSpawnRoom
{
	// Reads one line of the save file. $LastLoadedBrick is the brick of the
	// latest brick line, or 0 if the loader could not plant it.
	function ServerLoadSaveFile_Tick()
	{
		Parent::ServerLoadSaveFile_Tick();
		if (!$IDR::SpawnRoom::Loading)
			return;
		IDRSpawnRoom::record($LastLoadedBrick);
		// At an empty line, the base game stops and does not end the load.
		if (!isEventPending($LoadSaveFile_Tick_Schedule))
			ServerLoadSaveFile_End();
	}

	function ServerLoadSaveFile_End()
	{
		if (!$IDR::SpawnRoom::Loading)
		{
			Parent::ServerLoadSaveFile_End();
			return;
		}
		IDRSpawnRoom::record($LastLoadedBrick);
		// The parent deletes the $Load_* globals.
		%total = $Load_brickCount;
		%failed = $Load_failureCount;
		Parent::ServerLoadSaveFile_End();
		$IDR::SpawnRoom::Loading = false;
		IDRSpawnRoom::onLoaded(%total, %failed);
	}
};
activatePackage(IDRSpawnRoom);
