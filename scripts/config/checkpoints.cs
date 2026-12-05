//-----------------------------------------------------------------------------
// Infinite Death Race config: checkpoints.
//
// main.cs loads this file.
//-----------------------------------------------------------------------------

//=============================================================================
// Checkpoints (scripts/progress/): generation depends on player progress
//=============================================================================
// Each track section (for each road chain) has one invisible box, fitted to the
// road of the section. For the padding, see scripts/progress/section_volume.cs.
$IDR::Checkpoint::PollMS = 100;    // time between tests of the player positions
// Extra space around the road on every side. It must be at least one brick cell
// DIAGONAL (4 * sqrt(2) = 5.66). One sample point anywhere in a cell fills the
// cell, so the far corner of the cell can be that far from the point. With this
// padding, every brick is fully inside the box of the section whose sample
// filled it. Measured 2026-11-27: with 5.0, 1 corner of 1511 bricks was outside
// by 0.13 units.
$IDR::Checkpoint::Padding = 6.0;
$IDR::Checkpoint::Height = 40.0;   // top of the box, above the road surface (includes jumps)
$IDR::Checkpoint::Below = 5.0;     // bottom of the box, below world z = 0
// Stall guard (IDRPipeline::topUp): after an advance, if fewer than MinLive
// checkpoints can trigger, run extra iterations (MaxTopUp at most) until a
// sufficient number are armed. Usually, no extra iterations are necessary. The
// guard is important near a fork merge, whose bricks wait for more iterations.
$IDR::Checkpoint::MinLive = 1;
$IDR::Checkpoint::MaxTopUp = 20;
