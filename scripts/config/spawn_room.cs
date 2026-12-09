//-----------------------------------------------------------------------------
// Infinite Death Race config: the spawn room and the Start Racing event.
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
$IDR::SpawnRoom::File = "Add-Ons/Gamemode_Infinite_Death_Race/spawn_room.bls";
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
// Vehicle color panels (scripts/spawn_room/vehicle_color.cs)
//=============================================================================
// The centerprint after a color selection. The text has the selected color.
$IDR::VehicleColor::Message = "Vehicle Color Changed";
$IDR::VehicleColor::MessageFont = "<font:Impact:32>";
$IDR::VehicleColor::MessageSeconds = 2;

//=============================================================================
// Paint can (scripts/gameplay/paint.cs)
//=============================================================================
// The centerprint when a player in the spawn room presses the paint key. The
// color and the time are those of the standard "disabled" messages of the game.
$IDR::Paint::DisabledMessage = "\c5Painting is disabled in the spawn room";
$IDR::Paint::MessageSeconds = 2;

//=============================================================================
// Start Racing event (scripts/spawn_room/start_racing.cs)
//=============================================================================
// After a Start Racing attempt (successful or refused), more activations by the
// same player do nothing for this time.
$IDR::StartRacing::CooldownMS = 500;

//=============================================================================
// Wait for ghosting at Start Racing (scripts/spawn_room/start_wait.cs)
//=============================================================================
// After Start Racing, the player watches the track through a locked camera until
// the road bricks near the spawn point have ghosted to their client. The server
// puts these bricks into the scope of the client.
//
// The shortest wait. The camera shows for at least this time, also when the
// client already has all bricks.
$IDR::StartWait::MinMS = 3000;
// The longest wait. After this time, the player spawns also when some bricks are
// missing. If it is less than MinMS, MinMS applies.
$IDR::StartWait::TimeoutMS = 10000;
// The fail-safe. If a wait did not end after this time (for example, because an
// event cancel removed its schedule), the player spawns again in the spawn room.
// It must be much more than MinMS, TimeoutMS and $IDR::Spawn::RetryMS. While a
// player waits in the spawn queue, the queue starts this time again at each try.
$IDR::StartWait::FailSafeMS = 30000;
$IDR::StartWait::PollMS = 200;                  // time between two ghost checks
// The centerprint of a waiting player. During MinMS, it counts down the seconds
// that remain. After that, it shows LoadingText. Each style is the text before
// the message: a font tag (<font:name:size>) and a color.
$IDR::StartWait::CountdownStyle = "<font:Impact:72>\c6";
$IDR::StartWait::LoadingStyle = "<font:Arial:24>\c6";
$IDR::StartWait::LoadingText = "loading";    // the dots come after this text
// The text instead of LoadingText while no spawn position on the track is clear
// (see config/spawn.cs). The dots come after this text.
$IDR::StartWait::NoSpotText = "waiting for a clear spot on the track";
// The time between two steps of the dots (none, ".", "..", "...", none and so
// on).
// It must be more than 0.
$IDR::StartWait::DotMS = 500;
// The wait covers the road bricks within this distance of the preview point (the
// spawn point as it is at the start of the wait). The code also limits it to the
// visible distance of the environment, because the player cannot see farther.
$IDR::StartWait::GhostRadius = 500;
// The camera starts above the preview point. It moves forward above the centerline
// of the main road, and looks along the road.
$IDR::StartWait::CameraHeight = 15;             // world units above the road surface
$IDR::StartWait::CameraPitch = 30;              // degrees below the horizon
// World units per second. A jeep at full throttle makes 30 (measured
// 2026-11-28). 0 holds the camera still.
$IDR::StartWait::CameraSpeed = 15;
// The path of the camera has a node each CameraNodeSpacing world units of road.
// The code keeps CameraLeadNodes nodes ahead of the camera. It must be less than
// 20 (the most nodes of a PathCamera), with some nodes left behind the camera.
$IDR::StartWait::CameraNodeSpacing = 30;
$IDR::StartWait::CameraLeadNodes = 12;
// The path camera datablock. This one is part of Slayer.
$IDR::StartWait::CameraDatablock = "Slayer_PathCamData";
// The waiting player body is hidden and held this far above
// SpawnRoom::HeightOffset, away from the portal.
$IDR::StartWait::ParkHeight = 500;
