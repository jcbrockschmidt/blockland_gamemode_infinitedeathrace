//-----------------------------------------------------------------------------
// Infinite Death Race config: health pickups (scripts/gameplay/health_pickup.cs)
// and vehicle repair pickups (scripts/gameplay/repair_pickup.cs).
//
// main.cs loads this file. All values apply when the code next reads them.
// The spawn rates and the drop rates of these items are in pickups.cs.
//-----------------------------------------------------------------------------

//=============================================================================
// Health pickup (the "Plus" model of Item_HealthPickups)
//=============================================================================
// Health points that one pickup gives to each player who takes it (alone, or
// with the other players in the same vehicle). A player never goes above the
// maximum health.
$IDR::Health::Amount = 25;
// The size of the pickup. 2 = twice as large as in Item_HealthPickups.
$IDR::Health::Scale = 2;
// The white flash of the screen of a healed player: 0 = none, 1 = a full white
// screen (the flash of a bomb is about 0.5 to 1). It fades out by itself.
$IDR::Health::WhiteOut = 0.3;

//=============================================================================
// Vehicle repair pickup (the wrench)
//=============================================================================
// The part of the maximum health of the vehicle that one pickup gives back, in
// percent. A vehicle never goes above its maximum health.
$IDR::Repair::Percent = 50;
// The size of the pickup. 2 = twice as large as the normal wrench item.
$IDR::Repair::Scale = 2;
// The size of the wrench effect (sparks) at a repaired vehicle.
$IDR::Repair::EffectScale = 2;
