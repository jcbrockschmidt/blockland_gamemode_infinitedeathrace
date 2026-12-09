//-----------------------------------------------------------------------------
// IDRBrickSpawner: the last part of the road pipeline. This is the only road
// file that calls new fxDTSBrick().
// It spawns and deletes real Blockland bricks. In the prototype,
// prototype/brick_placer.py takes this role and only draws colored polygons.
//
// The spawned bricks are public bricks: no player owns them. Before .plant(),
// the spawner adds each brick to the BrickGroup_888888 group of the base game
// (a child of mainBrickGroup, which mission load creates). It checks the
// documented error codes of .plant(), and then calls .setTrusted(1). It also
// sets the retail fields in the client=888888 style (see
// Blockland Archive/Add-ons/Retail/GameMode_EndlessMining and
// Gamemode_Crumbling_Arena).
//
// A ramp cell has two bricks: a square road brick, and a ramp brick on top of
// it. The set and the grid cache hold only the road brick. The road brick owns
// its ramp in the .rampBrick field. In the same way, each road brick under a
// bump, a spike or an obstacle ramp records that object in its .onTop[] fields
// (see obstacle_bumps.cs, obstacle_spikes.cs and obstacle_ramp.cs). Thus, delete
// a road brick only with IDRBrickSpawner::deleteRoadBrick.
//
// $IDR::Grid::BrickSet tracks the road bricks. It must be a SimSet: a brick can
// be in only one SimGroup, and that is the ownership group. Thus,
// /clearallbricks from an admin also deletes the road. The engine automatically
// removes deleted bricks from the set.
//
// Every spawned brick has these dynamic fields: .gx/.gy/.shape/.branchId/
// .arclen/.obstacleHandle/.classified/.isSpawned. Because of them,
// brick_grid.cs can use a spawned brick and an unspawned IDRPendingCell in the
// same way. Both go through the same $IDR::Grid::CellObj cache (see the module
// comment of brick_grid.cs). The fields also let pruneQueued (below) work
// without a separate list of spawned cells that must stay synchronized.
//-----------------------------------------------------------------------------

function IDRBrickSpawner::init()
{
	$IDR::Grid::BrickSet = new SimSet();
	// Debug counters. Every IDRPipeline::init(), also on a reset, sets them to
	// 0. The summary lines of IDRPipeline::init() and
	// advance() print them.
	$IDR::Debug::SpawnSuccessCount = 0;
	$IDR::Debug::SpawnFailureCount = 0;
}

// Returns the axis-angle rotation for a brick angleID (0-3). It builds the
// rotation exactly as the save loader of the base game does
// (ServerLoadSaveFile_Tick). The values: 0 = identity, 1 = "0 0 1 pi/2", 2 =
// "0 0 1 pi", 3 = "0 0 -1 pi/2". The effect of each angleID on a specific
// brick model (the cut wedge corner, the climb direction of a ramp) is
// measured, not derived. See WedgeAngleID/RampAngleID in config/bricks.cs.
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

// Spawns the real brick or bricks for a resolved grid cell (classified, with
// obstacle changes applied). Returns the road brick, or 0 if its plant failed.
// In that case, the caller must forget the cell fully (see resolveAndSpawn in
// brick_grid.cs).
function IDRBrickSpawner::spawnCell(%gx, %gy, %shape, %colorId, %branchId, %arclen, %obstacleHandle)
{
	%worldX = (%gx + 0.5) * $IDR::Grid::BrickSize;
	%worldY = (%gy + 0.5) * $IDR::Grid::BrickSize;
	%position = %worldX SPC %worldY SPC $IDR::Grid::BaseZ;

	if (%shape $= "square" || %shape $= "ramp")
	{
		%dataBlock = $IDR::Brick::SquareDatablock;
		%angleID = 0;
	}
	else
	{
		// "corner_cut_bl" / "_tl" / "_tr" / "_br"
		%cut = strReplace(%shape, "corner_cut_", "");
		%dataBlock = $IDR::Brick::WedgeDatablock;
		%angleID = $IDR::Brick::WedgeAngleID[%cut];
	}

	%brick = IDRBrickSpawner::plantBrick(%dataBlock, %position, %angleID, %colorId, $IDR::Brick::PrintName);
	if (!%brick)
		return 0;
	$IDR::Grid::BrickSet.add(%brick);

	if (%shape $= "ramp")
	{
		// If this plant fails, the road brick stays, without a ramp.
		%rampPosition = %worldX SPC %worldY SPC $IDR::Grid::RampZ;
		%brick.rampBrick = IDRBrickSpawner::plantBrick($IDR::Brick::RampDatablock, %rampPosition,
			$IDR::Brick::RampAngleID["S"], $IDR::Brick::RampColorID, $IDR::Brick::RampPrintName);
	}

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

// Plants one public brick at %position (the center of the brick). Returns the
// brick, or 0 if the plant failed.
function IDRBrickSpawner::plantBrick(%dataBlock, %position, %angleID, %colorId, %printName)
{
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
	// First add the brick to the ownership group, then call plant(). The save
	// loader of the base game uses the same sequence.
	BrickGroup_888888.add(%brick);

	// angleID alone does NOT rotate a brick (confirmed live 2026-11-27): every
	// wedge that spawned with only angleID set had getAngleID()=0 and the
	// transform "... 1 0 0 0". The save loader of the base game
	// (ServerLoadSaveFile_Tick in the decompiled allGameScripts.cs) sets
	// angleID AND calls setTransform() with the related Z rotation before
	// plant(). This code does the same.
	%brick.setTransform(%position SPC IDRBrickSpawner::angleRotation(%angleID));

	%error = %brick.plant();
	if (%error)
	{
		// 1=overlap 2=float 3=stuck 4=unstable 5=buried 6=toofar 7=tooloud 8=limit
		error("IDRBrickSpawner: plant() failed at" SPC %position SPC "datablock" SPC %dataBlock SPC "error code" SPC %error);
		$IDR::Debug::SpawnFailureCount++;
		%brick.delete();
		return 0;
	}
	%brick.setTrusted(1);
	%brick.setPrint($printNameTable[%printName]);
	$IDR::Debug::SpawnSuccessCount++;
	return %brick;
}

// Records that %object is on top of road brick %brick. The object is a bump (an
// IDRBump, see obstacle_bumps.cs), a spike brick (see obstacle_spikes.cs) or an
// obstacle ramp brick (see obstacle_ramp.cs). One road brick can be under more
// than one object.
function IDRBrickSpawner::attachOnTop(%brick, %object)
{
	if (!isObject(%brick))
		return;
	%brick.onTop[%brick.onTopCount + 0] = %object;
	%brick.onTopCount++;
}

// Deletes a road brick, and its ramp if it has one. It also deletes each full
// object that is on top of it (a spike, a ramp, or all 4 quarters of a bump), so
// that nothing floats. If %animate is true, each brick plays the break
// animation (killBrick: debris and sound) and does not vanish at once. Only the
// gradual prune uses this.
function IDRBrickSpawner::deleteRoadBrick(%brick, %animate)
{
	if (isObject(%brick.rampBrick))
		IDRBrickSpawner::removeBrick(%brick.rampBrick, %animate);
	for (%i = 0; %i < %brick.onTopCount; %i++)
		if (isObject(%brick.onTop[%i]))
			IDRBrickSpawner::removeBrick(%brick.onTop[%i], %animate);
	$IDR::Grid::BrickSet.remove(%brick);
	IDRBrickSpawner::removeBrick(%brick, %animate);
}

function IDRBrickSpawner::removeBrick(%brick, %animate)
{
	// onTop can also hold non-brick objects (for example, a hole marker).
	if (%animate && %brick.getClassName() $= "fxDTSBrick")
		%brick.killBrick();
	else
		%brick.delete();
}

// The stale-brick queue: bricks that are behind the prune target, sorted by
// arclen (oldest first). $IDR::Prune::Q[head..tail-1] holds the brick ids.
function IDRBrickSpawner::clearStaleQueue()
{
	$IDR::Prune::QHead = 0;
	$IDR::Prune::QTail = 0;
}

function IDRBrickSpawner::staleQueueCount()
{
	return $IDR::Prune::QTail - $IDR::Prune::QHead;
}

// One scan of all spawned bricks. Fills the queue with each brick whose arclen
// is less than %limit, sorted by arclen (a bucket sort with buckets of
// $IDR::Prune::BucketArclen). Bricks inside one bucket have no order.
function IDRBrickSpawner::queueStale(%limit)
{
	IDRBrickSpawner::clearStaleQueue();
	%size = $IDR::Prune::BucketArclen;
	%min = 1000000;
	%max = -1000000;
	for (%i = $IDR::Grid::BrickSet.getCount() - 1; %i >= 0; %i--)
	{
		%brick = $IDR::Grid::BrickSet.getObject(%i);
		if (%brick.arclen >= %limit)
			continue;
		%k = mFloor(%brick.arclen / %size);
		%min = getMin(%min, %k);
		%max = getMax(%max, %k);
		$IDR::Prune::B[%k] = $IDR::Prune::B[%k] SPC %brick;
	}
	for (%k = %min; %k <= %max; %k++)
	{
		%list = $IDR::Prune::B[%k];
		$IDR::Prune::B[%k] = "";
		%n = getWordCount(%list);
		for (%j = 0; %j < %n; %j++)
		{
			$IDR::Prune::Q[$IDR::Prune::QTail] = getWord(%list, %j);
			$IDR::Prune::QTail++;
		}
	}
}

// Deletes the queued bricks with an arclen less than %cutoff, oldest first.
// Stops at the first brick that is not behind the cutoff. A brick that
// something else deleted in the meantime is skipped.
function IDRBrickSpawner::pruneQueued(%cutoff)
{
	while ($IDR::Prune::QHead < $IDR::Prune::QTail)
	{
		%brick = $IDR::Prune::Q[$IDR::Prune::QHead];
		if (isObject(%brick) && $IDR::Grid::BrickSet.isMember(%brick))
		{
			if (%brick.arclen >= %cutoff)
				return;
			BrickGrid::forgetCell(%brick.gx, %brick.gy);
			IDRBrickSpawner::deleteRoadBrick(%brick, $IDR::Prune::BreakAnimation);
		}
		$IDR::Prune::Q[$IDR::Prune::QHead] = "";
		$IDR::Prune::QHead++;
	}
}

// Only a full gamemode reset or a server shutdown calls this, never an active
// race.
function IDRBrickSpawner::shutdown()
{
	if (!isObject($IDR::Grid::BrickSet))
		return;
	for (%i = $IDR::Grid::BrickSet.getCount() - 1; %i >= 0; %i--)
		IDRBrickSpawner::deleteRoadBrick($IDR::Grid::BrickSet.getObject(%i));
	// init() makes a new set.
	$IDR::Grid::BrickSet.delete();
}
