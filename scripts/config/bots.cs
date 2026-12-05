//-----------------------------------------------------------------------------
// Infinite Death Race config: AI drivers and bots on foot.
//
// main.cs loads this file.
//-----------------------------------------------------------------------------

//=============================================================================
// Bots (scripts/gameplay/bots.cs): AI drivers in jeeps
//=============================================================================
// Bots are not players. They are not minigame members, and the checkpoints do
// not track them. Thus, a bot never advances the track.
//
// The number of bots that are alive at the same time. When a bot dies, a new
// bot spawns (after the stagger time). A bot that falls behind is not removed:
// it can catch up. A bot that is stuck dies (see StuckMS).
$IDR::Bot::Count = 10;
// The spawn position of a new bot: this distance (along the road) AHEAD of a
// racer. Each spawn selects the racer who has the fewest bots ahead. Thus, a
// new bot can be between the front racer and the racers behind. If no racer is
// on the main road, the leader (the start of the furthest-reached section)
// replaces the racer.
$IDR::Bot::SpawnAhead = 200.0;
// A random value from -SpawnSpread to +SpawnSpread is added to SpawnAhead for
// each spawn. Without it, all bots spawn at the same node while the racer
// does not move.
$IDR::Bot::SpawnSpread = 60.0;
// No bot spawns near a racer, so that it does not cause a sudden collision. The
// distances are along the road, in front of and behind each racer. ClearBehind
// is also the minimum straight (horizontal) distance, for a racer who is not on
// the main road. A jeep at full throttle makes 30 units per second.
$IDR::Bot::ClearAhead = 100.0;
$IDR::Bot::ClearBehind = 50.0;
// The most racers that one spawn tries, if no point is free for the first one.
$IDR::Bot::SpawnTries = 3;
// A bot more than this distance (along the road) AHEAD of the leader is deleted,
// and a new bot spawns at SpawnAhead again. This occurs when no player moves
// forward (for example, the leader died). It must be more than
// SpawnAhead + SpawnSpread, else a new bot can be deleted immediately
// (IDRBots::init writes an error if it is not).
$IDR::Bot::DespawnAhead = 500.0;
// A bot, or a bot jeep, that stays within StuckDistance of one point for StuckMS
// milliseconds is stuck: the bot dies, and the jeep blows up. A bot that waits
// for road that is not ready is not stuck.
$IDR::Bot::StuckMS = 30000;
$IDR::Bot::StuckDistance = 4.0;
// The health of a new bot jeep, as a fraction (0 to 1) of the full health of
// the vehicle datablock.
$IDR::Bot::VehicleHealthFraction = 0.2;
// How long an abandoned jeep (its bot died or left it) stays, in milliseconds,
// if no player gets in it. It does not count toward $IDR::Bot::Count.
$IDR::Bot::VehicleLingerMS = 10000;
// A bot whose jeep is destroyed hops out and continues on foot (see bots.cs).
// Throttle of a bot on foot, 0.0 to 1.0.
$IDR::Bot::FootMoveSpeed = 1.0;
// The hop: the bot starts this far above the position of the jeep, with this
// upward speed.
$IDR::Bot::BailHeight = 2.0;
$IDR::Bot::BailUpSpeed = 8.0;
// A bot that hopped out takes no damage for the burn time of the jeep plus this
// time, so that the explosions of the jeep do not kill it. Water still kills it.
$IDR::Bot::BailProtectExtraMS = 1000;
// The minimum time between two bot spawns, in milliseconds. Thus, bots do not
// all spawn at the same time.
$IDR::Bot::SpawnStaggerMS = 3000;

// Throttle of a bot, 0.0 to 1.0 (AIPlayer::setMoveSpeed). Measured 2026-11-28
// on the road from a standstill: 1.0 = 30 units/s (the same as a player at full
// throttle), 0.8 = 24 units/s. The jeep slows down only slowly when this value
// goes down while it moves.
$IDR::Bot::MoveSpeed = 0.7;
// Navigation: each bot drives to a random point in the next road segment (the
// road between two control nodes). When the bot is this near to the point, or
// has passed it, it selects a random point in the segment after that one.
$IDR::Bot::ReachDistance = 12.0;
// The random point is at most this fraction of (half road width - EdgeMargin)
// from the centerline.
$IDR::Bot::LateralFraction = 0.8;
$IDR::Bot::EdgeMargin = 4.0;
// AIPlayer move tolerance. Keep it less than ReachDistance, so that a bot
// selects its next point before the engine stops it at the current point.
$IDR::Bot::MoveTolerance = 3.0;
$IDR::Bot::ThinkMS = 200;                       // time between bot updates
$IDR::Bot::PlayerDatablock = "PlayerNoJet";     // body of a bot ("No-Jet Player")

//=============================================================================
// Gunners (scripts/gameplay/gunners.cs): hostile bots with a gun in bot jeeps
//=============================================================================
// The chance (0 to 1) that a new bot jeep has a gunner. 0 turns gunners off.
$IDR::Gunner::Chance = 0.3;
// The mount node of the jeep for the gunner: 0 is the driver, 1 is beside the
// driver, 2 is in the back.
$IDR::Gunner::Seat = 2;
// The gun is a random gun of the shop list (no grenades). The chance of each gun
// is in proportion to 1 / (price + PriceOffset). The offset gives a free gun a
// finite weight. A larger value makes the chances more equal. A smaller value
// makes cheap guns more frequent. It must be 1 or more. With 500, a free gun is
// 11 times as likely as a gun with a price of 5000.
$IDR::Gunner::PriceOffset = 500;
$IDR::Gunner::SightRange = 64;                  // world units
// The aim is not exact. The largest error on each axis, in world units, is
// AimError + AimErrorPerUnit * distance to the target. Larger values: more
// misses.
$IDR::Gunner::AimError = 0.3;
$IDR::Gunner::AimErrorPerUnit = 0.3;
// A new random error after this time.
$IDR::Gunner::AimErrorMS = 700;
// The time before the first shot at a new target.
$IDR::Gunner::ReactionMS = 800;
// The gunner holds the trigger for BurstMS, then waits for a random time from
// PauseMinMS to PauseMaxMS. An automatic gun fires for the full burst. Other guns
// fire once for each burst.
$IDR::Gunner::BurstMS = 400;
$IDR::Gunner::PauseMinMS = 1200;
$IDR::Gunner::PauseMaxMS = 2800;
$IDR::Gunner::ThinkMS = 100;                    // time between gunner updates

//=============================================================================
// Walkers (scripts/gameplay/walkers.cs): groups of bots on foot
//=============================================================================
// Walkers spawn with new road: one group for each SpacingMin to SpacingMax units
// (random) of main road. Larger values give fewer groups. A reset of the minigame
// applies a change to all of the road.
$IDR::Walker::SpacingMin = 250.0;
$IDR::Walker::SpacingMax = 400.0;
// A group gets no more walkers than this limit permits. 0 turns walkers off.
$IDR::Walker::MaxAlive = 24;
// The number of walkers in a group: a random number from GroupMin to GroupMax.
// All walkers of a group have the same shirt color.
$IDR::Walker::GroupMin = 1;
$IDR::Walker::GroupMax = 4;
// The chance (0 to 1) that a group is hostile: all its walkers hold the same
// weapon and attack players. Else it is passive: no items, and it never fights.
$IDR::Walker::HostileChance = 0.8;
// Item datablock names, separated by spaces. Each hostile group gets a random
// one. Add a name more than once to make it more frequent. The add-on of each
// item must be enabled.
$IDR::Walker::Weapons = "hammerItem swordItem spearItem RPX_berettaItem";
// A new group is at least this far inside the road edges.
$IDR::Walker::EdgeMargin = 4.0;
$IDR::Walker::MemberSpacing = 2.5;              // distance between group members at spawn
// Sight and range, in brick units (2 brick units = 1 world unit).
$IDR::Walker::SightRadius = 96;                 // sight of hostile walkers
$IDR::Walker::ShootRange = 96;                  // ranged weapons
// A walker with no target walks (chance 0 to 1, at each AI loop) or stands.
$IDR::Walker::WalkChance = 0.5;
$IDR::Walker::WalkSpeed = 0.4;                  // 0.0 to 1.0. A chase is always 1.0.
// A walker farther than this from every road segment centerline stands still.
$IDR::Walker::MaxReturnDistance = 60.0;
$IDR::Walker::UpdateMS = 500;                   // time between water and removal tests
