//-----------------------------------------------------------------------------
// IDRCheckpoints: invisible checkpoints. Track generation advances only when
// players make real progress through them.
//
// Contract for a track generator (any generator, not only this one):
//   - Each generator iteration has an integer section id: 1, 2, 3 ... Ids never
//     decrease. Several checkpoints can have the same id (for example, the main
//     road and a fork branch from the same iteration).
//   - IDRCheckpoints::add(%sectionId, %obb, %zMin, %zMax, %anchor) makes a
//     checkpoint, which is UNARMED. %obb is "cx cy yaw halfLen halfWid" (see
//     IDRSectionVolume). %anchor is opaque data. The generator receives it
//     again when a player reaches the checkpoint.
//   - Call IDRCheckpoints::arm(%cp) when the road under the checkpoint is ready
//     to drive on.
//   - Call IDRCheckpoints::remove(%cp) when you delete its section.
//   - Call IDRCheckpoints::clear() on a full reset.
//   - Listen for "_onReached", and advance the generator by %advanceBy
//     iterations.
//
// The rule uses one number, the watermark W. W is the highest section id that a
// player reached so far (0 at the start). A checkpoint can trigger only if it
// is armed and its section id is > W. When a tracked player is inside such a
// checkpoint, with id s > W:
//   1. advanceBy = s - W
//   2. W = s
// This disables every checkpoint behind s and every checkpoint in s. If players
// reach several sections in one poll, only the highest section counts. The
// total advance is the same as with one section at a time.
//
// Tracked players: real (not AI) clients in the gamemode minigame
// (IDRMinigame, see hooks.cs), with a live player body. The poll tests the
// position of the body, also when the body is in a vehicle. It never tests
// vehicles or bots (AIPlayer, no client).
//
// Listeners: register them with IDRCheckpoints::addListener(%prefix). The
// module calls these plain global functions, if they exist:
//   - %prefix_onAdded(%cp)
//   - %prefix_onArmed(%cp)
//   - %prefix_onRemoved(%cp)
//   - %prefix_onReached(%sectionId, %advanceBy, %anchor)
//   - %prefix_onClientSection(%client, %sectionId): at each poll, for each
//     tracked player who is inside an armed checkpoint. %sectionId is the
//     highest section that contains the player, also a section <= W.
//   - %prefix_onCleared()
// The names are plain, because call() with a "Namespace::Function" string is
// not reliable here.
//
// One SimSet holds the checkpoints. The code only reads it in full. Thus, the
// removal order problem of SimSet (see chain.cs) has no effect.
//-----------------------------------------------------------------------------

// Globals and global schedules stay after a server stop and start in the same
// game process, and this file runs again at every server start. The files that
// run after this one register their listeners again.
cancel($IDR::CP::PollSchedule);
$IDR::CP::PollSchedule = 0;
$IDR::CP::ListenerCount = 0;
$IDR::CP::Watermark = 0;

function IDRCheckpoints::addListener(%prefix)
{
	for (%i = 0; %i < $IDR::CP::ListenerCount; %i++)
	{
		if ($IDR::CP::Listener[%i] $= %prefix)
			return;
	}
	$IDR::CP::Listener[$IDR::CP::ListenerCount] = %prefix;
	$IDR::CP::ListenerCount++;
}

function IDRCheckpoints::notify0(%event)
{
	for (%i = 0; %i < $IDR::CP::ListenerCount; %i++)
	{
		%fn = $IDR::CP::Listener[%i] @ "_" @ %event;
		if (isFunction(%fn))
			call(%fn);
	}
}

function IDRCheckpoints::notify1(%event, %a)
{
	for (%i = 0; %i < $IDR::CP::ListenerCount; %i++)
	{
		%fn = $IDR::CP::Listener[%i] @ "_" @ %event;
		if (isFunction(%fn))
			call(%fn, %a);
	}
}

function IDRCheckpoints::notify2(%event, %a, %b)
{
	for (%i = 0; %i < $IDR::CP::ListenerCount; %i++)
	{
		%fn = $IDR::CP::Listener[%i] @ "_" @ %event;
		if (isFunction(%fn))
			call(%fn, %a, %b);
	}
}

function IDRCheckpoints::notify3(%event, %a, %b, %c)
{
	for (%i = 0; %i < $IDR::CP::ListenerCount; %i++)
	{
		%fn = $IDR::CP::Listener[%i] @ "_" @ %event;
		if (isFunction(%fn))
			call(%fn, %a, %b, %c);
	}
}

//-----------------------------------------------------------------------------
// Lifecycle
//-----------------------------------------------------------------------------

// Makes the set if necessary and starts the poll. It is safe to call again.
function IDRCheckpoints::init()
{
	if (!isObject($IDR::CP::Set))
		$IDR::CP::Set = new SimSet();
	cancel($IDR::CP::PollSchedule);
	$IDR::CP::PollSchedule = schedule($IDR::Checkpoint::PollMS, 0, "IDRCheckpointPoll");
	echo("Infinite Deathrace: IDRCheckpoints::init() -- checkpoints=" @ $IDR::CP::Set.getCount() SPC "W=" @ $IDR::CP::Watermark SPC "listeners=" @ $IDR::CP::ListenerCount);
}

// Deletes every checkpoint and sets W to 0 again. The poll continues to run.
function IDRCheckpoints::clear()
{
	%count = 0;
	if (isObject($IDR::CP::Set))
	{
		%count = $IDR::CP::Set.getCount();
		IDRCheckpoints::notify0("onCleared");
		$IDR::CP::Set.deleteAll();
	}
	$IDR::CP::Watermark = 0;
	echo("Infinite Deathrace: IDRCheckpoints::clear() deleted" SPC %count SPC "checkpoint(s), W=0.");
}

function IDRCheckpoints::watermark()
{
	return $IDR::CP::Watermark;
}

function IDRCheckpoints::count()
{
	if (!isObject($IDR::CP::Set))
		return 0;
	return $IDR::CP::Set.getCount();
}

function IDRCheckpoints::add(%sectionId, %obb, %zMin, %zMax, %anchor)
{
	if (!isObject($IDR::CP::Set))
		$IDR::CP::Set = new SimSet();

	%yaw = getWord(%obb, 2);
	%cp = new ScriptObject()
	{
		class = "IDRCheckpoint";
		sectionId = %sectionId;
		cx = getWord(%obb, 0);
		cy = getWord(%obb, 1);
		yaw = %yaw;
		cosYaw = mCos(%yaw);
		sinYaw = mSin(%yaw);
		halfLen = getWord(%obb, 3);
		halfWid = getWord(%obb, 4);
		zMin = %zMin;
		zMax = %zMax;
		anchor = %anchor;
		armed = 0;
	};
	$IDR::CP::Set.add(%cp);
	IDRCheckpoints::notify1("onAdded", %cp);
	return %cp;
}

function IDRCheckpoints::arm(%cp)
{
	if (!isObject(%cp) || %cp.armed)
		return;
	%cp.armed = 1;
	IDRCheckpoints::notify1("onArmed", %cp);
}

function IDRCheckpoints::remove(%cp)
{
	if (!isObject(%cp))
		return;
	IDRCheckpoints::notify1("onRemoved", %cp);
	%cp.delete();
}

// Returns true if %cp can still trigger generation.
function IDRCheckpoints::isLive(%cp)
{
	return %cp.armed && %cp.sectionId > $IDR::CP::Watermark;
}

// Returns the number of checkpoints that can still trigger generation.
function IDRCheckpoints::liveCount()
{
	%live = 0;
	%count = IDRCheckpoints::count();
	for (%i = 0; %i < %count; %i++)
	{
		if (IDRCheckpoints::isLive($IDR::CP::Set.getObject(%i)))
			%live++;
	}
	return %live;
}

//-----------------------------------------------------------------------------
// Detection
//-----------------------------------------------------------------------------

// Returns true if the world point %pos ("x y z") is inside %cp.
function IDRCheckpoints::contains(%cp, %pos)
{
	%z = getWord(%pos, 2);
	if (%z < %cp.zMin || %z > %cp.zMax)
		return false;
	%dx = getWord(%pos, 0) - %cp.cx;
	%dy = getWord(%pos, 1) - %cp.cy;
	%along = %dx * %cp.cosYaw + %dy * %cp.sinYaw;
	if (mAbs(%along) > %cp.halfLen)
		return false;
	%across = -%dx * %cp.sinYaw + %dy * %cp.cosYaw;
	return mAbs(%across) <= %cp.halfWid;
}

// Returns true if %client is a real player whose position counts.
function IDRCheckpoints::isTracked(%client)
{
	if (%client.isAIControlled())
		return false;
	%mg = IDRMinigame();
	if (!isObject(%mg) || %client.miniGame != %mg)
		return false;
	%player = %client.player;
	return isObject(%player) && %player.getState() !$= "Dead";
}

// One poll: finds the highest live section that contains a tracked player.
function IDRCheckpoints::pollOnce()
{
	if (!isObject($IDR::CP::Set))
		return;
	%cpCount = $IDR::CP::Set.getCount();
	if (%cpCount == 0)
		return;

	%bestId = $IDR::CP::Watermark;
	%bestCp = 0;
	%bestClient = 0;
	%clientCount = ClientGroup.getCount();
	for (%c = 0; %c < %clientCount; %c++)
	{
		%client = ClientGroup.getObject(%c);
		if (!IDRCheckpoints::isTracked(%client))
			continue;
		%pos = %client.player.getPosition();

		%section = 0;  // the highest armed section that contains this player
		for (%i = 0; %i < %cpCount; %i++)
		{
			%cp = $IDR::CP::Set.getObject(%i);
			if (!%cp.armed || %cp.sectionId <= %section)
				continue;
			if (!IDRCheckpoints::contains(%cp, %pos))
				continue;
			%section = %cp.sectionId;
			if (%section <= %bestId)
				continue;
			%bestId = %section;
			%bestCp = %cp;
			%bestClient = %client;
		}
		if (%section > 0)
			IDRCheckpoints::notify2("onClientSection", %client, %section);
	}

	if (%bestCp)
		IDRCheckpoints::reach(%bestCp, %bestClient);
}

function IDRCheckpoints::reach(%cp, %client)
{
	%old = $IDR::CP::Watermark;
	%sectionId = %cp.sectionId;
	%advanceBy = %sectionId - %old;
	$IDR::CP::Watermark = %sectionId;
	echo("Infinite Deathrace: checkpoint reached by" SPC %client.getPlayerName() SPC "section=" @ %sectionId SPC "W" SPC %old @ "->" @ %sectionId SPC "advance=" @ %advanceBy SPC "at" SPC %client.player.getPosition());
	IDRCheckpoints::notify3("onReached", %sectionId, %advanceBy, %cp.anchor);
}

// A plain name (no namespace), so that schedule() can call it. The function
// cancels its own pending schedule. It stops when the checkpoint set no longer
// exists.
function IDRCheckpointPoll()
{
	cancel($IDR::CP::PollSchedule);
	if (!isObject($IDR::CP::Set))
	{
		$IDR::CP::PollSchedule = 0;
		return;
	}
	IDRCheckpoints::pollOnce();
	$IDR::CP::PollSchedule = schedule($IDR::Checkpoint::PollMS, 0, "IDRCheckpointPoll");
}
