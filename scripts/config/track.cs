//-----------------------------------------------------------------------------
// Infinite Death Race config: the road centerline (sampling, generation window,
// chunks, width, heading limit, forks).
//
// main.cs loads this file.
//-----------------------------------------------------------------------------

//=============================================================================
// Sampling (fine curve points for brick placement, not control node spacing)
//=============================================================================
// StepLength must be at most HALF of the real brick size. The measured
// BrickSize for brick8Cube1Data is 4.0. If the distance between samples is
// more than half of the brick size, the samples miss cells on the outer side
// of curves. This leaves holes inside the road. The prototype uses 4.0 because
// its bricks are 16 wide (4 samples for each brick). A value of 4.0 here gives
// only 1 sample for each brick. Measured 2026-11-27 on the same road:
//   - at 4.0: 65 interior holes.
//   - at 2.0: no interior holes. Only 2 edge notches remain, at the start of
//     the road and at a branch junction.
$IDR::StepLength = 2.0;            // target distance in world units between fine curve samples
$IDR::MinSamplesPerChunk = 4;      // minimum number of samples for each chunk, also for very short chunks

//=============================================================================
// Generation window (controls the "infinite" behavior)
//=============================================================================
// GenerateAhead is the length of road that the generator makes at the start.
// After that, checkpoints add one generator iteration for each section that a
// player reaches. Thus, the road ahead of the leader stays about this long.
// The code measures this lead in sections, not in units.
$IDR::GenerateAhead = 1000;
// The trail: the code deletes road that is more than the trail length behind the
// leader (the start of the furthest-reached section). The trail length depends on
// the number of racers (IDRRacers::count): TrailBehindBase for 1 racer, plus
// TrailBehindPerRacer for each other racer, but at most TrailBehindMax. Racers
// spawn in the trail (see config/spawn.cs), so more racers need more road.
// Measured 2026-12-08: the prune keeps road to within 1 unit of the trail length.
// Spawn tests (2026-12-08, all bots hostile): 200 per racer gave no failed
// spawns up to 20 racers. 100 per racer with 20 racers gave some failed spawns
// (each waits Spawn::RetryMS), but the racers are closer together. The cap keeps
// the brick count down: a 4400 trail had about 25000 bricks.
$IDR::TrailBehindBase = 600;
$IDR::TrailBehindPerRacer = 100;
$IDR::TrailBehindMax = 3000;
// Gradual prune: the code does not delete the trail at once. A cutoff moves
// forward along the road, and everything behind it is deleted in order, oldest
// first. The cutoff speed (arclen per second) equals the smoothed speed of the
// leader. It is higher when the cutoff is far behind its target.
$IDR::Prune::BreakAnimation = 1;       // 1 = pruned bricks play the break animation (debris and sound)
$IDR::Prune::TickMS = 100;             // time between cutoff updates
$IDR::Prune::StepArclen = 12.0;        // pending cells and control nodes are pruned each time the cutoff moves this far
$IDR::Prune::ScanArclen = 40.0;        // one scan of all bricks each time the target moves this far past the last scan
$IDR::Prune::BucketArclen = 1.0;       // bucket size for the sort of the stale bricks by arclen
$IDR::Prune::MinSpeed = 10.0;          // slowest cutoff speed, also when the leader is still
$IDR::Prune::MaxSpeed = 400.0;         // fastest cutoff speed
$IDR::Prune::CatchupArclen = 300.0;    // each this much backlog adds 1x the leader speed to the cutoff speed
$IDR::Prune::SpeedSmoothing = 0.4;     // weight of the newest leader speed sample (0 to 1)
$IDR::Prune::MinSampleMS = 500;        // shortest time between advances for a speed sample
// The most generator iterations that the start of a track can use to reach
// GenerateAhead. If it needs more, the generator stalls: the code writes an error
// and stops. A run on 2026-11-27 needed 11 iterations for a GenerateAhead of 500.
$IDR::SeedMaxIterations = 200;

//=============================================================================
// Chunk placement (control node spacing)
//=============================================================================
$IDR::ChunkLengthMin = 30.0;
$IDR::ChunkLengthMax = 70.0;
$IDR::MaxChunkTurn = 0.55;         // maximum heading change (rad) for each chunk, before the safety clamp below

// North bias: pull the heading of the free walk toward a fixed preferred
// direction, in proportion to the current drift. This prevents an accumulation
// of large heading swings on the track. Such swings force an unsafe, sharp turn
// when a fork later rejoins main.
$IDR::NorthHeading = -$piOver2;
$IDR::NorthBiasStrength = 0.35;

//=============================================================================
// Width
//=============================================================================
$IDR::MinWidth = 16.0;
$IDR::MaxWidth = 64.0;
$IDR::WidthMaxNodeDelta = 8.0;     // maximum width change from one control node to the next

//=============================================================================
// Heading range limit: the guarantee against self-intersection
//
// Track the minimum and maximum heading in a recent window of
// TurnLimitWindowArclen of travel. The window is sized to include all of the
// active road. Clamp every new heading, so that the range (max - min) never
// exceeds TurnLimitRadians. This is what really makes sure that the road never
// crosses itself. Two simpler methods were tried first and failed. See the
// comment on the constants block in prototype/road_gen.py.
//=============================================================================
$IDR::TurnLimitWindowArclen = $IDR::GenerateAhead + $IDR::TrailBehindMax;
$IDR::TurnLimitRadians = 2.2;      // a heading range of ~126 degrees is permitted in the window

//=============================================================================
// Forks and rejoins (the road splits into two paths that later rejoin)
//=============================================================================
// ForkChance is high for now, so that forks are easy to see in tests. Decrease
// it again (for example, to 0.01-0.03) when the feel is correct.
$IDR::ForkChance = 0.15;                  // probability for each chunk that a fork starts
$IDR::ForkCooldownChunks = 6;             // minimum number of chunks between forks
$IDR::ForkMinChunksBeforeRejoin = 3;      // the branch must diverge for at least this many chunks first
$IDR::ForkMaxChunksBeforeRejoin = 9;      // at this many chunks, force the rejoin decision
$IDR::RejoinChance = 0.35;                // probability for each eligible chunk of a decision to rejoin
$IDR::RejoinApproachChunks = 3;           // nominal number of chunks that both paths use to curve into the merge node

// The maximum turn of the first chunk of a branch away from the shared fork
// point (with a random sign). All later chunks obey the normal MaxChunkTurn
// and heading window limits again. The value is intentionally more than
// MaxChunkTurn. It also has a minimum, so that the turn is never near zero. A
// turn near zero would send the branch parallel to the road that it just left,
// and overlap that road for a short distance.
$IDR::ForkAbruptTurnMin = mDegToRad(45);
$IDR::ForkAbruptTurnMax = 1.3;
