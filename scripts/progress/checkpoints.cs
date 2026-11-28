//-----------------------------------------------------------------------------
// IDRCheckpoints -- invisible checkpoints that gate track generation on real
// player progress.
//
// Contract for a track generator (any generator, not only this one):
//   - Each generator iteration has an integer section id: 1, 2, 3 ... Ids
//     never go down. Several checkpoints can share one id (for example, the
//     main road and a fork branch made in the same iteration).
//   - IDRCheckpoints::add(%sectionId, %obb, %zMin, %zMax, %anchor) makes a
//     checkpoint, UNARMED. %obb is "cx cy yaw halfLen halfWid" (see
//     IDRSectionVolume). %anchor is opaque data that comes back on reach.
//   - IDRCheckpoints::arm(%cp) when the road under it is ready to drive.
//   - IDRCheckpoints::remove(%cp) when its section is deleted.
//   - IDRCheckpoints::clear() on a full reset.
//   - Listen for "_onReached" and advance the generator by %advanceBy
//     iterations.
//
// The rule is one number, the watermark W = the highest section id reached
// so far (0 at the start). A checkpoint can trigger only if it is armed and
// its section id is > W. When a tracked player is inside one with id s > W:
// advanceBy = s - W, then W = s. This kills every checkpoint behind s and in
// s. If players reach several sections in one poll, only the highest counts;
// the total advance is the same as one at a time.
//
// Tracked players: real (not AI) clients in the default minigame, with a
// living player body. The body's position is tested, also when the body
// sits in a vehicle. Vehicles and bots (AIPlayer, no client) are never
// tested.
//
// Listeners: IDRCheckpoints::addListener(%prefix) -- plain global functions
// named %prefix_onAdded(%cp), %prefix_onArmed(%cp), %prefix_onRemoved(%cp),
// %prefix_onReached(%sectionId, %advanceBy, %anchor) and %prefix_onCleared()
// are called if they exist. Plain names, because call() with a
// "Namespace::Function" string is not reliable here.
//
// Checkpoints are in one SimSet. It is only ever scanned in full, so the
// SimSet removal-order problem (see chain.cs) does not matter.
//-----------------------------------------------------------------------------

// Globals and global schedules survive a server stop/start in the same game
// process, and this file runs again on every server start. The other files
// register their listeners again when they run, after this one.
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

// Makes the set if needed and starts the poll. Safe to call again.
function IDRCheckpoints::init()
{
	if (!isObject($IDR::CP::Set))
		$IDR::CP::Set = new SimSet();
	cancel($IDR::CP::PollSchedule);
	$IDR::CP::PollSchedule = schedule($IDR::Checkpoint::PollMS, 0, "IDRCheckpointPoll");
	echo("Infinite Deathrace: IDRCheckpoints::init() -- checkpoints=" @ $IDR::CP::Set.getCount() SPC "W=" @ $IDR::CP::Watermark SPC "listeners=" @ $IDR::CP::ListenerCount);
}

// Deletes every checkpoint and sets W back to 0. The poll keeps running.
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

// True if %cp can still trigger generation.
function IDRCheckpoints::isLive(%cp)
{
	return %cp.armed && %cp.sectionId > $IDR::CP::Watermark;
}

// How many checkpoints can still trigger generation.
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

// True if world point %pos ("x y z") is inside %cp.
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

// True if %client is a real player whose position counts.
function IDRCheckpoints::isTracked(%client)
{
	if (%client.isAIControlled())
		return false;
	if (!isObject($DefaultMiniGame) || %client.miniGame != $DefaultMiniGame)
		return false;
	%player = %client.player;
	return isObject(%player) && %player.getState() !$= "Dead";
}

// One poll: find the highest live section that any tracked player is in.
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

		for (%i = 0; %i < %cpCount; %i++)
		{
			%cp = $IDR::CP::Set.getObject(%i);
			if (!%cp.armed || %cp.sectionId <= %bestId)
				continue;
			if (!IDRCheckpoints::contains(%cp, %pos))
				continue;
			%bestId = %cp.sectionId;
			%bestCp = %cp;
			%bestClient = %client;
		}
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

// Plain (non-namespaced) name, so that schedule() can call it. Self-
// cancelling: stops when the checkpoint set is gone.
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
