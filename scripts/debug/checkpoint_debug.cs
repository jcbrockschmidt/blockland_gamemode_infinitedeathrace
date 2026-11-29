//-----------------------------------------------------------------------------
// TEMPORARY: debug tools for checkpoints. No other file in the add-on calls
// this file. It listens to IDRCheckpoints events. Its commands are for admins
// only: they use IDRDebugAllowed() from debug_harness.cs.
//
// To remove it later:
//   1. Make this file empty. Do not delete it (see the exec-cache note in the
//      project memory).
//   2. Remove its exec() line from server.cs.
//
//   Outlines   Bricks mark each checkpoint box: a 1x1x5 post at each corner and
//              2x2 plates along the footprint edges, on the road surface. (The
//              real box goes from $IDR::Checkpoint::Below under z = 0 to
//              $IDR::Checkpoint::Height above the road.) The outlines are on
//              when $IDR::Debug::ShowCheckpoints is 1. Colors:
//                gray    not armed yet
//                white   can trigger
//                yellow  reached, or a checkpoint at or ahead of it was
//                        reached
//   /dcpoutlines       Turns the outlines on or off.
//   /dcpcheck          Coverage report: the center and the 4 top corners of
//                      every road brick must be inside a checkpoint.
//   /dcptele <offset>  Puts the caller (and their vehicle) in the middle of the
//                      first checkpoint of section W + offset (default 1).
//
// Why bricks: the first test used shapes (stretched StaticShapes of the
// octahedron and snowball from the base game). They show in the correct places,
// but setNodeColor does not tint them. Thus, they cannot show the state colors.
// The client does receive the colorID of a brick, also after a change (measured
// live 2026-11-27 with client.ghosts). Marker bricks:
//   - are public bricks (BrickGroup_888888), but are NOT in
//     $IDR::Grid::BrickSet, so the road logic never sees them.
//   - do not collide, and raycasts do not hit them (setColliding(0),
//     setRaycasting(0)). Thus, vehicles drive through them and roadSurfaceZ
//     ignores them.
//   - stay even if plant() fails. Over water, plant() returns 2 (float), but
//     the brick exists and the client draws it.
//-----------------------------------------------------------------------------

$IDR::Debug::MarkerSpacing = 8.0;              // world units between plates along an edge
$IDR::Debug::MarkerPlateData = "brick2x2fData";
$IDR::Debug::MarkerPostData = "brick1x1x5Data";

// Target colors. The code uses the nearest colorset entry
// (IDRCheckpointOutlines::colorId).
$IDR::Debug::ColorUnarmed = "0.4 0.4 0.4";
$IDR::Debug::ColorLive = "1 1 1";
$IDR::Debug::ColorDead = "1 1 0";

IDRCheckpoints::addListener("IDRCheckpointOutlines");

//-----------------------------------------------------------------------------
// Marker bricks
//-----------------------------------------------------------------------------

// Returns the colorset id nearest to %rgb ("r g b", 0-1). The function searches
// only once for each color. Because it searches, the markers work with any
// colorset.
function IDRCheckpointOutlines::colorId(%rgb)
{
	if ($IDR::Debug::ColorIdOf[%rgb] !$= "")
		return $IDR::Debug::ColorIdOf[%rgb];
	%best = 0;
	%bestDist = -1;
	for (%id = 0; %id < 64; %id++)
	{
		%c = getColorIDTable(%id);
		if (getWord(%c, 3) < 1)
			continue;  // unused or transparent slot
		%d = vectorDist(getWords(%c, 0, 2), %rgb);
		if (%bestDist < 0 || %d < %bestDist)
		{
			%best = %id;
			%bestDist = %d;
		}
	}
	$IDR::Debug::ColorIdOf[%rgb] = %best;
	return %best;
}

// %z is the height of the BOTTOM face of the marker.
function IDRCheckpointOutlines::makeMarker(%set, %dataBlock, %x, %y, %z, %colorId)
{
	%center = %z + %dataBlock.brickSizeZ * 0.2 / 2.0;  // the position of a brick is its center
	%brick = new fxDTSBrick()
	{
		client = $IDR::Grid::ClientID;
		dataBlock = %dataBlock;
		angleID = 0;
		colorID = %colorId;
		scale = "1 1 1";
		isPlanted = 1;
		stackBL_ID = $IDR::Grid::ClientID;
	};
	BrickGroup_888888.add(%brick);
	%brick.setTransform(%x SPC %y SPC %center SPC "1 0 0 0");
	%brick.plant();  // a result of 2 (float) is usual over water: the client still draws the brick
	if (!isObject(%brick))
		return 0;
	%brick.setTrusted(1);
	%brick.setColliding(0);
	%brick.setRaycasting(0);
	%set.add(%brick);
	return %brick;
}

// Returns the world point at height %z of the box corner (sx, sy) = (+-1, +-1),
// given in box coordinates.
function IDRCheckpointOutlines::corner(%cp, %sx, %sy, %z)
{
	%along = %sx * %cp.halfLen;
	%across = %sy * %cp.halfWid;
	%x = %cp.cx + %along * %cp.cosYaw - %across * %cp.sinYaw;
	%y = %cp.cy + %along * %cp.sinYaw + %across * %cp.cosYaw;
	return %x SPC %y SPC %z;
}

function IDRCheckpointOutlines::build(%cp)
{
	if (isObject(%cp.outline))
		return;
	%set = new SimSet();
	%cp.outline = %set;
	%cp.outlineColor = IDRCheckpointOutlines::colorFor(%cp);
	%colorId = IDRCheckpointOutlines::colorId(%cp.outlineColor);

	%roadTop = $IDR::Grid::BaseZ * 2.0;
	// The corners, in sequence around the box.
	%sx[0] = -1; %sy[0] = -1;
	%sx[1] = 1;  %sy[1] = -1;
	%sx[2] = 1;  %sy[2] = 1;
	%sx[3] = -1; %sy[3] = 1;
	for (%i = 0; %i < 4; %i++)
	{
		%j = (%i + 1) % 4;
		%a = IDRCheckpointOutlines::corner(%cp, %sx[%i], %sy[%i], %roadTop);
		%b = IDRCheckpointOutlines::corner(%cp, %sx[%j], %sy[%j], %roadTop);
		IDRCheckpointOutlines::makeMarker(%set, $IDR::Debug::MarkerPostData, getWord(%a, 0), getWord(%a, 1), %roadTop, %colorId);

		// Put plates between the two corners. The corner itself has the post.
		%n = getMax(1, mCeil(vectorDist(%a, %b) / $IDR::Debug::MarkerSpacing));
		for (%k = 1; %k < %n; %k++)
		{
			%t = %k / %n;
			%x = getWord(%a, 0) + (getWord(%b, 0) - getWord(%a, 0)) * %t;
			%y = getWord(%a, 1) + (getWord(%b, 1) - getWord(%a, 1)) * %t;
			IDRCheckpointOutlines::makeMarker(%set, $IDR::Debug::MarkerPlateData, %x, %y, %roadTop, %colorId);
		}
	}
}

function IDRCheckpointOutlines::destroy(%cp)
{
	%set = %cp.outline;
	%cp.outline = 0;
	if (!isObject(%set))
		return;
	// A deleted brick leaves the set. Thus, iterate in reverse.
	for (%i = %set.getCount() - 1; %i >= 0; %i--)
		%set.getObject(%i).delete();
	%set.delete();
}

function IDRCheckpointOutlines::colorFor(%cp)
{
	if (%cp.sectionId <= IDRCheckpoints::watermark())
		return $IDR::Debug::ColorDead;
	if (%cp.armed)
		return $IDR::Debug::ColorLive;
	return $IDR::Debug::ColorUnarmed;
}

function IDRCheckpointOutlines::recolor(%cp)
{
	if (!isObject(%cp.outline))
		return;
	%color = IDRCheckpointOutlines::colorFor(%cp);
	if (%color $= %cp.outlineColor)
		return;
	%cp.outlineColor = %color;
	%colorId = IDRCheckpointOutlines::colorId(%color);
	for (%i = 0; %i < %cp.outline.getCount(); %i++)
		%cp.outline.getObject(%i).setColor(%colorId);
}

function IDRCheckpointOutlines::recolorAll()
{
	if (!isObject($IDR::CP::Set))
		return;
	for (%i = 0; %i < $IDR::CP::Set.getCount(); %i++)
		IDRCheckpointOutlines::recolor($IDR::CP::Set.getObject(%i));
}

//-----------------------------------------------------------------------------
// Listener functions for IDRCheckpoints (plain names, see checkpoints.cs)
//-----------------------------------------------------------------------------

function IDRCheckpointOutlines_onAdded(%cp)
{
	if ($IDR::Debug::ShowCheckpoints)
		IDRCheckpointOutlines::build(%cp);
}

function IDRCheckpointOutlines_onArmed(%cp)
{
	IDRCheckpointOutlines::recolor(%cp);
}

function IDRCheckpointOutlines_onRemoved(%cp)
{
	IDRCheckpointOutlines::destroy(%cp);
}

function IDRCheckpointOutlines_onReached(%sectionId, %advanceBy, %anchor)
{
	IDRCheckpointOutlines::recolorAll();
}

function IDRCheckpointOutlines_onCleared()
{
	if (!isObject($IDR::CP::Set))
		return;
	for (%i = 0; %i < $IDR::CP::Set.getCount(); %i++)
		IDRCheckpointOutlines::destroy($IDR::CP::Set.getObject(%i));
}

//-----------------------------------------------------------------------------
// Commands
//-----------------------------------------------------------------------------

function serverCmdDCPOutlines(%client)
{
	if (!IDRDebugAllowed(%client, "dcpoutlines"))
		return;

	$IDR::Debug::ShowCheckpoints = !$IDR::Debug::ShowCheckpoints;
	%count = IDRCheckpoints::count();
	for (%i = 0; %i < %count; %i++)
	{
		%cp = $IDR::CP::Set.getObject(%i);
		if ($IDR::Debug::ShowCheckpoints)
			IDRCheckpointOutlines::build(%cp);
		else
			IDRCheckpointOutlines::destroy(%cp);
	}
	echo("Infinite Deathrace: /dcpoutlines called by" SPC %client.getPlayerName() SPC "-- show=" @ $IDR::Debug::ShowCheckpoints SPC "checkpoints=" @ %count);
	commandToClient(%client, 'centerPrint', "Infinite Deathrace: checkpoint outlines" SPC ($IDR::Debug::ShowCheckpoints ? "on" : "off") @ ".", 3);
}

// Returns true if the world point %pos is inside any checkpoint (armed or not).
function IDRCheckpointOutlines::isCovered(%pos)
{
	%count = IDRCheckpoints::count();
	for (%i = 0; %i < %count; %i++)
	{
		if (IDRCheckpoints::contains($IDR::CP::Set.getObject(%i), %pos))
			return true;
	}
	return false;
}

// Returns "bricks uncoveredBricks uncoveredPoints".
function IDRCheckpointOutlines::coverageReport()
{
	%bricks = 0;
	%badBricks = 0;
	%badPoints = 0;
	if (!isObject($IDR::Grid::BrickSet))
		return "0 0 0";

	%half = $IDR::Grid::BrickSize / 2.0 - 0.01;
	%top = $IDR::Grid::BaseZ * 2.0 - 0.01;
	for (%i = 0; %i < $IDR::Grid::BrickSet.getCount(); %i++)
	{
		%brick = $IDR::Grid::BrickSet.getObject(%i);
		%bricks++;
		%c = %brick.getPosition();
		%x = getWord(%c, 0);
		%y = getWord(%c, 1);

		%pt[0] = %c;
		%pt[1] = (%x - %half) SPC (%y - %half) SPC %top;
		%pt[2] = (%x + %half) SPC (%y - %half) SPC %top;
		%pt[3] = (%x + %half) SPC (%y + %half) SPC %top;
		%pt[4] = (%x - %half) SPC (%y + %half) SPC %top;
		%missed = 0;
		for (%p = 0; %p < 5; %p++)
		{
			if (IDRCheckpointOutlines::isCovered(%pt[%p]))
				continue;
			%missed++;
			if (%badPoints < 10)
				echo("Infinite Deathrace: /dcpcheck uncovered point" SPC %pt[%p] SPC "brick" SPC %brick SPC "gx/gy" SPC %brick.gx SPC %brick.gy SPC "branch" SPC %brick.branchId SPC "arclen" SPC %brick.arclen);
			%badPoints++;
		}
		if (%missed > 0)
			%badBricks++;
	}
	return %bricks SPC %badBricks SPC %badPoints;
}

function serverCmdDCPCheck(%client)
{
	if (!IDRDebugAllowed(%client, "dcpcheck"))
		return;

	%report = IDRCheckpointOutlines::coverageReport();
	%msg = "bricks=" @ getWord(%report, 0) SPC "uncoveredBricks=" @ getWord(%report, 1) SPC "uncoveredPoints=" @ getWord(%report, 2) SPC "checkpoints=" @ IDRCheckpoints::count() SPC "W=" @ IDRCheckpoints::watermark();
	echo("Infinite Deathrace: /dcpcheck called by" SPC %client.getPlayerName() SPC "--" SPC %msg);
	commandToClient(%client, 'centerPrint', "Infinite Deathrace: " @ %msg, 5);
}

function serverCmdDCPTele(%client, %offset)
{
	if (!IDRDebugAllowed(%client, "dcptele"))
		return;

	if (%offset $= "")
		%offset = 1;
	%target = IDRCheckpoints::watermark() + %offset;

	%found = 0;
	for (%i = 0; %i < IDRCheckpoints::count(); %i++)
	{
		%cp = $IDR::CP::Set.getObject(%i);
		if (%cp.sectionId == %target)
		{
			%found = %cp;
			break;
		}
	}
	echo("Infinite Deathrace: /dcptele called by" SPC %client.getPlayerName() SPC "-- offset=" @ %offset SPC "section=" @ %target SPC "checkpoint=" @ %found SPC "armed=" @ (%found ? %found.armed : "N/A"));
	if (!%found || !isObject(%client.player))
	{
		commandToClient(%client, 'centerPrint', "Infinite Deathrace: no checkpoint for section" SPC %target SPC "(or no player body).", 3);
		return;
	}

	%pos = %found.cx SPC %found.cy SPC ($IDR::Grid::BaseZ * 2.0 + 2.0);
	%rot = "0 0 1" SPC IDRMath::wrapAngle($piOver2 - %found.yaw);  // face along the box (see IDRVehicleSpawn::headingRotation)
	%vehicle = %client.player.getObjectMount();
	if (isObject(%vehicle))
	{
		%vehicle.setTransform(%pos SPC %rot);
		%vehicle.setVelocity("0 0 0");
	}
	else
		%client.player.setTransform(%pos SPC %rot);
}
