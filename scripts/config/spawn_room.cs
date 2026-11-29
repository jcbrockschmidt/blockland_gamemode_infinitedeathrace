//-----------------------------------------------------------------------------
// Infinite Deathrace config: the spawn room and the Start Racing event.
//
// main.cs loads this file. The file, height and brick values apply at the next
// /reloadSpawn.
//-----------------------------------------------------------------------------

//=============================================================================
// Spawn room (scripts/spawn_room/spawn_room.cs)
//=============================================================================
// The save file of the spawn room. It needs at least one spawn brick, and one
// brick with the event onPlayerTouch -> Client -> StartRacing (the portal). It
// must contain no empty lines.
$IDR::SpawnRoom::File = "Add-Ons/Gamemode_InfiniteDeathrace/spawn_room.bls";
// The server adds this to the height of every brick in the file. It must be a
// multiple of 0.2 (the height of a plate). It must be much more than the visible
// distance of the environment, so that no player on the track sees the room.
$IDR::SpawnRoom::HeightOffset = 2000;
// A player from the spawn room who drops more than this below HeightOffset dies.
// It must be less than HeightOffset. All bricks of the room are at or above
// HeightOffset, so a change of the room needs no change of this value.
$IDR::SpawnRoom::KillDepth = 500;
$IDR::SpawnRoom::CheckMS = 500;                 // time between two height checks
// The time between the end of a load and the new spawn of the room players.
// Slayer adds a loaded spawn brick to its spawn list 15 ms after the brick
// loads. A player who spawns before that is on the ground, not in the room.
$IDR::SpawnRoom::RespawnDelayMS = 100;

//=============================================================================
// Start Racing event (scripts/spawn_room/start_racing.cs)
//=============================================================================
// After a Start Racing attempt (successful or refused), more activations by the
// same player do nothing for this time.
$IDR::StartRacing::CooldownMS = 500;
