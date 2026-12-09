//-----------------------------------------------------------------------------
// Infinite Death Race config: ammo piles (scripts/gameplay/ammo_pile.cs).
//
// main.cs loads this file. All values apply when the code next reads them. Piles
// that exist keep their position, name distance and lifetime.
//-----------------------------------------------------------------------------

//=============================================================================
// Amounts that one pile gives
//=============================================================================
// Rounds of reserve ammo for each AEBase ammo type, by the name of the ammo
// datablock. 0 = the pile does not give this type. The values are one AEBase
// refill of the type, but half a refill for the two explosive types. A pile never
// fills a type above its AEMax.
$IDR::AmmoPile::Rounds["AE_SuperLightPAmmoItem"] = 68;  // .22 Long Rifle
$IDR::AmmoPile::Rounds["AE_LightPAmmoItem"] = 60;       // 9x19mm Parabellum
$IDR::AmmoPile::Rounds["AE_MediumPAmmoItem"] = 48;      // .45 ACP
$IDR::AmmoPile::Rounds["AE_HeavyPAmmoItem"] = 12;       // .357 Magnum
$IDR::AmmoPile::Rounds["AE_PDRAmmoItem"] = 60;          // 5.7x28mm Defense
$IDR::AmmoPile::Rounds["AE_LightRAmmoItem"] = 60;       // 5.56x45mm NATO
$IDR::AmmoPile::Rounds["AE_HeavyRAmmoItem"] = 60;       // 7.62x39mm Medium
$IDR::AmmoPile::Rounds["AE_HeavierRAmmoItem"] = 30;     // 7.62x51mm Heavy
$IDR::AmmoPile::Rounds["AE_HeavySRAmmoItem"] = 16;      // .408 Cheyenne Tactical
$IDR::AmmoPile::Rounds["AE_HeavierSRAmmoItem"] = 8;     // .50 Caliber BMG
$IDR::AmmoPile::Rounds["AE_LightSAmmoItem"] = 12;       // 12 Gauge Shotgun
$IDR::AmmoPile::Rounds["AE_HeavySAmmoItem"] = 6;        // 23x75mmR Heavy Shotgun
$IDR::AmmoPile::Rounds["AE_GrenadeLAmmoItem"] = 2;      // 40mm Grenade
$IDR::AmmoPile::Rounds["AE_RocketLAmmoItem"] = 1;       // Rocket
$IDR::AmmoPile::Rounds["AE_TaserAmmoItem"] = 2;         // Taser
// For an ammo type with no Rounds line: this number of AEBase refills.
$IDR::AmmoPile::DefaultRefills = 1;
// Charges for each grenade that the player carries, up to the limit of the
// grenade. 0 = none.
$IDR::AmmoPile::GrenadeCharges = 1;

//=============================================================================
// Piles on the track
//=============================================================================
$IDR::AmmoPile::TrackEnabled = 1;
// The distance along the road from one pile to the next, a random value in this
// range. A jeep at full throttle makes 30 units per second. A section with an
// obstacle gets no pile, so some distances are longer.
$IDR::AmmoPile::SpacingMin = 150;
$IDR::AmmoPile::SpacingMax = 300;
$IDR::AmmoPile::EdgeMargin = 4;          // keep a pile at least this far inside the road edge
$IDR::AmmoPile::ObstacleClearance = 3;   // no pile this near to a spike, obstacle ramp or hole
$IDR::AmmoPile::HeightAboveRoad = 0.2;

//=============================================================================
// Pickup from a vehicle
//=============================================================================
$IDR::AmmoPile::PollMS = 100;
// A vehicle touches a pile if the pile is this near to the box of the vehicle.
$IDR::AmmoPile::TouchRadius = 1.0;

//=============================================================================
// Drop on death (players, bots and vehicles)
//=============================================================================
$IDR::AmmoPile::DropOnDeath = 1;         // players and bots. 0 = no drop (also no AEBase ammo drop)
$IDR::AmmoPile::DropOnVehicleDeath = 1;  // a destroyed vehicle of the minigame
// A drop is a static pile on the brick under the body or the vehicle. No brick
// under it (water or ground) = no drop.
$IDR::AmmoPile::DropLifetimeMS = 20000;  // a drop fades out and disappears after this time. 0 = it stays until its road is removed

//=============================================================================
// Display
//=============================================================================
// View distance of the name "Ammo Pile". Only a pile on a brick (wrench item) has
// a name.
$IDR::AmmoPile::NameDistance = 15;
