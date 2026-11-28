"""
Stage 3 of road generation: rasterizes the smooth road centerline (from
road_gen.RoadGenerator) onto a fixed grid of "bricks" -- a stand-in for
actual Blockland bricks, for this proof-of-concept layer. Each grid cell is
either present (a brick) or empty. This stage builds the grid only; nothing
is actually placed/rendered until brick_placer.py (stage 4) consumes it.

Bricks are placed once and only ever deleted, matching how this will actually
work in Blockland: a brick's shape (square vs. a corner wedge) is decided
once, using a snapshot of its neighbors that's guaranteed to already be
final, and is never revisited afterward.

Getting that "guaranteed final" part right took two attempts:

  1. Classify a cell the instant it's placed. This flickered: a cell right at
     the leading edge of generation would often get classified as a corner
     wedge (because the chunk ahead of it didn't exist yet at that instant)
     even though it should have ended up a plain square once that chunk
     appeared a moment later -- but by then the shape was already locked in.
  2. Hold *placement* itself back by an extra chunk, reasoning that would
     give classification enough lead time. It didn't: the cells sitting
     exactly at that (still moving) placement boundary have the exact same
     problem one tick later -- pushing the boundary back doesn't remove it,
     it just relocates it.

What actually works: separate "placed" (the cell exists, and is visible as a
neighbor to other cells' classification) from "classified" (its shape is
decided), and let classification lag placement by a further CLASSIFY_LAG_ARCLEN
of travel -- comfortably more than one chunk plus one brick. By the time a
cell is finally classified, everything within BRICK_SIZE of it has been
sitting in the placed set for a while, so there's nothing left "about to
appear" that its shape decision could be judging on an incomplete picture.

This stage never deletes or omits a brick because of an obstacle on its
own -- every cell the road's width would cover gets placed regardless of
what obstacle, if any, occupies that stretch (see obstacle_gen.py, stage
2). Building the grid is split into three sub-stages, run back to back in
update():

  1. _place_node() -- place bricks for the base road, purely from geometry
     (position + width). This is unaware obstacles even exist.
  2. _tag_obstacle_cells() -- for the cells a sample's footprint just
     touched, ask obstacle_gen (stage 2's output) whether that sample's
     edge hosts an obstacle, and if so mark those cells with it. This never
     changes *whether* a cell is placed or its shape by itself.
  3. _run_pending_obstacle_manipulations() -- once every cell belonging to
     an obstacle instance has been placed *and* classified (see below for
     why classification has to be done first), hand that instance's own
     Obstacle.modify_bricks() the chance to actually alter the grid --
     delete cells, turn one into a ramp, etc. This is where an obstacle
     *can* change what gets placed, on purpose, as opposed to stage 1/2
     which never do. Only gap.Gap overrides this for now.

A cell only ever becomes visible to brick_placer.py once it's a key in
self.shapes -- that's the one and only channel; existing in self.arclen
or self.obstacles isn't enough. For an obstacle whose Obstacle.modifies_bricks
is True, a cell's classified shape is therefore *withheld* from self.shapes
(kept in _ObstacleStaging instead) until every other cell of that
same obstacle instance is classified too, at which point they're all
committed to self.shapes and modify_bricks() runs, together, in the same
update() call. Without this, cells within one obstacle finish their
individual classify lag on different ticks (they don't share an arclen),
so the earliest ones would get rendered several frames before
modify_bricks() ever touches them -- i.e. a brick would visibly get placed
and only *then* deleted/reshaped, which must never happen. An obstacle that
leaves modifies_bricks False (the default) skips this hold-back entirely
and is exposed cell-by-cell as usual, same as before.

A cell already tagged with an obstacle is never untagged by a later,
plain-road touch: consecutive samples' width-footprints overlap when
BRICK_SIZE is larger than the sample spacing, so a cell right at an
obstacle's boundary edge can get touched by both an obstacle sample and a
plain one -- whichever order they arrive in, the obstacle tag should win.

Conversely, a cell that's already in self.shapes -- exposed -- by the time
an obstacle gets around to tagging it (e.g. a different chain's road
happens to cross the exact same grid cell first) is never claimed by that
obstacle at all: once a cell is exposed it must never be touched again,
obstacle-tagged or not.
"""

from __future__ import annotations

import math
from typing import Optional

from obstacle_gen import ObstacleGenerator
from obstacles import Obstacle
from road_gen import CHUNK_LENGTH_MAX, Node, RoadGenerator, TRAIL_BEHIND

# World units per brick edge (bricks are square: BRICK_SIZE x BRICK_SIZE).
# Adjust this to change the grid resolution the road gets snapped to.
BRICK_SIZE = 16.0

# How far behind the current placement frontier (in world units of travel) a
# cell must sit before its shape gets decided. Comfortably more than one
# chunk plus one brick, so anything that could still affect its neighbor
# pattern has already been placed by classification time.
CLASSIFY_LAG_ARCLEN = CHUNK_LENGTH_MAX + BRICK_SIZE

# How many control nodes behind the most recent one a live branch's bricks
# are placed up to (see the safe_arclen comment below). road_gen.py never has
# more than the second-most-recent node's worth of sample data ready anyway,
# so 2 is the minimum usable value; raising it adds extra placement lag on
# top of that.
CONTROL_NODE_PLACEMENT_LOOKBACK = 4

# After a merging branch retires, how much further main's *placed* road must
# advance before the last of the shape decisions held for that merge are
# released. Main bends sharply through the merge node, so its road just past
# the node can touch its own approach later than CLASSIFY_LAG_ARCLEN allows
# for. See BrickLayer._merge_hold_from.
MERGE_HOLD_PAST_MERGE = CLASSIFY_LAG_ARCLEN

Cell = tuple[int, int]
BrickShape = str  # 'square', 'ramp', or 'corner_cut_tl' / '_tr' / '_bl' / '_br'

# Which corner gets cut away (the brick becomes a right triangle instead of a
# square) for each "these two perpendicular neighbors are present, the other
# two aren't" pattern. The cut corner is always the one diagonally opposite
# the filled pair -- e.g. if the neighbors to the North and East are present
# but South and West aren't, this cell is the outer/convex corner of a turn
# hugging the NE direction, so the SW corner is the one that should be empty.
_CORNER_CUTS = {
    frozenset({'N', 'E'}): 'bl',
    frozenset({'E', 'S'}): 'tl',
    frozenset({'S', 'W'}): 'tr',
    frozenset({'W', 'N'}): 'br',
}


def cell_of(x: float, y: float) -> Cell:
    return (math.floor(x / BRICK_SIZE), math.floor(y / BRICK_SIZE))


class _ObstacleStaging:
    """Tracks, per Obstacle instance, whether its full footprint has been
    seen yet, and (for a modifies_bricks obstacle) holds its classified but
    not-yet-committed shapes until every cell of that instance is ready --
    see BrickLayer's module docstring for why this exists."""

    def __init__(self) -> None:
        # Obstacle instance -> edge ids of its own seen so far. Once an
        # instance has seen `obstacle.sections` distinct edges, its full
        # footprint is known and it's queued in _ready.
        self._edges_seen: dict[Obstacle, set[int]] = {}
        self._ready: list[Obstacle] = []
        # Classified-but-withheld shapes for a modifies_bricks obstacle's
        # cells, keyed by obstacle then cell.
        self._held_shapes: dict[Obstacle, dict[Cell, BrickShape]] = {}

    def record_edge(self, obstacle: Obstacle, edge_id: int) -> None:
        """Record that `edge_id` has been tagged for `obstacle`. Once every
        edge of its footprint has been seen, queues the instance to be
        returned by the next drain_ready()."""
        seen = self._edges_seen.setdefault(obstacle, set())
        if edge_id in seen:
            return
        seen.add(edge_id)
        if len(seen) >= obstacle.sections:
            self._ready.append(obstacle)

    def hold_shape(self, obstacle: Obstacle, cell: Cell, shape: BrickShape) -> None:
        """Withhold a just-classified shape for a modifies_bricks obstacle's
        cell instead of it going straight to BrickLayer.shapes."""
        self._held_shapes.setdefault(obstacle, {})[cell] = shape

    def held_shapes_if_complete(self, obstacle: Obstacle, cells: set[Cell]) -> Optional[dict[Cell, BrickShape]]:
        """The held shapes for `obstacle`, if every one of `cells` has
        already been classified and held -- otherwise None. Does not clear
        anything; call clear_held_shapes() once committed."""
        held = self._held_shapes.get(obstacle, {})
        return held if all(cell in held for cell in cells) else None

    def clear_held_shapes(self, obstacle: Obstacle) -> None:
        self._held_shapes.pop(obstacle, None)

    def drain_ready(self) -> list[Obstacle]:
        """Every instance whose full footprint has been seen since the last
        drain, removing them from the ready queue. Call requeue() for any
        that aren't actually ready to run this tick."""
        ready, self._ready = self._ready, []
        return ready

    def requeue(self, obstacle: Obstacle) -> None:
        """Put `obstacle` back for the next drain_ready() -- its footprint
        is fully seen, but its cells aren't all classified (or, for a
        modifies_bricks obstacle, held) yet."""
        self._ready.append(obstacle)

    def discard(self, obstacle: Obstacle) -> None:
        """Forget `obstacle` entirely -- either it's already been handed to
        modify_bricks, or every one of its cells was pruned before that
        ever happened."""
        self._edges_seen.pop(obstacle, None)
        self._held_shapes.pop(obstacle, None)

    def purge_cell(self, cell: Cell) -> None:
        """A cell was deleted from the grid (BrickLayer.remove_cell /
        _prune) -- drop any held shape for it so a stale entry can't crash
        the next classify pass or resurface via a later commit."""
        for held in self._held_shapes.values():
            held.pop(cell, None)


class BrickLayer:
    """Persistent brick grid: bricks are placed once and deleted once they
    fall behind the trailing edge. Shape is decided once, lagged behind
    placement (see module docstring). Call update() once per tick/frame
    after RoadGenerator.update()."""

    def __init__(self):
        self.arclen: dict[Cell, float] = {}       # cell -> latest arclen that touched it
        self.shapes: dict[Cell, BrickShape] = {}  # cell -> shape, fixed once decided
        self.obstacles: dict[Cell, Obstacle] = {}  # cell -> obstacle occupying it, if any
        self._last_placed_id: dict[int, int] = {}  # branch_id -> highest sample id already placed
        self._pending_classify: list[Cell] = []    # placed, shape not decided yet
        self._obstacle_staging = _ObstacleStaging()

        self._max_placed_arclen = 0.0
        # branch_id -> highest arclen of a sample placed so far (that chain's
        # own placement front; arclens of different chains don't line up).
        self._placed_front: dict[int, float] = {}
        # The one merge hold (see _open_merge_hold / _merge_hold_from). Holds
        # never overlap: a new fork needs FORK_COOLDOWN_CHUNKS plus
        # FORK_MIN_CHUNKS_BEFORE_REJOIN of main road before it can merge,
        # far more than the MERGE_HOLD_PAST_MERGE a hold outlives its
        # branch's retirement by.
        self._merge_hold_branch: Optional[int] = None   # branch id, None = no hold
        self._merge_hold_start = 0.0                    # lowest held arclen while converging
        self._merge_hold_retire_front: Optional[float] = None  # main's placed front at retirement

    def update(self, gen: RoadGenerator, obstacle_gen: ObstacleGenerator, leader_arclen: float) -> None:
        # Before this tick's samples are placed, so a new hold starts from
        # what was placed *before* the rejoin was decided.
        self._open_merge_hold(gen)

        live_branch_ids = set()
        control_nodes_by_branch = dict(gen.iter_control_nodes())

        for branch_id, samples in gen.iter_paths():
            live_branch_ids.add(branch_id)

            # road_gen.py already samples one full chunk behind control-node
            # placement (a segment isn't sampled until the *next* node exists,
            # for Catmull-Rom tangent context), so the newest available
            # sample is always exactly at the second-most-recent control
            # node. Placing everything available would place right up to
            # that point -- still leaving the classification problem this
            # file's docstring describes. Placement itself doesn't need extra
            # caution beyond that, though: it's fine for a cell to *exist* as
            # soon as it's sampled; it's only *classifying* it that needs to
            # wait (see the lag applied below, after all new cells are in).
            #
            # A retired branch is the exception: once it's merged back into
            # main it stops extending, so placed_nodes is frozen and [-2]
            # never catches up to the trailing few samples finalize_sampling()
            # added right at the merge point -- those bricks would simply
            # never clear the cutoff. Nothing more is ever coming from a
            # retired branch, so there's no future chunk to reserve margin
            # against; go all the way to its last node.
            control_nodes = control_nodes_by_branch.get(branch_id, [])
            if gen.is_branch_retired(branch_id):
                if len(control_nodes) < 1:
                    continue
                safe_arclen = control_nodes[-1].arclen
            else:
                if len(control_nodes) < CONTROL_NODE_PLACEMENT_LOOKBACK:
                    continue  # not enough of this branch generated yet
                safe_arclen = control_nodes[-CONTROL_NODE_PLACEMENT_LOOKBACK].arclen

            last_placed = self._last_placed_id.get(branch_id, 0)
            new_samples = [s for s in samples if s.id > last_placed and s.arclen <= safe_arclen]
            if not new_samples:
                continue
            self._last_placed_id[branch_id] = new_samples[-1].id
            self._placed_front[branch_id] = max(self._placed_front.get(branch_id, 0.0),
                                                max(n.arclen for n in new_samples))
            # A retired branch's final samples come from finalize_sampling(),
            # which (unlike normal sampling) doesn't wait a chunk for tangent
            # context -- it grabs the merge-point segment immediately, so its
            # arclen can briefly be *ahead* of the genuinely-advancing chains'
            # own frontier. Letting that count toward _max_placed_arclen would
            # tell the classify-lag check "we've already looked far enough
            # ahead" when really nothing has -- main still has to catch up for
            # real -- which is exactly what left the last stretch of a merged
            # branch stuck unclassified (and thus invisible) far longer than
            # it should have been.
            advances_frontier = not gen.is_branch_retired(branch_id)
            for n in new_samples:
                touched_cells = self._place_node(n, advances_frontier)
                self._tag_obstacle_cells(touched_cells, branch_id, n.edge_id, obstacle_gen)

        # Held for a merge: see _merge_hold_from. Checked after placement,
        # so a branch that retired this tick has its tail placed before its
        # hold can be released.
        merge_hold = self._merge_hold_from(gen)

        still_pending = []
        for cell in self._pending_classify:
            held_for_merge = merge_hold is not None and self.arclen[cell] >= merge_hold
            if not held_for_merge and self._max_placed_arclen - self.arclen[cell] >= CLASSIFY_LAG_ARCLEN:
                shape = self._classify(cell)
                obstacle = self.obstacles.get(cell)
                if obstacle is not None and obstacle.modifies_bricks:
                    # Held back -- not committed to self.shapes (and thus
                    # not renderable) until modify_bricks() has had its say.
                    self._obstacle_staging.hold_shape(obstacle, cell, shape)
                else:
                    self.shapes[cell] = shape
            else:
                still_pending.append(cell)
        self._pending_classify = still_pending

        self._run_pending_obstacle_manipulations()

        self._prune(leader_arclen)
        self._forget_retired_branches(live_branch_ids)

    def _open_merge_hold(self, gen: RoadGenerator) -> None:
        """Start holding shape decisions for a fork that has just started
        to merge back into main (see RoadGenerator.merging_branch_id).

        The hold starts at the lower of main's and the branch's *placed*
        fronts at that moment -- not their control-node fronts: each chain
        places bricks several control nodes behind its front, and the
        branch's unplaced stretch can lie right next to main road that is
        already placed. Anything from there on can still gain a neighbor
        once the two chains close in and the branch's tail is placed."""
        branch_id = gen.merging_branch_id()
        if branch_id is None or branch_id == self._merge_hold_branch:
            return
        main_front = self._placed_front.get(0, 0.0)
        self._merge_hold_branch = branch_id
        self._merge_hold_start = min(main_front, self._placed_front.get(branch_id, main_front))
        self._merge_hold_retire_front = None

    def _merge_hold_from(self, gen: RoadGenerator) -> Optional[float]:
        """The lowest arclen currently held for a merge, or None.

        No cell at or past the returned arclen gets a shape yet. Deciding
        early is what left corner pieces stranded in the middle of merged
        road, with the other chain filling in around them afterwards. A hold
        has two phases:

          1. While the branch is converging: hold everything from where the
             hold started (see _open_merge_hold). The branch's last segment
             is only placed once it retires.
          2. After it retires (its tail is placed by then): hold only main's
             road from CLASSIFY_LAG_ARCLEN behind its placed front at that
             moment, until that front has moved MERGE_HOLD_PAST_MERGE further.
             Main bends sharply through the merge node, so its road just past
             the node can touch its own approach later than
             CLASSIFY_LAG_ARCLEN allows for. Releasing everything else at
             retirement keeps held road from falling behind the leader.
        """
        if self._merge_hold_branch is None:
            return None
        if gen.merging_branch_id() == self._merge_hold_branch:
            return self._merge_hold_start
        main_front = self._placed_front.get(0, 0.0)
        if self._merge_hold_retire_front is None:
            self._merge_hold_retire_front = main_front
        if main_front >= self._merge_hold_retire_front + MERGE_HOLD_PAST_MERGE:
            self._merge_hold_branch = None
            return None
        return max(self._merge_hold_start, self._merge_hold_retire_front - CLASSIFY_LAG_ARCLEN)

    def _place_node(self, n: Node, advances_frontier: bool) -> list[Cell]:
        """Stage 1: place bricks for the base road, from geometry alone."""
        half = n.width / 2.0
        # March across the road's width in half-brick steps so the
        # footprint's cross-section reliably covers every cell it touches.
        steps = max(1, math.ceil(n.width / (BRICK_SIZE / 2.0)))
        touched: list[Cell] = []
        for i in range(steps + 1):
            offset = -half + (i / steps) * n.width
            cell = cell_of(*n.point_at_offset(offset))
            touched.append(cell)

            if cell in self.arclen:
                # Already placed (or touched again by a later sample in the
                # same pass) -- keep it alive longer; shape is handled below.
                self.arclen[cell] = max(self.arclen[cell], n.arclen)
            else:
                self.arclen[cell] = n.arclen
                self._pending_classify.append(cell)
            if advances_frontier:
                self._max_placed_arclen = max(self._max_placed_arclen, n.arclen)
        return touched

    def _tag_obstacle_cells(self, cells: list[Cell], branch_id: int, edge_id: int,
                             obstacle_gen: ObstacleGenerator) -> None:
        """Stage 2: mark which of the just-placed bricks belong to an
        obstacle. Doesn't affect placement or shape by itself -- only which
        color brick_placer.py should draw a cell as (and, once every edge of
        this obstacle instance has been seen, queues it for stage 3 -- see
        _run_pending_obstacle_manipulations)."""
        obstacle = obstacle_gen.obstacle_at(branch_id, edge_id)
        if obstacle is None:
            return
        for cell in cells:
            if cell in self.shapes:
                # Already placed *and* classified -- exposed to
                # brick_placer.py already -- because something else got
                # there first (e.g. a different chain whose road happens to
                # cross this exact grid cell). Once a cell has been exposed
                # it must never be touched again, obstacle or not, so this
                # obstacle simply doesn't get to claim it.
                continue
            self.obstacles.setdefault(cell, obstacle)

        self._obstacle_staging.record_edge(obstacle, edge_id)

    def _run_pending_obstacle_manipulations(self) -> None:
        """Stage 3: give each obstacle instance whose full footprint is now
        placed *and* classified a chance to alter the grid (see
        Obstacle.modify_bricks). Has to wait for classification, not just
        placement, since deciding e.g. "is this a straight run of full
        bricks" needs shapes that are already final.

        For a modifies_bricks obstacle, this is also the only place its
        cells' classified shapes ever reach self.shapes -- see the module
        docstring for why they're withheld until this point."""
        for obstacle in self._obstacle_staging.drain_ready():
            cells = {cell for cell, o in self.obstacles.items() if o is obstacle}
            if not cells:
                # Every cell of this obstacle was pruned before we ever got
                # a chance to manipulate it (e.g. a very short-lived one
                # right as the race starts) -- nothing left to do.
                self._obstacle_staging.discard(obstacle)
                continue

            if obstacle.modifies_bricks:
                held = self._obstacle_staging.held_shapes_if_complete(obstacle, cells)
                if held is None:
                    self._obstacle_staging.requeue(obstacle)
                    continue
                # Commit every one of this obstacle's cells at once, then
                # let it modify the now-final grid -- all in this same call,
                # before place_bricks() ever runs again. Nothing belonging
                # to this obstacle has been in self.shapes until this line.
                self.shapes.update(held)
                self._obstacle_staging.clear_held_shapes(obstacle)
            elif not all(cell in self.shapes for cell in cells):
                self._obstacle_staging.requeue(obstacle)
                continue

            obstacle.modify_bricks(cells, self)
            self._obstacle_staging.discard(obstacle)

    # -- public helpers for Obstacle.modify_bricks() --------------------------

    def shape_of(self, cell: Cell) -> Optional[BrickShape]:
        """The classified shape of `cell`, or None if it isn't placed (or
        isn't classified yet -- though modify_bricks() is only ever called
        once every cell it's given already is)."""
        return self.shapes.get(cell)

    def remove_cell(self, cell: Cell) -> None:
        """Delete a brick outright. Safe to call on a cell that isn't
        present -- including one that's placed but not yet classified (e.g.
        an obstacle like gap.Gap can flood-fill outward and reach a
        neighboring cell that belongs to a not-yet-classified, unrelated
        edge), which is why this also has to purge _pending_classify and
        any other obstacle's held shapes: leaving a stale entry there would
        otherwise crash the next classify pass on a KeyError (self.arclen
        [cell], already gone) or let a dead cell resurface via another
        obstacle's eventual commit."""
        self.arclen.pop(cell, None)
        self.shapes.pop(cell, None)
        self.obstacles.pop(cell, None)
        if cell in self._pending_classify:
            self._pending_classify.remove(cell)
        self._obstacle_staging.purge_cell(cell)

    def set_ramp(self, cell: Cell) -> None:
        """Turn an already-placed, already-classified cell into a ramp
        brick."""
        self.shapes[cell] = 'ramp'

    def _classify(self, cell: Cell) -> BrickShape:
        """Only a clean convex-corner neighbor pattern (exactly two adjacent
        orthogonal neighbors present) becomes a triangle. Everything else --
        straight runs, concave inner corners, isolated cells -- stays a plain
        square. Getting concave corners and true partial coverage exactly
        right would need real polygon-vs-cell area computation; this
        neighbor-pattern heuristic is the right amount of effort for a
        proof-of-concept brick layer.
        """
        gx, gy = cell
        neighbors = {
            'N': (gx, gy - 1) in self.arclen,
            'S': (gx, gy + 1) in self.arclen,
            'E': (gx + 1, gy) in self.arclen,
            'W': (gx - 1, gy) in self.arclen,
        }
        present = frozenset(d for d, ok in neighbors.items() if ok)
        cut = _CORNER_CUTS.get(present) if len(present) == 2 else None
        return f'corner_cut_{cut}' if cut else 'square'

    def _prune(self, leader_arclen: float) -> None:
        cutoff = leader_arclen - TRAIL_BEHIND
        gone = {cell for cell, arclen in self.arclen.items() if arclen < cutoff}
        if not gone:
            return
        for cell in gone:
            del self.arclen[cell]
            self.shapes.pop(cell, None)
            self.obstacles.pop(cell, None)
        self._pending_classify = [c for c in self._pending_classify if c not in gone]
        for cell in gone:
            self._obstacle_staging.purge_cell(cell)

    def _forget_retired_branches(self, live_branch_ids: set[int]) -> None:
        # Without this, _last_placed_id would grow by one tiny entry per fork
        # ever created over the life of an "infinite" race.
        for branch_id in list(self._last_placed_id.keys()):
            if branch_id not in live_branch_ids:
                del self._last_placed_id[branch_id]
                self._placed_front.pop(branch_id, None)
