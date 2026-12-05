//-----------------------------------------------------------------------------
// Infinite Death Race config: loadouts and item drops (scripts/spawn_room/
// loadout.cs, scripts/gameplay/item_drops.cs).
//
// main.cs loads this file. $IDR::Loadout::NewPlayer applies to save data that
// the server loads or resets after the change. The other values apply at once.
//-----------------------------------------------------------------------------

//=============================================================================
// Loadout of a new player (scripts/persistence/player_data.cs)
//=============================================================================
// The items that a new player spawns with, in the format of the save field
// "loadout" (see scripts/spawn_room/loadout.cs). Each item must be for sale, and
// the player must own it. Thus, use free items (a price of 0).
$IDR::Loadout::NewPlayer = "RPX_berettaItem:1";

//=============================================================================
// Item drops (scripts/gameplay/item_drops.cs)
//=============================================================================
// On the track, a drop gives the item to a player whom the dropper looks at, if
// that player is within this distance (world units) and has a free slot.
$IDR::Drop::GiveDistance = 10;
