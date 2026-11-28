//-----------------------------------------------------------------------------
// IDRObstacle -- base "class" for track obstacle types. Direct port of
// prototype/obstacles/base.py's Obstacle.
//
// An obstacle occupies a contiguous run of control-node edges along one
// chain -- how many, chosen once per instance from [minSections,
// maxSections]. See obstacle_generator.cs for how instances get placed onto
// edges; this file only defines what an obstacle type *is*.
//
// Dispatch note: every instance uses the SAME class="IDRObstacle" -- there
// is deliberately no per-type "class"/"superClass" namespace-inheritance
// chain here. That mechanism isn't confirmed anywhere in this project's
// reference material, and every real add-on's ScriptObject "class" usage
// found during research (e.g. Blockland Archive/temp/zamb's Node/NodeGroup)
// uses a single flat class with no inheritance -- so this port doesn't
// depend on it either. Instead, modifyBricks() below dispatches by
// isFunction()+call() on a plain, type-named global function -- a
// confirmed, documented TorqueScript idiom (see TORQUESCRIPT_GUIDE.md's
// note on isFunction()-gated dynamic dispatch, and the real example at
// Blockland Archive/Add-ons/Pre-v9/Bots/AddOn_SpaceBots.cs:
// call("SBotBehaviour" @ %string, %this, %obj, %i)). Only Gap defines one
// (see obstacle_gap.cs); Holes/Bumps/Pillars are pure data and simply have
// no matching function, so the call is skipped -- zero per-type boilerplate
// needed for them.
//
// edgesSeenCount/memberCells below are bookkeeping OWNED AND DRIVEN by
// brick_grid.cs (this file only reserves the storage) -- see
// BrickGrid::placeAndTagSample / runPendingObstacleManipulations. This
// mirrors the prototype exactly: Obstacle itself never tracks "have all my
// edges been seen yet" in obstacles/base.py either -- BrickLayer's
// _ObstacleStaging does.
//-----------------------------------------------------------------------------

// Constructor. A PLAIN function, not IDRObstacle::create: calling any
// IDRObstacle::* function before the first IDRObstacle object exists makes
// the engine cache the namespace's method table before it is linked to
// ScriptObject, so %obstacle.delete() later fails with "Unknown command
// delete" (the 2026-11-27 open bug in brick_grid.cs; root cause measured
// live with an isolated probe, see util/pending_work.cs).
function IDRObstacle(%typeName, %sections)
{
	%obstacle = new ScriptObject()
	{
		class = "IDRObstacle";
		typeName = %typeName;
		sections = %sections;
		minSections = $IDR::Obstacle::MinSections[%typeName];
		maxSections = $IDR::Obstacle::MaxSections[%typeName];
		chance = $IDR::Obstacle::Chance[%typeName];
		colorID = $IDR::Obstacle::ColorID[%typeName];
		modifiesBricks = $IDR::Obstacle::ModifiesBricks[%typeName];

		edgesSeenCount = 0;
	};
	%obstacle.memberCells = new SimSet();
	return %obstacle;
}

// Called once per obstacle instance, after every brick belonging to it has
// been placed *and* had its shape classified, but before any of them are
// ever spawned as real bricks -- gives an obstacle type a chance to alter
// the grid (delete cells, change a cell's shape, ...) before it's ever
// shown. %cells is a SimSet of {gx;gy;} coordinate markers (see
// brick_grid.cs's BrickGrid::tagObstacleCell) -- mutate the grid only
// through its narrow public interface (BrickGrid::removeCell/setRamp/
// shapeOf/isPresent), never by reaching into its internal state.
//
// Default (no matching IDRObstacleModifyBricks_<TypeName> function): no-op.
// Most obstacle types don't need this.
function IDRObstacle::modifyBricks(%this, %cells)
{
	%fnName = "IDRObstacleModifyBricks_" @ %this.typeName;
	if (isFunction(%fnName))
		call(%fnName, %this, %cells);
}

function IDRObstacle::onRemove(%this)
{
	// Membership-only -- brick_grid.cs owns the coordinate-marker objects
	// themselves; this set never deletes them.
	if (isObject(%this.memberCells))
		%this.memberCells.delete();
}
