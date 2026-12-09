//-----------------------------------------------------------------------------
// Infinite Death Race config: gun pickups (scripts/gameplay/gun_pickup.cs).
//
// main.cs loads this file. All values apply when the code next reads them.
// The spawn rate and the drop rate of the guns are in pickups.cs. A gun pickup
// is the item of a random gun of the shop list (no grenades). The chance of
// each gun is the same as for a gunner bot (see $IDR::Gunner::PriceOffset).
//-----------------------------------------------------------------------------

// The size of the pickup. 1.5 = one and a half times as large as the normal gun item.
$IDR::Gun::Scale = 1.5;
// The code puts the lowest point of the model box at the height of the road
// ($IDR::Pickup::HeightAboveRoad). This value is only the start height before
// that fit. Do not change it, unless the fit does not work.
$IDR::Gun::HeightOffset = 0.5;
// A gun that a player drops, or that a player or a bot drops at death, is a pickup
// on the track. The pickup is placed this far from the body. Nobody can take it for
// DropDelayMS, so that its owner does not take it back at once.
$IDR::Gun::DropOffset = 1.5;
$IDR::Gun::DropDelayMS = 1000;
// Items that are never dropped: a player cannot drop them on the track (they
// stay in the inventory), and a body or a bot that dies does not drop them. A
// space separates the item datablock names.
$IDR::Gun::NoDrop = "hammerItem swordItem spearItem";
// The sound for the player who takes a gun.
$IDR::Gun::PickupSound = "itemPickup";
