//-----------------------------------------------------------------------------
// IDRSegments: points for track progress.
//
// A player gets "Track Progress Reward" points for each "Segments Per Track
// Reward" new track segments. A segment is one checkpoint section (see
// scripts/progress/checkpoints.cs).
// State on the client:
//   idrSegBest      the highest section id that the player reached
//   idrSegProgress  new segments since the last reward
//   idrSegSync      true after a teleport: the next section only sets the
//                   start position, and gives nothing
//
// Only sections past idrSegBest count, so a respawn behind it gives nothing
// until the player passes it again. A respawn can also put a slow player ahead
// of idrSegBest. The sync prevents points for that distance. Segments that a
// player skips count.
//
// A track reset starts section ids at 1 again, so it clears this state.
//-----------------------------------------------------------------------------

IDRCheckpoints::addListener("IDRSegments");

// Call this when the code moves %client to a new place on the track.
function IDRSegments::onTeleport(%client)
{
	%client.idrSegSync = true;
}

// Listener: %sectionId is the highest section that contains the player of
// %client at this poll.
function IDRSegments_onClientSection(%client, %sectionId)
{
	if (%client.idrSegSync || %client.idrSegBest $= "")
	{
		%client.idrSegBest = getMax(%client.idrSegBest + 0, %sectionId);
		%client.idrSegSync = false;
		return;
	}
	if (%sectionId <= %client.idrSegBest)
		return;

	%progress = %client.idrSegProgress + (%sectionId - %client.idrSegBest);
	%client.idrSegBest = %sectionId;

	%mg = IDRMinigame();
	%perReward = %mg.idr_segmentsPerReward;
	if (%perReward < 1)
		return;
	%rewards = mFloor(%progress / %perReward);
	%client.idrSegProgress = %progress - %rewards * %perReward;
	IDRScore::give(%client, %rewards * %mg.idr_pointsTrackReward, "track progress, section" SPC %sectionId);
}

function IDRSegments_onCleared()
{
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%client = ClientGroup.getObject(%i);
		%client.idrSegBest = "";
		%client.idrSegProgress = 0;
		%client.idrSegSync = true;
	}
}
