//-----------------------------------------------------------------------------
// IDRQuota: makes objects and schedules with no current quota object.
//
// The base game gives each new object and each new schedule the current quota
// object. An event (for example, the touch of the Start Racing portal) sets it.
// Then the object counts toward the quota of the player that caused the event,
// and an event cancel (for example, Cancel All Events) removes the schedule.
// GameConnection::createPlayer in the base game makes its objects with no quota
// object. Use the same pattern:
//
//   %old = IDRQuota::suspend();
//   %obj = new WheeledVehicle() { ... };
//   IDRQuota::restore(%old);
//
// Measured 2026-11-28: when the portal starts a Start Racing wait, restore()
// does not take effect there (see IDRStartWait::armFailSafe).
//-----------------------------------------------------------------------------

// Clears the current quota object. Returns it, for restore().
function IDRQuota::suspend()
{
	%old = getCurrentQuotaObject();
	if (isObject(%old))
		clearCurrentQuotaObject();
	return %old;
}

// Sets the quota object that suspend() returned again.
function IDRQuota::restore(%old)
{
	if (isObject(%old))
		setCurrentQuotaObject(%old);
}
