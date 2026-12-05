//-----------------------------------------------------------------------------
// Infinite Death Race config: loadouts and item drops (scripts/spawn_room/
// loadout.cs, scripts/gameplay/item_drops.cs).
//
// main.cs loads this file. All values apply at once.
//-----------------------------------------------------------------------------

//=============================================================================
// Item drops (scripts/gameplay/item_drops.cs)
//=============================================================================
// On the track, a drop gives the item to a player whom the dropper looks at, if
// that player is within this distance (world units) and has a free slot.
$IDR::Drop::GiveDistance = 10;
