//-----------------------------------------------------------------------------
// Infinite Death Race config: ammo piles (scripts/gameplay/ammo_pile.cs).
//
// main.cs loads this file. All values apply when the code next reads them. The
// spawn rate, the drop rate and the other values that all pickups share are in
// pickups.cs.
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
