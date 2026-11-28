//-----------------------------------------------------------------------------
// IDRPendingWork -- a counter of outstanding work items with a callback that
// runs once, when the counter is sealed and has dropped to zero.
//
// Generic: it knows nothing about bricks or checkpoints. Producers call
// hold() once per item they start and release() once per item they finish.
// The owner calls seal() when no more items can be added. The callback is a
// PLAIN global function name (call() with a "Namespace::Function" string is
// not reliable here -- see the memory notes), called as %callbackFn(%token).
// The owner reads its own data back from fields it put on the token.
//
// Every live token is in $IDR::Pipeline::WorkGroup (a SimGroup, so it owns
// them): a reset deletes them all at once with deleteAll().
//
// The constructor and IDRPendingWorkInitGroup are PLAIN functions on
// purpose. Calling any IDRPendingWork::* function before the first object
// of that class exists makes the engine cache the namespace's method table
// before it is linked to ScriptObject, and from then on SimObject methods
// (delete, schedule, ...) are "Unknown command" on every token. Measured
// live 2026-11-27 with an isolated probe; any later function definition
// (exec/eval) rebuilds the cache, which hides the bug.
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

// Deleting the token here is safe: the loops that cause a release() iterate
// cells and samples, never tokens.
function IDRPendingWork::tryFinish(%this)
{
	if (%this.done || !%this.sealed || %this.count > 0)
		return;
	%this.done = 1;
	call(%this.callbackFn, %this);
	%this.delete();
}
