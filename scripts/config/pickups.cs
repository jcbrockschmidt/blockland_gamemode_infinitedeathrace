//-----------------------------------------------------------------------------
// Infinite Death Race config: the pickups that all kinds share
// (scripts/gameplay/pickups.cs). The kinds are "AmmoPile", "Health", "Repair" and "Gun".
// The amounts of each kind are in ammo.cs, health.cs and repair.cs.
//
// main.cs loads this file. All values apply when the code next reads them.
// Pickups that exist keep their position, scale, name distance and lifetime.
//=============================================================================

//=============================================================================
// Pickups on the track
//=============================================================================
// The spawn rate of each kind: the distance along the road from one pickup of
// the kind to the next, a random value from Min to Max. A jeep at full throttle
// makes 30 units per second. A section with an obstacle gets no pickup, so some
// distances are longer. A smaller distance = more pickups. Ammo piles are 3 times
// as common as health and repair pickups, which are equal.
// Enabled 0 = this kind does not appear on the track (it can still drop).
$IDR::Pickup::TrackEnabled["AmmoPile"] = 1;
$IDR::Pickup::SpacingMin["AmmoPile"] = 150;
$IDR::Pickup::SpacingMax["AmmoPile"] = 300;

$IDR::Pickup::TrackEnabled["Health"] = 1;
$IDR::Pickup::SpacingMin["Health"] = 450;
$IDR::Pickup::SpacingMax["Health"] = 900;

$IDR::Pickup::TrackEnabled["Repair"] = 1;
$IDR::Pickup::SpacingMin["Repair"] = 450;
$IDR::Pickup::SpacingMax["Repair"] = 900;

// A gun pickup is a random gun of the shop list.
$IDR::Pickup::TrackEnabled["Gun"] = 1;
$IDR::Pickup::SpacingMin["Gun"] = 450;
$IDR::Pickup::SpacingMax["Gun"] = 900;

$IDR::Pickup::EdgeMargin = 4;         // keep a pickup at least this far inside the road edge
$IDR::Pickup::ObstacleClearance = 3;   // no pickup this near to a spike, obstacle ramp or hole
$IDR::Pickup::HeightAboveRoad = 0.2;

//=============================================================================
// Pickup from a vehicle
//=============================================================================
$IDR::Pickup::PollMS = 100;
// A vehicle touches a pickup if the pickup is this near to the box of the vehicle.
$IDR::Pickup::TouchRadius = 1.0;

//=============================================================================
// Drop on death (players, bots and vehicles)
//=============================================================================
// The chance (0 to 100) that a body or a vehicle drops a pickup when it dies or
// is destroyed. 0 = no drop. A player body drops no AEBase ammo, also at 0.
$IDR::Pickup::DropChanceDeath = 100;    // players and bots
$IDR::Pickup::DropChanceVehicle = 100;  // a destroyed vehicle of the minigame
// What a drop is: a random kind. The chance of a kind is its weight divided by
// the sum of the three weights (3 + 1 + 1 = 5: ammo 60%, health 20%, repair 20%).
// A weight of 0 = this kind is never dropped.
$IDR::Pickup::DropWeight["AmmoPile"] = 3;
$IDR::Pickup::DropWeight["Health"] = 1;
$IDR::Pickup::DropWeight["Repair"] = 1;
$IDR::Pickup::DropWeight["Gun"] = 0;
// A drop is a static pickup on the brick under the body or the vehicle. No brick
// under it (water or ground) = no drop.
// A drop stays until a player takes it, or until the road under it is removed (a
// road prune or a reset). A number of milliseconds more than 0 = it also fades out
// and disappears after this time.
$IDR::Pickup::DropLifetimeMS = 0;

//=============================================================================
// Display
//=============================================================================
// View distance of the name of a pickup. Only a pickup on a brick (wrench item)
// has a name.
$IDR::Pickup::NameDistance = 15;
