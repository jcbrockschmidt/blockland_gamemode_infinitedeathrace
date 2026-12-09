//-----------------------------------------------------------------------------
// IDRStartWait: after Start Racing, waits until the road near the spawn point has
// ghosted to the client, then puts the player on the track.
//
// While a player waits:
//   - A centerprint counts down the seconds of MinMS, then shows LoadingText
//     with moving dots.
//   - Their body is hidden and held high above the spawn room, away from the
//     portal. It stays the same body, so the player keeps their items. The code
//     takes the held item out of the hand, and puts it back at the end.
//   - A PathCamera moves along the centerline of the main road, forward from
//     the preview point, for the full wait (extendPath). The engine moves it
//     smoothly. Their client controls a Camera (the "viewer") in orbit mode
//     around the PathCamera, at distance 0: the view moves with the PathCamera,
//     and the player turns it freely. It starts with the angle of the road.
//   - The road bricks near the preview point that the client does not have are
//     put into its scope with %brick.scopeToClient(%client). The camera does not
//     do this: measured 2026-11-28, road bricks did not ghost to a client that
//     controlled a PathCamera, also after 10 s. With scopeToClient, 2571 bricks
//     ghosted in less than 0.3 s (local host), and they stayed after
//     clearScopeToClient.
//   - The code checks these bricks with %client.getGhostID(%brick). It returns
//     -1 until the client has the brick.
//
// Every Start Racing shows the camera for at least $IDR::StartWait::MinMS. After
// that time, the wait ends with a spawn when all those bricks have ghosted, or at
// $IDR::StartWait::TimeoutMS. MinMS has priority if it is the larger of the two.
//
// The preview point is where a spawn would be at the start of the wait. The code
// uses it only for the camera and the bricks. It selects the real spawn point at
// the end of the wait.
//
// Spawn queue: when the wait for ghosting ends, the player enters a queue, in
// the order of arrival. The first player in the queue spawns as soon as a point
// passes the spawn rules (IDRVehicleSpawn::findSpawnPoint). Often that is at
// once. While no point is free, the players in the queue stay in the wait state
// (camera, and the centerprint $IDR::StartWait::NoSpotText), and the code tries
// again each $IDR::Spawn::RetryMS.
//
// Fail-safe: if a wait does not end within $IDR::StartWait::FailSafeMS, the code
// cleans it up and spawns the player again in the spawn room. The schedule of the
// fail-safe has no quota object, so an event cancel (for example Cancel All
// Events) does not remove it.
//
// The wait is cancelled (no spawn) at: disconnect, death, a new player body
// (respawn), leaving the minigame, and a track reset. This also removes the
// player from the queue.
//
// Fields of a waiting client: idrWaiting, idrWaitBody, idrWaitHome (transform
// before the wait), idrWaitBricks (SimSet of the bricks still missing),
// idrWaitScoped (SimSet of the bricks in its scope), idrWaitCamera (the
// PathCamera), idrWaitViewer (the Camera that the client controls), idrWaitStart, idrWaitSchedule, idrWaitFailSafe, idrWaitText, idrWaitTool and
// idrWaitInvSlot (the selection before the wait), idrWaitImage[0] and [1] (the
// images in the hands before the wait), idrQueued and idrQueueTime (in the spawn
// queue). The queue is $IDR::SpawnQueue::Client[0 .. Count - 1], oldest first.
// $IDR::SpawnQueue::Blocked is true while the last try found no free point.
//-----------------------------------------------------------------------------

// Globals and global schedules stay after a server stop and start in the same
// game process, and this file runs again at every server start.
cancel($IDR::SpawnQueue::Schedule);
$IDR::SpawnQueue::Schedule = 0;
$IDR::SpawnQueue::Count = 0;
$IDR::SpawnQueue::Blocked = false;

function IDRStartWait::isWaiting(%client)
{
	return %client.idrWaiting;
}

// Starts a wait for %client. StartRacing calls this one tick after the touch.
function IDRStartWait::begin(%client)
{
	if (IDRStartWait::isWaiting(%client))
		return;
	%reason = IDRStartRacing::refusal(%client);
	if (%reason !$= "")
	{
		IDRStartRacing::refuse(%client, %reason);
		return;
	}

	// Only for the camera and the bricks. The spawn point comes later.
	%point = IDRVehicleSpawn::previewPoint(%client);
	if (%point $= "")
	{
		IDRStartRacing::refuse(%client, "There is no clear road now. Try again.");
		return;
	}

	%camera = IDRStartWait::makeCamera(%point);
	%viewer = isObject(%camera) ? IDRStartWait::makeViewer(%camera, IDRStartWait::cameraTransform(getWord(%point, 4))) : 0;
	if (!isObject(%viewer))
	{
		if (isObject(%camera))
			%camera.delete();
		IDRStartWait::spawn(%client);
		return;
	}

	// The bricks that the client does not have yet. It can be none: the camera
	// still shows for MinMS.
	%bricks = IDRStartWait::nearBricks(%point);
	%total = %bricks.getCount();
	IDRStartWait::countMissing(%client, %bricks);

	%body = %client.player;
	%client.idrWaiting = true;
	%client.idrWaitBody = %body;
	%client.idrWaitHome = %body.getTransform();
	%client.idrWaitBricks = %bricks;
	// The camera before the bricks. The client can view from it only after it
	// has the camera, and a PathCamera does not bring itself into the scope:
	// measured 2026-11-28, the view switched after 1.85 s or never.
	%camera.scopeToClient(%client);
	%client.idrWaitScoped = IDRStartWait::scope(%client, %bricks);
	%client.idrWaitCamera = %camera;
	%client.idrWaitViewer = %viewer;
	%client.idrWaitStart = getSimTime();
	%client.idrWaitText = "";
	IDRStartWait::showText(%client, 0);
	IDRStartWait::armFailSafe(%client);

	IDRStartWait::putAwayImages(%client, %body);
	%body.hideNode("ALL");
	%body.setShapeName("", 8564862);
	IDRStartWait::park(%body);
	%client.setControlObject(%viewer);

	echo("Infinite Death Race:" SPC %client.getPlayerName() SPC "waits for ghosting:" SPC %bricks.getCount() SPC "of" SPC %total SPC "road brick(s) missing, camera" SPC %camera);
	%client.idrWaitSchedule = %client.schedule($IDR::StartWait::PollMS, "idrStartWaitTick");
}

// Takes the images out of both hands, and records them for restoreImages().
function IDRStartWait::putAwayImages(%client, %body)
{
	%client.idrWaitTool = %body.currTool;
	%client.idrWaitInvSlot = %client.currInvSlot;
	// Record both first: the removal of one image can also remove the other one.
	for (%slot = 0; %slot <= 1; %slot++)
		%client.idrWaitImage[%slot] = %body.getMountedImage(%slot);
	for (%slot = 0; %slot <= 1; %slot++)
	{
		if (%client.idrWaitImage[%slot])
			%body.unmountImage(%slot);
	}
}

// Puts the recorded images back. It does nothing if the player selected something
// else during the wait.
function IDRStartWait::restoreImages(%client, %body)
{
	if (%body.currTool !$= %client.idrWaitTool || %client.currInvSlot !$= %client.idrWaitInvSlot)
		return;
	for (%slot = 0; %slot <= 1; %slot++)
	{
		%image = %client.idrWaitImage[%slot];
		// The image of slot 0 can mount the image of slot 1 by itself.
		if (!isObject(%image) || %body.getMountedImage(%slot))
			continue;
		if (%slot == 0)
			%body.updateArm(%image);
		%body.mountImage(%image, %slot, 1, %image.skinName);
	}
}

// Starts the fail-safe timer of a wait. end() stops it.
function IDRStartWait::armFailSafe(%client)
{
	cancel(%client.idrWaitFailSafe);
	// A schedule inherits the quota object of the event that started the wait, and
	// an event cancel removes all schedules of that object.
	// Measured 2026-11-28: when the portal starts the wait, the restore below does
	// not take effect, so the tick of begin() also has no quota object.
	%oldQuota = IDRQuota::suspend();
	%client.idrWaitFailSafe = %client.schedule($IDR::StartWait::FailSafeMS, "idrStartWaitFailSafe");
	IDRQuota::restore(%oldQuota);
}

// The wait did not end in time. Cleans it up and spawns the player again in the
// spawn room. GameConnection::idrStartWaitFailSafe calls this.
function IDRStartWait::failSafe(%client)
{
	if (!IDRStartWait::isWaiting(%client))
		return;
	error("Infinite Death Race:" SPC %client.getPlayerName() SPC "did not reach the track in" SPC $IDR::StartWait::FailSafeMS SPC "ms. The player spawns in the spawn room again.");
	IDRStartWait::end(%client);
	%client.idrStartRacingTime = "";
	if (isObject(%client.player) && %client.player.getState() !$= "Dead")
		%client.spawnPlayer();
}

function GameConnection::idrStartWaitFailSafe(%this)
{
	IDRStartWait::failSafe(%this);
}

// Returns a new SimSet with the road bricks that the wait checks. The caller
// deletes it.
function IDRStartWait::nearBricks(%point)
{
	%radius = $IDR::StartWait::GhostRadius;
	if (isObject(Sky) && Sky.visibleDistance > 0)
		%radius = getMin(%radius, Sky.visibleDistance);
	%center = getWords(%point, 0, 2);

	%set = new SimSet();
	%road = $IDR::Grid::BrickSet;
	%count = %road.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%brick = %road.getObject(%i);
		if (VectorDist(%brick.getPosition(), %center) <= %radius)
			%set.add(%brick);
	}
	return %set;
}

// Puts each brick of %bricks into the scope of %client, so that it ghosts.
// Returns a new SimSet with these bricks, for unscope().
function IDRStartWait::scope(%client, %bricks)
{
	%scoped = new SimSet();
	%count = %bricks.getCount();
	for (%i = 0; %i < %count; %i++)
	{
		%brick = %bricks.getObject(%i);
		%brick.scopeToClient(%client);
		%scoped.add(%brick);
	}
	return %scoped;
}

// Undoes scope() and deletes the set. The client keeps the ghosts.
function IDRStartWait::unscope(%client, %scoped)
{
	if (!isObject(%scoped))
		return;
	%count = %scoped.getCount();
	for (%i = 0; %i < %count; %i++)
		%scoped.getObject(%i).clearScopeToClient(%client);
	%scoped.delete();
}

// Removes from %bricks each brick that %client has. Returns the number of bricks
// that are still missing. A deleted brick leaves the set by itself.
function IDRStartWait::countMissing(%client, %bricks)
{
	// Backward, because remove() changes the later indices.
	for (%i = %bricks.getCount() - 1; %i >= 0; %i--)
	{
		%brick = %bricks.getObject(%i);
		if (%client.getGhostID(%brick) >= 0)
			%bricks.remove(%brick);
	}
	return %bricks.getCount();
}

// Returns the transform of the camera above the road at %arclen.
function IDRStartWait::cameraTransform(%arclen)
{
	%pose = IDRRoad::pose(%arclen);
	%z = $IDR::Grid::RoadTopZ + $IDR::StartWait::CameraHeight;
	// First pitch down (a positive angle about +X), then turn to the road heading.
	%yaw = "0 0 0" SPC IDRVehicle::headingRotation(getWord(%pose, 2));
	%pitch = "0 0 0 1 0 0" SPC mDegToRad($IDR::StartWait::CameraPitch);
	%rotation = getWords(MatrixMultiply(%yaw, %pitch), 3, 6);
	return getWords(%pose, 0, 1) SPC %z SPC %rotation;
}

// Makes the PathCamera and starts it at the preview point. Its path goes along
// the road. extendPath() adds to the path while the camera moves. Returns 0 if
// it cannot make the camera.
function IDRStartWait::makeCamera(%point)
{
	%data = $IDR::StartWait::CameraDatablock;
	if (!isObject(%data))
	{
		error("Infinite Death Race: camera datablock" SPC %data SPC "does not exist. The player spawns with no wait.");
		return 0;
	}
	%camera = new PathCamera()
	{
		dataBlock = %data;
	};
	if (!isObject(%camera))
	{
		error("Infinite Death Race: failed to create a PathCamera. The player spawns with no wait.");
		return 0;
	}
	MissionCleanup.add(%camera);

	%start = getWord(%point, 4);
	%speed = $IDR::StartWait::CameraSpeed;
	%camera.setState("stop");
	%camera.reset(0);
	%camera.pushBack(IDRStartWait::cameraTransform(%start), getMax(%speed, 1), "Normal", "Spline");
	%camera.popFront();  // the node that reset() keeps
	%camera.setPosition(0);
	%camera.idrAt = %start;
	%camera.idrNextArclen = %start + $IDR::StartWait::CameraNodeSpacing;
	if (%speed > 0)
	{
		IDRStartWait::extendPath(%camera);
		%camera.setState("forward");
	}
	return %camera;
}

// Adds nodes to the end of the path of the PathCamera %camera, until the path
// goes CameraLeadNodes nodes ahead of the camera, or to the newest road. A
// PathCamera holds 20 nodes (NodeWindow of the engine): a new node removes the
// oldest one, and the position of the camera stays correct. Thus, the camera
// can move for any time. Call it during the wait. A camera that reaches the end
// of the path stops there, and moves again when new nodes come.
function IDRStartWait::extendPath(%camera)
{
	%speed = $IDR::StartWait::CameraSpeed;
	%spacing = $IDR::StartWait::CameraNodeSpacing;
	if (%speed <= 0 || %spacing <= 0)
		return;
	%pos = %camera.getPosition();
	%project = IDRRoad::project(getWord(%pos, 0), getWord(%pos, 1));
	if (%project !$= "none")
		%camera.idrAt = getWord(%project, 0);
	%main = $IDR::Road::Main;
	%newest = %main.placedAt(%main.placedCount() - 1).arclen;
	%goal = getMin(%camera.idrAt + $IDR::StartWait::CameraLeadNodes * %spacing, %newest);
	while (%camera.idrNextArclen <= %goal)
	{
		%camera.pushBack(IDRStartWait::cameraTransform(%camera.idrNextArclen), %speed, "Normal", "Spline");
		%camera.idrNextArclen += %spacing;
	}
}

// Makes the camera that %client controls during the wait: a Camera in orbit
// mode around %pathCamera, at distance 0. Thus, the PathCamera moves the view
// along the road, and the player turns the view freely. It starts with the
// angle of %transform. Returns 0 if it cannot make the camera.
function IDRStartWait::makeViewer(%pathCamera, %transform)
{
	%viewer = new Camera()
	{
		dataBlock = Observer;
		// Not a mode of Observer::onTrigger: a click does nothing.
		mode = "IDRWait";
	};
	if (!isObject(%viewer))
	{
		error("Infinite Death Race: failed to create the wait camera.");
		return 0;
	}
	MissionCleanup.add(%viewer);
	%viewer.setOrbitMode(%pathCamera, %transform, 0, 0, 0);
	// setOrbitMode does not set the angle correctly (the engine uses the
	// direction vector as angles). setTransform sets it. The orbit sets the
	// position again at each tick.
	%viewer.setTransform(%transform);
	return %viewer;
}

// Shows the centerprint for %time ms after the start of the wait: the seconds
// that remain of MinMS, then LoadingText with zero to three dots, in a cycle
// that starts with zero. While the player is in the queue and no point is free,
// NoSpotText replaces LoadingText. It sends a message only when the text
// changes. The message stays until end() clears it.
function IDRStartWait::showText(%client, %time)
{
	%left = $IDR::StartWait::MinMS - %time;
	if (%left > 0)
		%text = $IDR::StartWait::CountdownStyle @ mCeil(%left / 1000);
	else
	{
		%dots = mFloor((%time - $IDR::StartWait::MinMS) / $IDR::StartWait::DotMS) % 4;
		%message = $IDR::StartWait::LoadingText;
		if (%client.idrQueued && $IDR::SpawnQueue::Blocked)
			%message = $IDR::StartWait::NoSpotText;
		%text = $IDR::StartWait::LoadingStyle @ %message @ getSubStr("...", 0, %dots);
	}
	if (%text $= %client.idrWaitText)
		return;
	%client.idrWaitText = %text;
	commandToClient(%client, 'centerPrint', %text, 0);
}

// Holds a hidden body high above the spawn room. It falls between two calls.
function IDRStartWait::park(%body)
{
	%pos = %body.getPosition();
	%z = $IDR::SpawnRoom::HeightOffset + $IDR::StartWait::ParkHeight;
	%body.setTransform(getWords(%pos, 0, 1) SPC %z);
	%body.setVelocity("0 0 0");
}

// Returns false if the wait of %client must stop with no spawn.
function IDRStartWait::canContinue(%client)
{
	%body = %client.idrWaitBody;
	return isObject(%body) && %client.player == %body && %body.getState() !$= "Dead" && IDRMinigame::isMember(%client) && !$IDR::ResetPending;
}

// One step of the wait. GameConnection::idrStartWaitTick calls this.
function IDRStartWait::tick(%client)
{
	if (!IDRStartWait::isWaiting(%client))
		return;
	if (!IDRStartWait::canContinue(%client))
	{
		IDRStartWait::cancel(%client);
		return;
	}

	IDRStartWait::park(%client.idrWaitBody);
	IDRStartWait::extendPath(%client.idrWaitCamera);

	%time = getSimTime() - %client.idrWaitStart;
	// In the queue, the wait for ghosting is over. The queue spawns the player.
	if (%client.idrQueued)
	{
		IDRStartWait::showText(%client, %time);
		%client.idrWaitSchedule = %client.schedule($IDR::StartWait::PollMS, "idrStartWaitTick");
		return;
	}

	%missing = IDRStartWait::countMissing(%client, %client.idrWaitBricks);
	if (%time < $IDR::StartWait::MinMS || (%missing > 0 && %time < $IDR::StartWait::TimeoutMS))
	{
		IDRStartWait::showText(%client, %time);
		%delay = $IDR::StartWait::PollMS;
		// Also run at each change of the text, and at the end of MinMS.
		%left = $IDR::StartWait::MinMS - %time;
		if (%left > 0)
			%delay = getMin(%delay, (%left - 1) % 1000 + 1);
		else
			%delay = getMin(%delay, $IDR::StartWait::DotMS - (%time - $IDR::StartWait::MinMS) % $IDR::StartWait::DotMS);
		%client.idrWaitSchedule = %client.schedule(%delay, "idrStartWaitTick");
		return;
	}

	echo("Infinite Death Race:" SPC %client.getPlayerName() SPC "wait ended after" SPC %time SPC "ms," SPC %missing SPC "road brick(s) missing.");
	// Schedule the next step first: a spawn from the queue cancels it.
	%client.idrWaitSchedule = %client.schedule($IDR::StartWait::PollMS, "idrStartWaitTick");
	IDRStartWait::enqueue(%client);
	// After the first try of the queue, so that the text is correct at once.
	if (%client.idrQueued)
		IDRStartWait::showText(%client, %time);
}

function GameConnection::idrStartWaitTick(%this)
{
	IDRStartWait::tick(%this);
}

// Adds %client to the end of the spawn queue. If no other player is in the
// queue, the code tries to spawn them at once.
function IDRStartWait::enqueue(%client)
{
	%client.idrQueued = true;
	%client.idrQueueTime = getSimTime();
	$IDR::SpawnQueue::Client[$IDR::SpawnQueue::Count + 0] = %client;
	$IDR::SpawnQueue::Count++;
	if ($IDR::SpawnQueue::Count == 1)
		IDRStartWait::serveQueue();
	if (%client.idrQueued)
		echo("Infinite Death Race:" SPC %client.getPlayerName() SPC "waits in the spawn queue for a free point. Players in the queue:" SPC $IDR::SpawnQueue::Count);
}

// Removes %client from the spawn queue. It is safe if they are not in it.
function IDRStartWait::dequeue(%client)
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

// Spawns the players at the front of the queue while a point is free for them.
// If players stay in the queue, it runs again after $IDR::Spawn::RetryMS.
function IDRStartWait::serveQueue()
{
	cancel($IDR::SpawnQueue::Schedule);
	$IDR::SpawnQueue::Schedule = 0;
	while ($IDR::SpawnQueue::Count > 0)
	{
		%client = $IDR::SpawnQueue::Client[0];
		if (!isObject(%client) || !%client.idrQueued)
		{
			IDRStartWait::dequeue(%client);
			continue;
		}
		if (!IDRStartWait::canContinue(%client))
		{
			IDRStartWait::cancel(%client);
			continue;
		}

		%point = IDRVehicleSpawn::findSpawnPoint(%client, "full");
		// The players behind this one entered later. Thus, no point is free for
		// them also.
		$IDR::SpawnQueue::Blocked = %point $= "";
		if ($IDR::SpawnQueue::Blocked)
			break;
		echo("Infinite Death Race:" SPC %client.getPlayerName() SPC "leaves the spawn queue after" SPC (getSimTime() - %client.idrQueueTime) SPC "ms");
		IDRStartWait::finish(%client, %point);
	}
	if ($IDR::SpawnQueue::Count == 0)
	{
		$IDR::SpawnQueue::Blocked = false;
		return;
	}

	// A wait in the queue can be longer than the fail-safe time.
	for (%i = 0; %i < $IDR::SpawnQueue::Count; %i++)
		IDRStartWait::armFailSafe($IDR::SpawnQueue::Client[%i]);
	// No quota object, as for the fail-safe (see armFailSafe).
	%oldQuota = IDRQuota::suspend();
	$IDR::SpawnQueue::Schedule = schedule($IDR::Spawn::RetryMS, 0, "IDRSpawnQueueTick");
	IDRQuota::restore(%oldQuota);
}

// A plain name (no namespace), so that schedule() can call it.
function IDRSpawnQueueTick()
{
	IDRStartWait::serveQueue();
}

// Ends the wait of %client and puts them on the track at %point.
function IDRStartWait::finish(%client, %point)
{
	%home = %client.idrWaitHome;
	IDRStartWait::end(%client);
	// The loadout is the inventory now, before the body goes into the jeep.
	IDRLoadout::save(%client);
	if (isObject(IDRVehicleSpawn::spawnAt(%client, %point)))
		return;
	IDRStartRacing::refuse(%client, "The vehicle did not spawn. Try again.");
	if (isObject(%client.player))
		%client.player.setTransform(%home);
}

// Puts the player on the track at once, with no wait. begin() uses this if it
// cannot make the camera. Returns true on success.
function IDRStartWait::spawn(%client)
{
	// The loadout is the inventory now, before the body goes into the jeep.
	IDRLoadout::save(%client);
	if (isObject(IDRVehicleSpawn::spawnClient(%client)))
		return true;
	IDRStartRacing::refuse(%client, "There is no clear road now. Try again.");
	return false;
}

// Ends the wait state: shows the body again, puts the held images back, gives the
// client control of the body, deletes the camera, clears the brick scope and
// stops the fail-safe. It does not move the body.
function IDRStartWait::end(%client)
{
	cancel(%client.idrWaitSchedule);
	cancel(%client.idrWaitFailSafe);
	%client.idrWaiting = false;
	IDRStartWait::dequeue(%client);
	commandToClient(%client, 'clearCenterPrint');
	%client.idrWaitText = "";

	%body = %client.idrWaitBody;
	if (isObject(%body) && %client.player == %body)
	{
		// The same state as a new body: all parts visible, then the avatar.
		// applyCharacterPrefs alone does not show "headSkin" again.
		%body.unHideNode("ALL");
		applyCharacterPrefs(%client);
		%body.setShapeName(%client.getPlayerName(), 8564862);
		if (%body.getState() !$= "Dead")
			IDRStartWait::restoreImages(%client, %body);
	}
	%viewer = %client.idrWaitViewer;
	if (isObject(%viewer))
	{
		// After a respawn, the client already controls the new body.
		if (%client.getControlObject() == %viewer)
		{
			if (isObject(%client.player))
				%client.setControlObject(%client.player);
			else
				%client.setControlObject(%client.camera);
		}
		%viewer.delete();
	}
	if (isObject(%client.idrWaitCamera))
		%client.idrWaitCamera.delete();
	if (isObject(%client.idrWaitBricks))
		%client.idrWaitBricks.delete();
	IDRStartWait::unscope(%client, %client.idrWaitScoped);
}

// Stops a wait with no spawn. The same body goes back to its place.
function IDRStartWait::cancel(%client)
{
	if (!IDRStartWait::isWaiting(%client))
		return;
	%body = %client.idrWaitBody;
	%home = %client.idrWaitHome;
	%sameBody = isObject(%body) && %client.player == %body;
	IDRStartWait::end(%client);
	if (%sameBody)
	{
		%body.setTransform(%home);
		%body.setVelocity("0 0 0");
	}
	echo("Infinite Death Race:" SPC %client.getPlayerName() SPC "wait cancelled.");
}

// Before a track reset.
function IDRStartWait::cancelAll()
{
	// Backward, because cancel() removes the client from the queue.
	for (%i = $IDR::SpawnQueue::Count - 1; %i >= 0; %i--)
		IDRStartWait::cancel($IDR::SpawnQueue::Client[%i]);
	%count = ClientGroup.getCount();
	for (%i = 0; %i < %count; %i++)
		IDRStartWait::cancel(ClientGroup.getObject(%i));
}

package IDRStartWait
{
	function GameConnection::onDeath(%this, %sourceObject, %sourceClient, %damageType, %damLoc)
	{
		// First, so that the death camera of the base game gets control after it.
		IDRStartWait::cancel(%this);
		Parent::onDeath(%this, %sourceObject, %sourceClient, %damageType, %damLoc);
	}

	function GameConnection::createPlayer(%this, %spawnPoint)
	{
		Parent::createPlayer(%this, %spawnPoint);
		// The new body differs from the waiting one, so cancel() only cleans up.
		IDRStartWait::cancel(%this);
	}

	function GameConnection::onClientLeaveGame(%this)
	{
		IDRStartWait::cancel(%this);
		Parent::onClientLeaveGame(%this);
	}
};
activatePackage(IDRStartWait);
