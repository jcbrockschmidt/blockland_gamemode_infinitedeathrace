//-----------------------------------------------------------------------------
// IDRPendingWork: a counter of incomplete work items, with a callback. The
// callback runs once, when the counter is sealed and is zero.
//
// It is generic: it knows nothing about bricks or checkpoints. A producer calls
// hold() once for each item that it starts, and release() once for each item
// that it completes. The owner calls seal() when nobody can add more items. The
// callback must be a PLAIN global function name, because call() with a
// "Namespace::Function" string is not reliable here (see the header comment of
// road_generation/path/chain.cs). The code calls it as %callbackFn(%token). The owner reads its own data from the
// fields that it put on the token.
//
// $IDR::Pipeline::WorkGroup contains every live token. It is a SimGroup, so it
// owns the tokens: a reset deletes all of them at once with deleteAll().
//
// The constructor and IDRPendingWorkInitGroup are intentionally PLAIN
// functions. Do not call an IDRPendingWork::* function before the first object
// of that class exists. Such a call makes the engine cache the method table of
// the namespace before the engine links the table to ScriptObject. After that,
// SimObject methods (delete, schedule, ...) give "Unknown command" on every
// token. Measured live 2026-11-27 with an isolated test. Any later function
// definition (exec/eval) builds the cache again, which hides the bug.
//-----------------------------------------------------------------------------

function IDRPendingWorkInitGroup()
{
	if (!isObject($IDR::Pipeline::WorkGroup))
		$IDR::Pipeline::WorkGroup = new SimGroup();
}

function IDRPendingWork(%callbackFn)
{
	IDRPendingWorkInitGroup();
	%token = new ScriptObject()
	{
		class = "IDRPendingWork";
		callbackFn = %callbackFn;
		count = 0;
		sealed = 0;
		done = 0;
	};
	$IDR::Pipeline::WorkGroup.add(%token);
	return %token;
}

function IDRPendingWork::hold(%this)
{
	%this.count++;
}

function IDRPendingWork::release(%this)
{
	%this.count--;
	if (%this.count < 0)
	{
		error("IDRPendingWork: release() without hold() on" SPC %this SPC "-- clamping to 0.");
		%this.count = 0;
	}
	%this.tryFinish();
}

function IDRPendingWork::seal(%this)
{
	%this.sealed = 1;
	%this.tryFinish();
}

// It is safe to delete the token here. The loops that cause a release() iterate
// through cells and samples, never through tokens.
function IDRPendingWork::tryFinish(%this)
{
	if (%this.done || !%this.sealed || %this.count > 0)
		return;
	%this.done = 1;
	call(%this.callbackFn, %this);
	%this.delete();
}
