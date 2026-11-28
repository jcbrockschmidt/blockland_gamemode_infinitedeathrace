//-----------------------------------------------------------------------------
// IDRBrickSpawner -- stage 4: the ONLY file that ever calls new fxDTSBrick().
// Real Blockland brick spawn/delete, replacing what prototype/brick_placer.py
// stands in for (a colored-polygon renderer) with actual placed bricks.
//
// Spawned bricks are public bricks: no player owns them. Each one goes into
// the base game's BrickGroup_888888 (a child of mainBrickGroup, created at
// mission load) before .plant() (checking its documented error codes), then
// gets .setTrusted(1). The retail client=888888-style fields (see
// Blockland Archive/Add-ons/Retail/GameMode_EndlessMining and
// Gamemode_Crumbling_Arena) are also set.
//
// $IDR::Grid::BrickSet tracks the road's own bricks. It must be a SimSet: a
// brick can be in only one SimGroup, and that is the ownership group. An
// admin's /clearallbricks therefore deletes the road too -- the engine drops
// deleted bricks from the set automatically.
//
// Every spawned brick carries .gx/.gy/.shape/.branchId/.arclen/
// .obstacleHandle/.classified/.isSpawned as dynamic fields -- this is what
// lets brick_grid.cs treat a spawned brick and a not-yet-spawned
// IDRPendingCell interchangeably through the same $IDR::Grid::CellObj cache
// (see brick_grid.cs's module comment), and lets pruneStaleBricks below work
// with no separate "list of spawned cells" to keep in sync.
//-----------------------------------------------------------------------------

function IDRBrickSpawner::init()
{
	$IDR::Grid::BrickSet = new SimSet();
	// TEMPORARY debug counters (Stage 2) -- cumulative for the whole server
	// session, printed by IDRPipeline::tick()'s per-tick summary line.
	$IDR::Debug::SpawnSuccessCount = 0;
	$IDR::Debug::SpawnFailureCount = 0;
}

// Axis-angle rotation for a brick angleID (0-3), exactly as the base game's
// save loader builds it (ServerLoadSaveFile_Tick): 0 = identity, 1 = "0 0 1
// pi/2", 2 = "0 0 1 pi", 3 = "0 0 -1 pi/2". What each angleID does to a
// specific brick model (which wedge corner is cut, which way a ramp climbs)
// is measured, not derived -- see config.cs's WedgeAngleID/RampAngleID.
function IDRBrickSpawner::angleRotation(%angleID)
{
	if (%angleID == 1)
		return "0 0 1" SPC $piOver2;
	if (%angleID == 2)
		return "0 0 1" SPC $pi;
	if (%angleID == 3)
		return "0 0 -1" SPC $piOver2;
	return "1 0 0 0";
}

// Spawns one real brick for a resolved (classified, obstacle-resolved) grid
// cell. Returns the brick object, or 0 if planting failed (the caller is
// responsible for forgetting the cell entirely in that case -- see
// brick_grid.cs's resolveAndSpawn).
function IDRBrickSpawner::spawnCell(%gx, %gy, %shape, %colorId, %branchId, %arclen, %obstacleHandle)
{
	%worldX = (%gx + 0.5) * $IDR::Grid::BrickSize;
	%worldY = (%gy + 0.5) * $IDR::Grid::BrickSize;
	%position = %worldX SPC %worldY SPC $IDR::Grid::BaseZ;

	if (%shape $= "square")
	{
		%dataBlock = $IDR::Brick::SquareDatablock;
		%angleID = 0;
	}
	else if (%shape $= "ramp")
	{
		%dataBlock = $IDR::Brick::RampDatablock;
		%angleID = $IDR::Brick::RampAngleID["S"];
	}
	else
	{
		// "corner_cut_bl" / "_tl" / "_tr" / "_br"
		%cut = strReplace(%shape, "corner_cut_", "");
		%dataBlock = $IDR::Brick::WedgeDatablock;
		%angleID = $IDR::Brick::WedgeAngleID[%cut];
	}

	%brick = new fxDTSBrick()
	{
		client = $IDR::Grid::ClientID;
		dataBlock = %dataBlock;
		angleID = %angleID;
		colorID = %colorId;
		scale = "1 1 1";
		isPlanted = 1;
		stackBL_ID = $IDR::Grid::ClientID;
	};
	// Ownership group first, then plant() -- the same order as the base
	// game's save loader.
	BrickGroup_888888.add(%brick);

	// angleID alone does NOT rotate a brick -- confirmed live 2026-11-27:
	// every wedge spawned with only angleID set came out with
	// getAngleID()=0 and transform "... 1 0 0 0". The base game's own save
	// loader (ServerLoadSaveFile_Tick in the decompiled allGameScripts.cs)
	// sets angleID AND calls setTransform() with the matching Z rotation
	// before plant(); this mirrors it.
	%brick.setTransform(%position SPC IDRBrickSpawner::angleRotation(%angleID));

	%error = %brick.plant();
	if (%error)
	{
		// 1=overlap 2=float 3=stuck 4=unstable 5=buried 6=toofar 7=tooloud 8=limit
		error("IDRBrickSpawner: plant() failed at" SPC %gx SPC %gy SPC "z=" @ $IDR::Grid::BaseZ SPC "(shape" SPC %shape SPC "datablock" SPC %dataBlock SPC ") error code" SPC %error);
		$IDR::Debug::SpawnFailureCount++;
		%brick.delete();
		return 0;
	}
	%brick.setTrusted(1);
	%brick.setPrint($printNameTable[$IDR::Brick::PrintName]);
	$IDR::Grid::BrickSet.add(%brick);
	$IDR::Debug::SpawnSuccessCount++;

	%brick.gx = %gx;
	%brick.gy = %gy;
	%brick.shape = %shape;
	%brick.branchId = %branchId;
	%brick.arclen = %arclen;
	%brick.obstacleHandle = %obstacleHandle;
	%brick.classified = 1;
	%brick.isSpawned = 1;

	return %brick;
}

// Deletes every spawned brick whose arclen has fallen more than TrailBehind
// behind the leader. Called once per IDRPipeline::tick() with the same
// cutoff BrickGrid::prune() uses for pending cells -- see the Stage 2 plan's
// leak-avoidance table for why these are two independent passes rather than
// one calling the other.
function IDRBrickSpawner::pruneStaleBricks(%cutoff)
{
	for (%i = $IDR::Grid::BrickSet.getCount() - 1; %i >= 0; %i--)
	{
		%brick = $IDR::Grid::BrickSet.getObject(%i);
		if (%brick.arclen >= %cutoff)
			continue;
		BrickGrid::forgetCell(%brick.gx, %brick.gy);
		$IDR::Grid::BrickSet.remove(%brick);
		%brick.delete();
	}
}

// Only ever called on full gamemode reset/server shutdown, never mid-race.
function IDRBrickSpawner::shutdown()
{
	if (isObject($IDR::Grid::BrickSet))
		$IDR::Grid::BrickSet.deleteAll();
}
