"""
Stage 3 of road generation: rasterizes the smooth road centerline (from
road_gen.RoadGenerator) onto a fixed grid of "bricks". In this proof-of-concept
layer, they replace real Blockland bricks. Each grid cell is present (a brick)
or empty. This stage only builds the grid. Nothing is placed or rendered until
brick_placer.py (stage 4) reads the grid.

Bricks are placed once and are only ever deleted after that. This matches how it
will work in Blockland. The shape of a brick (square or corner wedge) is decided
once, from a snapshot of its neighbors that is guaranteed to be final. The shape
is never decided again.

Two methods failed before the "guaranteed final" part was correct:

  1. Classify a cell at the moment of its placement. This flickered. A cell at
     the leading edge of generation was often classified as a corner wedge,
     because the chunk ahead of it did not exist yet. The cell had to be a plain
     square after that chunk appeared a moment later, but the shape was already
     locked.
  2. Delay *placement* itself by one more chunk, to give classification enough
     lead time. This did not work. The cells exactly at that placement boundary
     (which still moves) have the same problem one tick later. A boundary that
     is farther back does not remove the problem. It only moves it.

The method that works separates "placed" from "classified". A placed cell exists
and is visible as a neighbor to the classification of other cells. A classified
cell has a decided shape. Classification stays a further CLASSIFY_LAG_ARCLEN of
travel behind placement, which is much more than one chunk plus one brick. When
a cell is finally classified, everything in BRICK_SIZE of it was in the placed
set for some time. Thus, nothing that is "about to appear" can make the shape
decision use an incomplete picture.

This stage never deletes or omits a brick on its own because of an obstacle. It
places every cell that the road width covers, with or without an obstacle (see
obstacle_gen.py, stage 2). update() builds the grid in three sub-stages, one
immediately after the other:

  1. _place_node() places bricks for the base road, only from geometry
     (position and width). It does not know that obstacles exist.
  2. _tag_obstacle_cells() handles the cells that the footprint of a sample just
     touched. It asks obstacle_gen (the output of stage 2) whether the edge of
     the sample has an obstacle. If so, it marks those cells with the obstacle.
     This alone never changes *whether* a cell is placed, or its shape.
  3. _run_pending_obstacle_manipulations() waits until every cell of an obstacle
     instance is placed *and* classified (see below for why classification must
     be first). Then it lets Obstacle.modify_bricks() of that instance change
     the grid: delete cells, change one into a ramp, and so on. Here an obstacle
     *can* intentionally change what is placed. Stages 1 and 2 never do. Only
     gap.Gap overrides this for now.

A cell becomes visible to brick_placer.py only when it is a key in self.shapes.
That is the one and only channel. A key in self.arclen or self.obstacles is not
sufficient. Thus, for an obstacle whose Obstacle.modifies_bricks is True,
_ObstacleStaging *holds* each classified shape and keeps it out of self.shapes.
This continues until every other cell of the same obstacle instance is also
classified. Then, in the same update() call, all shapes go into self.shapes and
modify_bricks() runs.

Without this hold, the cells of one obstacle complete their classification lag on
different ticks (they do not share an arclen). The first cells would be rendered
several frames before modify_bricks() changes them. A player would see a brick
appear and only *then* be deleted or reshaped, which must never happen. An
obstacle that leaves modifies_bricks False (the default) does not use this hold.
Its cells become visible one by one, as usual.

A later touch from plain road never removes an obstacle tag from a cell. When
BRICK_SIZE is larger than the sample spacing, the width footprints of
consecutive samples overlap. Thus, an obstacle sample and a plain sample can
both touch a cell at the edge of an obstacle. The obstacle tag must win, in any
order of arrival.

In the opposite case, a cell can already be in self.shapes (visible) when an
obstacle tries to tag it. For example, the road of a different chain crossed the
same grid cell first. That obstacle never claims the cell: a visible cell must
never change again, with or without an obstacle tag.
"""

from __future__ import annotations

import math
from typing import Optional

from obstacle_gen import ObstacleGenerator
from obstacles import Obstacle
from road_gen import CHUNK_LENGTH_MAX, Node, RoadGenerator, TRAIL_BEHIND

# World units for each brick edge (bricks are square: BRICK_SIZE x BRICK_SIZE).
# Change this to change the resolution of the grid onto which the road snaps.
BRICK_SIZE = 16.0

# The distance (in world units of travel) that a cell must be behind the current
# placement frontier before its shape is decided. It is much more than one chunk
# plus one brick. Thus, everything that could still change the neighbor pattern
# of the cell is already placed at classification time.
CLASSIFY_LAG_ARCLEN = CHUNK_LENGTH_MAX + BRICK_SIZE

# A live branch has its bricks placed only up to this many control nodes behind
# the most recent one (see the safe_arclen comment below). road_gen.py never has
# sample data ready past the second-most-recent node, so 2 is the minimum usable
# value. A larger value adds more placement lag.
CONTROL_NODE_PLACEMENT_LOOKBACK = 4

# A merging branch retires. After that, the *placed* road of main must advance
# this much farther before the last of the shape decisions held for that merge
# are released. Main bends sharply through the merge node, so its road just past
# the node can touch its own approach later than CLASSIFY_LAG_ARCLEN allows for.
# See BrickLayer._merge_hold_from.
MERGE_HOLD_PAST_MERGE = CLASSIFY_LAG_ARCLEN

Cell = tuple[int, int]
BrickShape = str  # 'square', 'ramp', or 'corner_cut_tl' / '_tr' / '_bl' / '_br'

# The corner to cut away for each pattern "these two perpendicular neighbors
# are present, the other two are not". The brick then becomes a right triangle,
# not a square. The cut corner is always diagonally opposite the filled pair.
# For example, the North and East neighbors are present, and South and West are
# not. Then this cell is the outer (convex) corner of a turn along the NE
# direction. Thus, the SW corner must be empty.
_CORNER_CUTS = {
    frozenset({'N', 'E'}): 'bl',
    frozenset({'E', 'S'}): 'tl',
    frozenset({'S', 'W'}): 'tr',
    frozenset({'W', 'N'}): 'br',
}


def cell_of(x: float, y: float) -> Cell:
    return (math.floor(x / BRICK_SIZE), math.floor(y / BRICK_SIZE))


class _ObstacleStaging:
    """Tracks, for each Obstacle instance, whether its full footprint was seen
    yet. For a modifies_bricks obstacle, it also holds the classified shapes
    that are not yet committed. It holds them until every cell of the instance
    is ready (see the module docstring of BrickLayer for the reason)."""

    def __init__(self) -> None:
        # Obstacle instance -> ids of its own edges seen so far. After an
        # instance sees `obstacle.sections` different edges, its full footprint
        # is known and it goes into the _ready queue.
        self._edges_seen: dict[Obstacle, set[int]] = {}
        self._ready: list[Obstacle] = []
        # Classified but held shapes for the cells of a modifies_bricks
        # obstacle, keyed by obstacle, then by cell.
        self._held_shapes: dict[Obstacle, dict[Cell, BrickShape]] = {}

    def record_edge(self, obstacle: Obstacle, edge_id: int) -> None:
        """Record that `edge_id` is tagged for `obstacle`. When every edge of
        its footprint is seen, add the instance to the queue that the next
        drain_ready() returns."""
        seen = self._edges_seen.setdefault(obstacle, set())
        if edge_id in seen:
            return
        seen.add(edge_id)
        if len(seen) >= obstacle.sections:
            self._ready.append(obstacle)

    def hold_shape(self, obstacle: Obstacle, cell: Cell, shape: BrickShape) -> None:
        """Hold a shape that was just classified for a cell of a
        modifies_bricks obstacle. It does not go directly to
        BrickLayer.shapes."""
        self._held_shapes.setdefault(obstacle, {})[cell] = shape

    def held_shapes_if_complete(self, obstacle: Obstacle, cells: set[Cell]) -> Optional[dict[Cell, BrickShape]]:
        """The held shapes for `obstacle`, if every one of `cells` is already
        classified and held. Otherwise None. This clears nothing: call
        clear_held_shapes() after the commit."""
        held = self._held_shapes.get(obstacle, {})
        return held if all(cell in held for cell in cells) else None

    def clear_held_shapes(self, obstacle: Obstacle) -> None:
        self._held_shapes.pop(obstacle, None)

    def drain_ready(self) -> list[Obstacle]:
        """Return every instance whose full footprint was seen since the last
        drain, and remove each from the ready queue. Call requeue() for each
        instance that is not really ready to run in this tick."""
        ready, self._ready = self._ready, []
        return ready

    def requeue(self, obstacle: Obstacle) -> None:
        """Put `obstacle` back for the next drain_ready(). Its footprint is
        fully seen, but its cells are not all classified (or, for a
        modifies_bricks obstacle, held) yet."""
        self._ready.append(obstacle)

    def discard(self, obstacle: Obstacle) -> None:
        """Forget `obstacle` fully. Either modify_bricks already received it,
        or a prune removed every one of its cells before that occurred."""
        self._edges_seen.pop(obstacle, None)
        self._held_shapes.pop(obstacle, None)

    def purge_cell(self, cell: Cell) -> None:
        """A cell was deleted from the grid (BrickLayer.remove_cell or _prune).
        Drop each held shape for it, so that a stale entry cannot crash the
        next classification pass or return through a later commit."""
        for held in self._held_shapes.values():
            held.pop(cell, None)


class BrickLayer:
    """Persistent brick grid: bricks are placed once, and deleted after they
    fall behind the trailing edge. The shape is decided once, some distance
    behind placement (see the module docstring). Call update() once for each
    tick or frame, after RoadGenerator.update()."""

    def __init__(self):
        self.arclen: dict[Cell, float] = {}       # cell -> latest arclen that touched it
        self.shapes: dict[Cell, BrickShape] = {}  # cell -> shape, fixed after the decision
        self.obstacles: dict[Cell, Obstacle] = {}  # cell -> obstacle that occupies it, if any
        self._last_placed_id: dict[int, int] = {}  # branch_id -> highest sample id already placed
        self._pending_classify: list[Cell] = []    # placed, shape not decided yet
        self._obstacle_staging = _ObstacleStaging()

        self._max_placed_arclen = 0.0
        # branch_id -> highest arclen of a sample placed so far (the placement
        # front of that chain: the arclens of different chains do not align).
        self._placed_front: dict[int, float] = {}
        # The one merge hold (see _open_merge_hold and _merge_hold_from). Holds
        # never overlap: a new fork needs FORK_COOLDOWN_CHUNKS plus
        # FORK_MIN_CHUNKS_BEFORE_REJOIN of main road before it can merge. This
        # is much more than MERGE_HOLD_PAST_MERGE, which is how long a hold
        # continues after its branch retires.
        self._merge_hold_branch: Optional[int] = None   # branch id, None = no hold
        self._merge_hold_start = 0.0                    # lowest held arclen while the branch converges
        self._merge_hold_retire_front: Optional[float] = None  # placed front of main at retirement

    def update(self, gen: RoadGenerator, obstacle_gen: ObstacleGenerator, leader_arclen: float) -> None:
        # Do this before the samples of this tick are placed, so that a new hold
        # starts from what was placed *before* the rejoin decision.
        self._open_merge_hold(gen)

        live_branch_ids = set()
        control_nodes_by_branch = dict(gen.iter_control_nodes())

        for branch_id, samples in gen.iter_paths():
            live_branch_ids.add(branch_id)

            # road_gen.py already samples one full chunk behind control node
            # placement (it does not sample a segment until the *next* node
            # exists, for the Catmull-Rom tangent). Thus, the newest available
            # sample is always exactly at the second-most-recent control node. A
            # placement of everything available would go right to that point and
            # keep the classification problem that the docstring of this file
            # describes. But placement itself needs no more caution than that: a
            # cell can *exist* as soon as it is sampled. Only its
            # *classification* must wait (see the lag below, applied after all
            # new cells are in).
            #
            # A retired branch is the exception. After it merges into main, it
            # stops its extension. Then placed_nodes does not change, and [-2]
            # never reaches the last few samples that finalize_sampling() added
            # at the merge point. Those bricks would never pass the cutoff.
            # Nothing more comes from a retired branch, so no margin for a
            # future chunk is necessary: go all the way to its last node.
            control_nodes = control_nodes_by_branch.get(branch_id, [])
            if gen.is_branch_retired(branch_id):
                if len(control_nodes) < 1:
                    continue
                safe_arclen = control_nodes[-1].arclen
            else:
                if len(control_nodes) < CONTROL_NODE_PLACEMENT_LOOKBACK:
                    continue  # not enough of this branch is generated yet
                safe_arclen = control_nodes[-CONTROL_NODE_PLACEMENT_LOOKBACK].arclen

            last_placed = self._last_placed_id.get(branch_id, 0)
            new_samples = [s for s in samples if s.id > last_placed and s.arclen <= safe_arclen]
            if not new_samples:
                continue
            self._last_placed_id[branch_id] = new_samples[-1].id
            self._placed_front[branch_id] = max(self._placed_front.get(branch_id, 0.0),
                                                max(n.arclen for n in new_samples))
            # The final samples of a retired branch come from
            # finalize_sampling(). Unlike normal sampling, it does not wait one
            # chunk for tangent context. It takes the merge point segment
            # immediately, so its arclen can be briefly *ahead* of the real
            # frontier of the chains that still advance. If it counted toward
            # _max_placed_arclen, the classification lag check would conclude
            # "we already looked far enough ahead", although nothing did. Main
            # still must catch up. This left the last part of a merged branch
            # unclassified (and thus invisible) for much too long.
            advances_frontier = not gen.is_branch_retired(branch_id)
            for n in new_samples:
                touched_cells = self._place_node(n, advances_frontier)
                self._tag_obstacle_cells(touched_cells, branch_id, n.edge_id, obstacle_gen)

        # Cells held for a merge: see _merge_hold_from. This check runs after
        # placement, so that the tail of a branch that retired in this tick is
        # placed before its hold can end.
        merge_hold = self._merge_hold_from(gen)

        still_pending = []
        for cell in self._pending_classify:
            held_for_merge = merge_hold is not None and self.arclen[cell] >= merge_hold
            if not held_for_merge and self._max_placed_arclen - self.arclen[cell] >= CLASSIFY_LAG_ARCLEN:
                shape = self._classify(cell)
                obstacle = self.obstacles.get(cell)
                if obstacle is not None and obstacle.modifies_bricks:
                    # Held: it does not go into self.shapes (and thus cannot be
                    # rendered) until modify_bricks() runs.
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
        """Start to hold shape decisions for a fork that just started to merge
        into main (see RoadGenerator.merging_branch_id).

        The hold starts at the lower of the *placed* fronts of main and the
        branch at that moment, not at their control node fronts. Each chain
        places bricks several control nodes behind its front. Thus, the
        unplaced part of the branch can be directly beside placed main road.
        Anything from that point on can still get a new neighbor later. This
        occurs when the two chains approach each other and the tail of the
        branch is placed."""
        branch_id = gen.merging_branch_id()
        if branch_id is None or branch_id == self._merge_hold_branch:
            return
        main_front = self._placed_front.get(0, 0.0)
        self._merge_hold_branch = branch_id
        self._merge_hold_start = min(main_front, self._placed_front.get(branch_id, main_front))
        self._merge_hold_retire_front = None

    def _merge_hold_from(self, gen: RoadGenerator) -> Optional[float]:
        """The lowest arclen that a merge holds now, or None.

        No cell at or past the returned arclen gets a shape yet. Early
        decisions left corner pieces in the middle of merged road, and the
        other chain then filled the cells around them. A hold has two phases:

          1. While the branch converges: hold everything from the start of the
             hold (see _open_merge_hold). The last segment of the branch is
             placed only after the branch retires.
          2. After it retires (its tail is placed by then): hold only part of
             the main road. That part starts CLASSIFY_LAG_ARCLEN behind the
             placed front of main at that moment. Continue until that front moves
             MERGE_HOLD_PAST_MERGE farther. Main bends sharply through the
             merge node, so its road just past the node can touch its own
             approach later than CLASSIFY_LAG_ARCLEN allows for. Because
             everything else is released at retirement, held road does not fall
             behind the leader.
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
        # Step across the road width in half-brick steps, so that the
        # cross-section reliably includes every cell that it touches.
        steps = max(1, math.ceil(n.width / (BRICK_SIZE / 2.0)))
        touched: list[Cell] = []
        for i in range(steps + 1):
            offset = -half + (i / steps) * n.width
            cell = cell_of(*n.point_at_offset(offset))
            touched.append(cell)

            if cell in self.arclen:
                # Already placed (or a later sample in the same pass touched
                # it again). Keep it longer. The shape is handled below.
                self.arclen[cell] = max(self.arclen[cell], n.arclen)
            else:
                self.arclen[cell] = n.arclen
                self._pending_classify.append(cell)
            if advances_frontier:
                self._max_placed_arclen = max(self._max_placed_arclen, n.arclen)
        return touched

    def _tag_obstacle_cells(self, cells: list[Cell], branch_id: int, edge_id: int,
                             obstacle_gen: ObstacleGenerator) -> None:
        """Stage 2: mark which of the bricks just placed belong to an obstacle.
        This does not change placement or shape. It only changes the color in
        which brick_placer.py draws a cell. After every edge of this obstacle
        instance is seen, it also adds the instance to the queue for stage 3
        (see _run_pending_obstacle_manipulations)."""
        obstacle = obstacle_gen.obstacle_at(branch_id, edge_id)
        if obstacle is None:
            return
        for cell in cells:
            if cell in self.shapes:
                # Already placed *and* classified, thus already visible to
                # brick_placer.py. Something else reached the cell first (for
                # example, the road of a different chain that crosses this
                # exact grid cell). A visible cell must never change again,
                # with or without an obstacle. Thus, this obstacle cannot claim
                # it.
                continue
            self.obstacles.setdefault(cell, obstacle)

        self._obstacle_staging.record_edge(obstacle, edge_id)

    def _run_pending_obstacle_manipulations(self) -> None:
        """Stage 3: when the full footprint of an obstacle instance is placed
        *and* classified, let the instance change the grid (see
        Obstacle.modify_bricks). This must wait for classification, not only
        placement, because a decision such as "is this a straight run of full
        bricks" needs final shapes.

        For a modifies_bricks obstacle, this is also the only place where the
        classified shapes of its cells reach self.shapes. The module docstring
        tells why they are held until this point."""
        for obstacle in self._obstacle_staging.drain_ready():
            cells = {cell for cell, o in self.obstacles.items() if o is obstacle}
            if not cells:
                # A prune removed every cell of this obstacle before we could
                # manipulate it (for example, a very short-lived obstacle at the
                # start of the race). Nothing remains to do.
                self._obstacle_staging.discard(obstacle)
                continue

            if obstacle.modifies_bricks:
                held = self._obstacle_staging.held_shapes_if_complete(obstacle, cells)
                if held is None:
                    self._obstacle_staging.requeue(obstacle)
                    continue
                # Commit all cells of this obstacle at once, then let it change
                # the grid, which is now final. Both occur in this same call,
                # before place_bricks() runs again. Nothing from this obstacle
                # was in self.shapes before this line.
                self.shapes.update(held)
                self._obstacle_staging.clear_held_shapes(obstacle)
            elif not all(cell in self.shapes for cell in cells):
                self._obstacle_staging.requeue(obstacle)
                continue

            obstacle.modify_bricks(cells, self)
            self._obstacle_staging.discard(obstacle)

    # -- public helpers for Obstacle.modify_bricks() --------------------------

    def shape_of(self, cell: Cell) -> Optional[BrickShape]:
        """The classified shape of `cell`, or None if the cell is not placed or
        not yet classified. (But modify_bricks() is only called after every
        cell that it receives is classified.)"""
        return self.shapes.get(cell)

    def remove_cell(self, cell: Cell) -> None:
        """Delete a brick fully. It is safe to call this for a cell that is not
        present. It is also safe for a cell that is placed but not yet
        classified. For example, an obstacle such as gap.Gap can flood fill
        into a neighbor cell of an unrelated, unclassified edge. For this
        reason, it must also remove the cell from _pending_classify and from
        the held shapes of every other obstacle. A stale entry there would
        crash the next classification pass with a KeyError (self.arclen[cell]
        no longer exists). It could also let a dead cell return through a later
        commit of another obstacle."""
        self.arclen.pop(cell, None)
        self.shapes.pop(cell, None)
        self.obstacles.pop(cell, None)
        if cell in self._pending_classify:
            self._pending_classify.remove(cell)
        self._obstacle_staging.purge_cell(cell)

    def set_ramp(self, cell: Cell) -> None:
        """Change a cell that is already placed and classified into a ramp
        brick."""
        self.shapes[cell] = 'ramp'

    def _classify(self, cell: Cell) -> BrickShape:
        """Only a clean convex corner pattern (exactly two adjacent orthogonal
        neighbors are present) becomes a triangle. Everything else (straight
        runs, concave inner corners, isolated cells) stays a plain square. An
        exact result for concave corners and true partial coverage would need a
        real calculation of polygon and cell areas. This neighbor pattern rule
        is the correct amount of effort for a proof-of-concept brick layer.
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
        # Without this, _last_placed_id would grow by one small entry for each
        # fork during an "infinite" race.
        for branch_id in list(self._last_placed_id.keys()):
            if branch_id not in live_branch_ids:
                del self._last_placed_id[branch_id]
                self._placed_front.pop(branch_id, None)
