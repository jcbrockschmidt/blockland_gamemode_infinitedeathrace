"""
Infinite Deathrace - the core of procedural road generation.

This is a library module (classes and constants). It has no visual output of
its own. To see it operate, run `python visualize.py`.

The road is a sparse graph of "control nodes", placed chunk by chunk. Each node
is a bounded random step forward from the last one (see MAX_CHUNK_TURN and
CHUNK_LENGTH_* below). A Catmull-Rom spline connects consecutive control nodes.
The spline goes smoothly through every node and needs no extra tangent data.
Thus, the curves look continuous and connected, although the position of each
node is selected independently. Each control node also gets a width, which is
smoothstep-interpolated along each curve segment.

Design notes (for the original specification, see rough-plan.md):

- Infinite and lightweight: the generator makes control nodes and their fine
  curve samples (for rendering and placement). It keeps them a fixed distance
  ahead of the "leader" (the first-place player, simulated for now). It prunes
  them a fixed distance behind the leader. Only this active window stays in
  memory. Thus, the cost of the algorithm stays constant for a race of any
  length.
- No self-intersection: the generator clamps the heading of every chain, so
  that it can never move more than TURN_LIMIT_RADIANS from its own recent
  trend. The comment on that constant (below) tells why this prevents
  crossings, and why the simpler methods that were tried first were not
  sufficient.
- Forks and merges: sometimes a second "branch" chain splits from the main
  path, at exactly the same control node (no offset jump). The first chunk of
  the branch can turn away sharply. Only the main path must continue smoothly
  into itself, and a branch has no such requirement. After that, the branch
  does its own independent random walk for a time. Then the generator steers
  both main and the branch, gradually over several chunks, toward a new shared
  node. There they merge into one path.
- Obstacles: this module knows nothing about obstacles. It only records on
  each control node whether an obstacle can start on the edge that ends there
  (False while a fork diverges or converges). Obstacle placement is a separate
  stage (see obstacle_gen.py).

Why pruning makes the guarantee against self-intersection low-cost: the game
deletes road behind the leader. That road then no longer exists in the game
world. Thus, the path can loop back through that space with no real collision.
We must prevent crossings only *in the active window*. The size of that window
has a limit, for a race of any length. For this reason, the heading range
window below has a size that matches it.
"""

from __future__ import annotations

import math
import random
from collections import deque
from dataclasses import dataclass
from typing import Optional


# ---------------------------------------------------------------------------
# Tunable constants
# ---------------------------------------------------------------------------

# --- Sampling (for rendering / Blockland brick placement, not node spacing) ---
STEP_LENGTH = 4.0          # target distance in world units between fine curve samples
MIN_SAMPLES_PER_CHUNK = 4  # minimum number of samples for each chunk, also for very short chunks

# --- Generation window (controls the "infinite" behavior) ---
GENERATE_AHEAD = 2000.0     # keep this much road generated in front of the leader
TRAIL_BEHIND = 1000.0       # delete road that is this far behind the leader

# --- Chunk placement (control-node spacing) ---
CHUNK_LENGTH_MIN = 30.0
CHUNK_LENGTH_MAX = 70.0
MAX_CHUNK_TURN = 0.55      # maximum heading change (rad) considered for each chunk, before the safety clamp below

# North bias: pull the heading of the free walk toward a fixed preferred
# direction ("north"), in proportion to the current drift. This is mainly a
# measure for simplicity and safety, not only for the look. A track that never
# moves far from one general direction cannot accumulate large heading swings.
# Such swings force a sharp turn when a fork later rejoins main. That was the
# main source of the rare self-crossings that the history of this file (above)
# describes. For a "strong" north bias, keep NORTH_BIAS_STRENGTH high. For a
# track that wanders more freely, decrease it (or set it to 0).
NORTH_HEADING = -math.pi / 2  # "up" in the screen space of the visualizer
NORTH_BIAS_STRENGTH = 0.35

# --- Width ---
MIN_WIDTH = 16.0
MAX_WIDTH = 64.0
WIDTH_MAX_NODE_DELTA = 8.0  # maximum width change from one control node to the next

# --- Heading range limit (the self-intersection guarantee) ---
#
# Before this method, two other methods were tried and measured. The tests
# simulated many seeds for many hours of race time, and checked the closest
# approach of the centerline to a non-adjacent part of itself.
#
#   1. A spatial hash that steers away from nearby old points. This reliably
#      became an orbit. A turn away from a fixed nearby point, at a curvature
#      with a turn rate limit, only makes a circle around the point. Thus, the
#      walker never escaped. It only made tighter loops.
#   2. A limit on the *net signed* heading change over a recent window. This
#      also failed. The curvature can swing hard one way and then the other.
#      The headings at the two ends of a window can then be near each other,
#      although the heading moved far away and back between them. The road then
#      hooked straight through the part that it had just drawn. In tests, a net
#      swing of only ~200 degrees, in a window the size of the active road, was
#      already sufficient to cause a crossing.
#
# The method that works: track the minimum and maximum heading in a recent
# window of TURN_LIMIT_WINDOW_ARCLEN of travel. The window is sized to include
# all of the active road. Clamp every new heading, so that the range
# (max - min) never exceeds TURN_LIMIT_RADIANS. This limits how far the
# *instantaneous* heading can move from its own recent trend in each direction,
# not only the net change. That is what really prevents a hook or a loop. It
# still permits smooth curves, forks, and gentle S-bends.
#
# Tests found zero crossings across 40 seeds x 40 simulated minutes of
# continuous generation with the earlier (per-sample) version of this
# mechanism. The current version, with a window by arc length, is equivalent.
# It only uses chunks instead of fixed-size steps.
TURN_LIMIT_WINDOW_ARCLEN = GENERATE_AHEAD + TRAIL_BEHIND
TURN_LIMIT_RADIANS = 2.2  # a heading range of ~126 degrees is permitted in the window

# --- Forks (the road splits into two paths that later rejoin) ---
# FORK_CHANCE is high for now, so that forks are easy to see in tests. Decrease
# it again (for example, to 0.01-0.03) when the feel is correct.
FORK_CHANCE = 0.15                    # probability for each chunk that a fork starts
FORK_COOLDOWN_CHUNKS = 6              # minimum number of chunks between forks
FORK_MIN_CHUNKS_BEFORE_REJOIN = 3     # the branch must diverge for at least this many chunks first
FORK_MAX_CHUNKS_BEFORE_REJOIN = 9     # at this many chunks, force the rejoin decision
REJOIN_CHANCE = 0.35                  # probability for each eligible chunk of a decision to rejoin
REJOIN_APPROACH_CHUNKS = 3            # chunks that both paths use to curve into the shared merge node

# The maximum turn of the first chunk of a branch away from the shared fork
# point. All later chunks obey the normal limits again (MAX_CHUNK_TURN and the
# heading window). This turn is intentionally larger than MAX_CHUNK_TURN. Only
# the main path must continue smoothly into itself (the heading window above
# exists for that). A branch has no such requirement and can turn away sharply
# at the parent node.
#
# The size of the turn comes from [FORK_ABRUPT_TURN_MIN, FORK_ABRUPT_TURN_MAX]
# (with a random sign), not from a plain +- range. Without a minimum, a "random"
# turn is just as likely to be near zero. The branch would then go almost
# parallel to the main road that it just left, and overlap it for a short
# distance. FORK_ABRUPT_TURN_MIN guarantees a clean initial separation.
FORK_ABRUPT_TURN_MIN = math.radians(45.0)
FORK_ABRUPT_TURN_MAX = 1.3


@dataclass
class ControlNode:
    """A sparse waypoint. Curves are fit through consecutive control nodes."""

    id: int
    x: float
    y: float
    width: float
    arclen: float  # approximate cumulative arc length at this node

    # False for an edge (the segment that ends at this node) that is made while
    # a fork diverges or converges. Only obstacle_gen.py reads this field (see
    # that file). road_gen itself never reads it.
    obstacles_allowed: bool = False


@dataclass
class Node:
    """One fine sample point on a curve segment, for rendering and placement."""

    id: int
    arclen: float
    x: float
    y: float
    heading: float  # radians
    width: float
    edge_id: int  # id of the ControlNode at the far end of the segment of this sample
    branch: int  # 0 = main path, >0 = a fork branch's id

    def point_at_offset(self, offset: float) -> tuple[float, float]:
        """A point at a lateral offset (perpendicular to the heading) from the
        centerline at this node. A positive offset is to the left of travel.
        Two tasks share this method. One finds the road edges (offset =
        +-width/2, see left_right()). The other steps across the road width to
        rasterize it (see brick_layer._place_node)."""
        px, py = -math.sin(self.heading), math.cos(self.heading)
        return (self.x + px * offset, self.y + py * offset)

    def left_right(self) -> tuple[tuple[float, float], tuple[float, float]]:
        """The (left, right) edge points of the road at this node, at its
        current width."""
        half = self.width / 2.0
        return self.point_at_offset(half), self.point_at_offset(-half)


def _wrap_angle(angle: float) -> float:
    """Wrap to (-pi, pi], so that heading differences take the short way
    around."""
    return (angle + math.pi) % (2 * math.pi) - math.pi


def _smoothstep(t: float) -> float:
    return t * t * (3 - 2 * t)


# Centripetal parameterization (alpha=0.5), not the simpler uniform (alpha=0)
# parameterization. Uniform Catmull-Rom is known to make cusps and
# self-intersections *in one curve segment*. This occurs when the four control
# points do not have equal spacing or a consistent direction. A fork or merge
# chunk is exactly such a case. An early version of this file had this problem
# on a curve that was expected to be smooth. The heading jumped more than 90
# degrees between two adjacent fine samples. Centripetal parameterization is
# the standard, well-documented fix for this problem.
CATMULL_ROM_ALPHA = 0.5


def _centripetal_knots(p0, p1, p2, p3):
    def step(prev_t, a, b):
        dist = math.hypot(b[0] - a[0], b[1] - a[1])
        return prev_t + max(dist, 1e-6) ** CATMULL_ROM_ALPHA

    t0 = 0.0
    t1 = step(t0, p0, p1)
    t2 = step(t1, p1, p2)
    t3 = step(t2, p2, p3)
    return t0, t1, t2, t3


def _centripetal_eval(p0, p1, p2, p3, knots, t: float):
    """The point at local parameter t in [0, 1] on the segment between p1 and
    p2. p0 and p3 are the neighbor control points that give the tangent
    context. Each p is an (x, y) tuple."""
    t0, t1, t2, t3 = knots
    tt = t1 + t * (t2 - t1)

    def lerp(a, b, ta, tb):
        f = (tt - ta) / (tb - ta) if tb != ta else 0.0
        return (a[0] + (b[0] - a[0]) * f, a[1] + (b[1] - a[1]) * f)

    a1 = lerp(p0, p1, t0, t1)
    a2 = lerp(p1, p2, t1, t2)
    a3 = lerp(p2, p3, t2, t3)
    b1 = lerp(a1, a2, t0, t2)
    b2 = lerp(a2, a3, t1, t3)
    return lerp(b1, b2, t1, t2)


class _Chain:
    """One continuous sequence of control nodes (the main path, or a fork
    branch).

    The chain places control nodes one chunk at a time. It samples the curve of
    a chunk [nodes[i], nodes[i+1]] only after nodes[i+2] exists. The reason:
    Catmull-Rom needs a point on each side of a segment for the tangent. Thus,
    sampling is always one chunk behind placement (see try_sample() and
    finalize_sampling()).
    """

    def __init__(self, branch_id: int, rng: random.Random):
        self.branch_id = branch_id
        self.rng = rng
        self.nodes: list[ControlNode] = []
        # _trim_nodes keeps only the few entries of self.nodes that the spline
        # tangents need. placed_nodes keeps every control node in the active
        # window, only so that the visualizer can show them. It is pruned in the
        # same way as samples.
        self.placed_nodes: list[ControlNode] = []
        self.samples: list[Node] = []
        self.heading = 0.0
        self.retired = False
        # True after this chain arrives at a shared fork merge target but still
        # waits for its partner chain. _check_fork_arrival retires a branch
        # only after *both* chains reach the target. This has a meaning only
        # for a branch. Main has no partner and never reads it. Without this
        # flag, a branch that reaches the merge node first would call
        # _extend_freely on the next tick. It would then grow a stray tail past
        # its intended end.
        self.awaiting_retirement = False

        # The distance that the control node walk of *this chain* traveled. It
        # is intentionally separate from every ControlNode.arclen. The arclen of
        # a shared merge target node is only an estimate, set once at the time
        # of the fork decision (see _maybe_start_rejoin). With curvature, the
        # distance that the chain really walks to the node can be a little
        # longer than the estimate. For a short distance, arclen then did not
        # increase. This corrupted the trim of the heading window (below), which
        # assumes a strictly increasing arclen. The effective window silently
        # became wider, and let a reversal of almost 180 degrees occur without a
        # limit at a merge. self._arclen never has this problem, because it is
        # only the previous value plus the real step distance of this chain.
        # (brick_layer and other consumers also assume that ControlNode.arclen
        # never decreases along a chain. For this case,
        # _extend_toward_target gives each chain its own arrival node, with
        # an arclen from the walk of that chain.)
        self._arclen = 0.0
        self._heading_hist: deque = deque()  # (arclen, heading) pairs
        self._sampled_index = 0              # first index not yet sampled

        # Set while the chain converges toward a shared fork merge node.
        self.target_node: Optional[ControlNode] = None
        self.chunks_until_target = 0

    # -- heading safety ------------------------------------------------------

    def _trim_heading_hist(self, current_arclen: float) -> None:
        hist = self._heading_hist
        while hist and hist[0][0] < current_arclen - TURN_LIMIT_WINDOW_ARCLEN:
            hist.popleft()

    def _clamp_heading(self, prospective_heading: float, current_arclen: float) -> float:
        """Clamp the heading, so that (max - min) of the recent heading window
        never exceeds TURN_LIMIT_RADIANS (see the comment on the constants
        block above).

        Use this only for a heading that the code *chooses* (free extension, or
        a blend toward a seek target). For a heading that existing geometry
        already fixes (the exact arrival at a shared merge node), use
        _record_heading instead. A clamp there would make self.heading false: it
        would not match the direction from which the chain really came. This
        once caused a real (not only visual) zigzag at merge points. The next
        "free" turn started from a heading that did not match the incoming
        direction.
        """
        self._trim_heading_hist(current_arclen)
        hist = self._heading_hist
        if hist:
            window_min = min(h for _, h in hist)
            window_max = max(h for _, h in hist)
            prospective_heading = min(prospective_heading, window_min + TURN_LIMIT_RADIANS)
            prospective_heading = max(prospective_heading, window_max - TURN_LIMIT_RADIANS)
        hist.append((current_arclen, prospective_heading))
        return prospective_heading

    def _record_heading(self, heading: float, current_arclen: float) -> None:
        """Record a heading that really occurred, without a change to it."""
        self._trim_heading_hist(current_arclen)
        self._heading_hist.append((current_arclen, heading))

    # -- chunk placement -------------------------------------------------------

    def extend_chunk(self, alloc_control_id, obstacles_allowed: bool) -> None:
        """Place one new control node ahead of the current front of the chain.

        The new node records obstacles_allowed, which obstacle_gen.py reads. It
        is False while a fork diverges or converges, so that an obstacle never
        lands on a part of the road that forks or rejoins. road_gen itself does
        not use it.
        """
        prev = self.nodes[-1]

        if self.target_node is not None:
            new_node, new_heading = self._extend_toward_target(prev, alloc_control_id)
        else:
            new_node, new_heading = self._extend_freely(prev, alloc_control_id, obstacles_allowed)

        self.heading = new_heading
        self.nodes.append(new_node)
        self.placed_nodes.append(new_node)

    def _extend_freely(self, prev: ControlNode, alloc_control_id, obstacles_allowed: bool):
        chunk_length = self.rng.uniform(CHUNK_LENGTH_MIN, CHUNK_LENGTH_MAX)

        # The very first chunk of a branch can turn away sharply. At that time,
        # the branch still has only the one control node that it shares with
        # its parent. All other chunks obey MAX_CHUNK_TURN (see
        # FORK_ABRUPT_TURN_MIN and FORK_ABRUPT_TURN_MAX). The code draws this
        # turn separately from the usual north bias blend below. It is one
        # intentional separation turn, not a step in the continuous random
        # walk. Thus, a bias term must not soften it, because the bias could
        # pull it back into the forbidden range near zero (overlap with main).
        is_fork_kickoff = self.branch_id != 0 and len(self.nodes) == 1
        if is_fork_kickoff:
            magnitude = self.rng.uniform(FORK_ABRUPT_TURN_MIN, FORK_ABRUPT_TURN_MAX)
            raw_turn = magnitude if self.rng.random() < 0.5 else -magnitude
        else:
            deviation_from_north = _wrap_angle(self.heading - NORTH_HEADING)
            raw_turn = -deviation_from_north * NORTH_BIAS_STRENGTH + self.rng.uniform(-MAX_CHUNK_TURN, MAX_CHUNK_TURN)
            raw_turn = max(-MAX_CHUNK_TURN, min(MAX_CHUNK_TURN, raw_turn))
        new_heading = self._clamp_heading(self.heading + raw_turn, self._arclen)
        self._arclen += chunk_length

        new_x = prev.x + math.cos(new_heading) * chunk_length
        new_y = prev.y + math.sin(new_heading) * chunk_length
        new_width = max(MIN_WIDTH, min(MAX_WIDTH,
                                        prev.width + self.rng.uniform(-WIDTH_MAX_NODE_DELTA, WIDTH_MAX_NODE_DELTA)))
        new_node = ControlNode(alloc_control_id(), new_x, new_y, new_width,
                                prev.arclen + chunk_length, obstacles_allowed=obstacles_allowed)
        return new_node, new_heading

    def _extend_toward_target(self, prev: ControlNode, alloc_control_id):
        target = self.target_node
        dx, dy = target.x - prev.x, target.y - prev.y
        seek_heading = math.atan2(dy, dx)
        remaining = self.chunks_until_target

        if remaining <= 1:
            self.target_node = None
            self.chunks_until_target = 0
            self.awaiting_retirement = True
            # self.heading accumulates *without wrap* (like an odometer, not
            # clamped to (-pi, pi]) everywhere else in this class. Because of
            # this, the heading range window in _clamp_heading has a meaning.
            # The minimum and maximum of raw atan2 values have no meaning after
            # the path crosses the +-pi boundary. For example, the window
            # [3.0, -3.0] radians is really a very narrow range, not a large
            # one. seek_heading comes from atan2 and IS wrapped. Thus, add the
            # shortest signed difference to self.heading. Do not assign
            # seek_heading directly. A direct assignment was exactly that bug.
            # It let a real reversal of almost 180 degrees occur at a merge
            # point, with no warning, when the approach heading crossed that
            # boundary.
            new_heading = self.heading + _wrap_angle(seek_heading - self.heading)
            self._record_heading(new_heading, self._arclen)
            self._arclen += math.hypot(dx, dy)
            # target.arclen was only an *estimate*, fixed once at the time of
            # the rejoin decision (see _maybe_start_rejoin) and sized for the
            # usual case of ~REJOIN_APPROACH_CHUNKS steps. A chain can need
            # more steps than that to turn fully onto the target (see
            # _plan_rejoin_chunks). Then its real arclen at this last step can
            # already be larger than the estimate. The arclen sequence of this
            # chain would then decrease at the merge. Every later consumer
            # (most importantly the placement and prune cutoffs of brick_layer)
            # assumes that arclen only increases along a chain.
            #
            # Do not fix this by a write of the corrected value onto the shared
            # `target` object. Main and the branch can arrive on different
            # ticks (see _check_fork_arrival, which waits for both). Also, main
            # (unlike a branch) continues to extend immediately after it
            # arrives. Suppose that main builds its next chunk on
            # target.arclen, and the branch arrives *later* and increases that
            # shared field. The next node of main, already built, would then
            # have a *smaller* arclen than the corrected target before it. That
            # is the same bug, only one node later. Instead, each chain gets
            # its own ControlNode at the shared position, correct for *its own*
            # walk. The arclen records of the two chains never had to agree,
            # only the geometry (x/y/width) on which both converge.
            arrival_node = ControlNode(target.id, target.x, target.y, target.width,
                                        prev.arclen + math.hypot(dx, dy))
            return arrival_node, new_heading

        # The same turn limit for each chunk as in free extension. A chain can
        # drift far from the heading of its target. Without this limit, the
        # chain could then need a very sharp turn in one chunk. This would make
        # a local hairpin that is tight enough to cross the road that it just
        # made. The hairpin would still stay in the (much larger) heading range
        # limit of the window. _plan_rejoin_chunks sizes `remaining` so that
        # this limit usually does not even apply.
        desired_delta = _wrap_angle(seek_heading - self.heading) / remaining
        desired_delta = max(-MAX_CHUNK_TURN, min(MAX_CHUNK_TURN, desired_delta))
        new_heading = self._clamp_heading(self.heading + desired_delta, self._arclen)
        chunk_length = math.hypot(dx, dy) / remaining
        self._arclen += chunk_length

        new_x = prev.x + math.cos(new_heading) * chunk_length
        new_y = prev.y + math.sin(new_heading) * chunk_length
        new_width = max(MIN_WIDTH, min(MAX_WIDTH,
                                        prev.width + self.rng.uniform(-WIDTH_MAX_NODE_DELTA, WIDTH_MAX_NODE_DELTA)))
        new_node = ControlNode(alloc_control_id(), new_x, new_y, new_width, prev.arclen + chunk_length)
        self.chunks_until_target = remaining - 1
        return new_node, new_heading

    # -- sampling into fine, renderable points --------------------------------

    def try_sample(self, alloc_sample_id) -> None:
        while len(self.nodes) >= self._sampled_index + 3:
            i = self._sampled_index
            p1, p2, p3 = self.nodes[i], self.nodes[i + 1], self.nodes[i + 2]
            p0 = self.nodes[i - 1] if i - 1 >= 0 else p1
            self._sample_segment(p0, p1, p2, p3, alloc_sample_id)
            self._sampled_index += 1
        self._trim_nodes()

    def finalize_sampling(self, alloc_sample_id) -> None:
        """Sample each last chunk that will never get a real 'next' node for
        tangent context, because this chain retires now."""
        while len(self.nodes) >= self._sampled_index + 2:
            i = self._sampled_index
            p1, p2 = self.nodes[i], self.nodes[i + 1]
            p0 = self.nodes[i - 1] if i - 1 >= 0 else p1
            p3 = p2  # no real next point: flatten the exit tangent
            self._sample_segment(p0, p1, p2, p3, alloc_sample_id)
            self._sampled_index += 1
        self._trim_nodes()

    def _sample_segment(self, p0, p1, p2, p3, alloc_sample_id) -> None:
        chunk_length = math.hypot(p2.x - p1.x, p2.y - p1.y)
        n = max(MIN_SAMPLES_PER_CHUNK, round(chunk_length / STEP_LENGTH))

        p0t, p1t, p2t, p3t = (p0.x, p0.y), (p1.x, p1.y), (p2.x, p2.y), (p3.x, p3.y)
        knots = _centripetal_knots(p0t, p1t, p2t, p3t)
        heading_eps = 1e-3

        for k in range(1, n + 1):
            t = k / n
            x, y = _centripetal_eval(p0t, p1t, p2t, p3t, knots, t)
            ta, tb = max(0.0, t - heading_eps), min(1.0, t + heading_eps)
            xa, ya = _centripetal_eval(p0t, p1t, p2t, p3t, knots, ta)
            xb, yb = _centripetal_eval(p0t, p1t, p2t, p3t, knots, tb)
            heading = math.atan2(yb - ya, xb - xa) if (xb != xa or yb != ya) else self.heading
            width = p1.width + (p2.width - p1.width) * _smoothstep(t)
            arclen = p1.arclen + (p2.arclen - p1.arclen) * t

            self.samples.append(Node(alloc_sample_id(), arclen, x, y, heading, width, p2.id, self.branch_id))

    def _trim_nodes(self) -> None:
        """Drop control nodes that future tangent lookups no longer need, so
        that the node list of a chain always stays a small, constant size."""
        keep_from = max(0, self._sampled_index - 1)
        if keep_from <= 0:
            return
        self.nodes = self.nodes[keep_from:]
        self._sampled_index -= keep_from


class RoadGenerator:
    """Owns the main chain, one active fork branch at most, and the node life
    cycle."""

    def __init__(self, seed: Optional[int] = None):
        self.rng = random.Random(seed)
        self._next_control_id = 0
        self._next_sample_id = 0
        self._next_branch_id = 1

        self.main = _Chain(0, self.rng)
        start_width = (MIN_WIDTH + MAX_WIDTH) / 2.0
        prior = ControlNode(self._alloc_control_id(), -STEP_LENGTH, 0.0, start_width, -STEP_LENGTH)
        start = ControlNode(self._alloc_control_id(), 0.0, 0.0, start_width, 0.0)
        self.main.nodes = [prior, start]
        self.main.heading = NORTH_HEADING

        self.branches: list[_Chain] = []

        # Fork state machine: 'none' -> 'diverging' -> 'converging' -> 'none'
        self.fork_state = 'none'
        self.fork_branch: Optional[_Chain] = None
        self.fork_cooldown = 0
        self.fork_chunks_elapsed = 0

        self._seed_start()

    # -- id allocation ---------------------------------------------------------

    def _alloc_control_id(self) -> int:
        self._next_control_id += 1
        return self._next_control_id

    def _alloc_sample_id(self) -> int:
        self._next_sample_id += 1
        return self._next_sample_id

    # -- setup -------------------------------------------------------------

    def _seed_start(self) -> None:
        # Make an initial window, so that the visualizer can show something
        # immediately and does not start with an empty screen.
        while self._front_arclen() < GENERATE_AHEAD:
            self._tick()

    def _front_arclen(self) -> float:
        return self.main.samples[-1].arclen if self.main.samples else 0.0

    # -- public API ----------------------------------------------------------

    def update(self, leader_arclen: float) -> None:
        """Advance generation to keep GENERATE_AHEAD of road in front of
        ``leader_arclen``. Prune road that is more than TRAIL_BEHIND behind
        it."""
        while self._front_arclen() < leader_arclen + GENERATE_AHEAD:
            self._tick()
        self._prune(leader_arclen)

    def leader_position(self, leader_arclen: float) -> tuple[float, float, float]:
        """The interpolated (x, y, heading) of the leader on the main path."""
        samples = self.main.samples
        if not samples:
            return (0.0, 0.0, 0.0)
        if leader_arclen <= samples[0].arclen:
            n = samples[0]
            return (n.x, n.y, n.heading)
        for a, b in zip(samples, samples[1:]):
            if a.arclen <= leader_arclen <= b.arclen:
                span = (b.arclen - a.arclen) or 1.0
                t = (leader_arclen - a.arclen) / span
                return (a.x + (b.x - a.x) * t,
                        a.y + (b.y - a.y) * t,
                        a.heading + (b.heading - a.heading) * t)
        n = samples[-1]
        return (n.x, n.y, n.heading)

    def iter_paths(self):
        """Yield (branch_id, samples) for the main path and every active branch."""
        yield 0, self.main.samples
        for branch in self.branches:
            yield branch.branch_id, branch.samples

    def iter_control_nodes(self):
        """Yield (branch_id, control_nodes) for the main path and every active
        branch. Control nodes are the sparse waypoints through which the curves
        go."""
        yield 0, self.main.placed_nodes
        for branch in self.branches:
            yield branch.branch_id, branch.placed_nodes

    def is_branch_retired(self, branch_id: int) -> bool:
        """True after a branch merges into main and stops its extension. From
        then on, its placed_nodes and samples lists do not change (nothing more
        is added). This is important to consumers such as brick_layer, which
        otherwise assume that more data will come."""
        if branch_id == 0:
            return False
        for branch in self.branches:
            if branch.branch_id == branch_id:
                return branch.retired
        return True  # not found: already fully drained and deleted

    def merging_branch_id(self) -> Optional[int]:
        """The branch that merges into main now, from the rejoin decision until
        it retires. Otherwise None.

        Until it retires, the merged part of the road is not final. The code
        samples the last segment of the branch only at retirement, and both
        chains bend sharply into the shared node. brick_layer.py uses this to
        delay shape decisions there (see BrickLayer._merge_hold_from)."""
        return self.fork_branch.branch_id if self.fork_state == 'converging' and self.fork_branch else None

    def stats(self) -> dict:
        return {
            'main_nodes': len(self.main.samples),
            'branch_count': len(self.branches),
            'branch_nodes': sum(len(b.samples) for b in self.branches),
        }

    # -- internals -----------------------------------------------------------

    def _tick(self) -> None:
        self._maybe_start_fork()
        self._maybe_start_rejoin()

        # Edges that are made during a fork are marked as not allowing obstacles
        # (see ControlNode.obstacles_allowed). This keeps obstacles fully off
        # the more complex geometry of the fork and the rejoin. The
        # requirement: an obstacle never lands on a part of the road that
        # intersects or collides. Obstacle placement occurs in a later stage
        # (obstacle_gen.py). road_gen only records this fact.
        obstacles_allowed = self.fork_state == 'none'

        self.main.extend_chunk(self._alloc_control_id, obstacles_allowed)
        self.main.try_sample(self._alloc_sample_id)
        for branch in self.branches:
            if branch.retired or branch.awaiting_retirement:
                continue
            branch.extend_chunk(self._alloc_control_id, obstacles_allowed)
            branch.try_sample(self._alloc_sample_id)

        self._check_fork_arrival()

        if self.fork_cooldown > 0:
            self.fork_cooldown -= 1

    def _maybe_start_fork(self) -> None:
        if self.fork_state != 'none' or self.fork_cooldown > 0:
            return
        if len(self.main.nodes) < 2 or self.rng.random() >= FORK_CHANCE:
            return

        branch = _Chain(self._next_branch_id, self.rng)
        self._next_branch_id += 1
        # Share the last control node of the main chain directly. The branch
        # starts at exactly the same point (no offset jump), and its heading
        # starts equal to the heading of main. But its first chunk can then
        # turn away sharply (see FORK_ABRUPT_TURN_MIN and
        # FORK_ABRUPT_TURN_MAX).
        #
        # The branch intentionally gets only *one* seed node, not two. The very
        # first sampled segment of a chain has no earlier node. Thus, the
        # tangent lookup in try_sample already flattens the entry tangent (p0 =
        # p1). That is exactly the "abrupt entry" behavior that we want. Two
        # seed nodes from main (as in an earlier version) defeat this. They
        # give the first sampled segment of the branch a real p0 one node back.
        # That is the predecessor of the shared fork node *on the main side*.
        # The spline then draws that last part of the main road again, with its
        # tangent bent toward the first new node of the branch. This made a
        # smooth curve out of the parent segment, for any angle between the
        # control nodes, even a very sharp one.
        branch.nodes = [self.main.nodes[-1]]
        branch.heading = self.main.heading

        self.branches.append(branch)
        self.fork_branch = branch
        self.fork_state = 'diverging'
        self.fork_chunks_elapsed = 0

    def _maybe_start_rejoin(self) -> None:
        if self.fork_state != 'diverging':
            return
        self.fork_chunks_elapsed += 1
        ready = self.fork_chunks_elapsed >= FORK_MIN_CHUNKS_BEFORE_REJOIN
        forced = self.fork_chunks_elapsed >= FORK_MAX_CHUNKS_BEFORE_REJOIN
        if not (ready and (forced or self.rng.random() < REJOIN_CHANCE)):
            return

        main_front = self.main.nodes[-1]
        branch_front = self.fork_branch.nodes[-1]
        mid_x = (main_front.x + branch_front.x) / 2.0
        mid_y = (main_front.y + branch_front.y) / 2.0
        heading = self.main.heading
        approach_len = ((CHUNK_LENGTH_MIN + CHUNK_LENGTH_MAX) / 2.0) * REJOIN_APPROACH_CHUNKS

        target = ControlNode(
            self._alloc_control_id(),
            mid_x + math.cos(heading) * approach_len,
            mid_y + math.sin(heading) * approach_len,
            (main_front.width + branch_front.width) / 2.0,
            max(main_front.arclen, branch_front.arclen) + approach_len,
        )

        # The number of chunks that each chain uses to reach the shared target
        # is *not* fixed at REJOIN_APPROACH_CHUNKS. Each chain uses as many
        # chunks as it needs, so that no chunk must turn more sharply than
        # MAX_CHUNK_TURN. A chain that drifted far from the necessary heading
        # only gets more (gentler) chunks to return. A fixed window would force
        # a turn that is too sharp. That originally caused local hairpins that
        # were tight enough to cross the road that was just made.
        self.main.target_node = target
        self.main.chunks_until_target = self._plan_rejoin_chunks(self.main, main_front, target)
        self.fork_branch.target_node = target
        self.fork_branch.chunks_until_target = self._plan_rejoin_chunks(self.fork_branch, branch_front, target)
        self.fork_state = 'converging'

    @staticmethod
    def _plan_rejoin_chunks(chain: '_Chain', front: ControlNode, target: ControlNode) -> int:
        required_heading = math.atan2(target.y - front.y, target.x - front.x)
        angle = abs(_wrap_angle(required_heading - chain.heading))
        return max(REJOIN_APPROACH_CHUNKS, math.ceil(angle / MAX_CHUNK_TURN) + 1)

    def _check_fork_arrival(self) -> None:
        if self.fork_state != 'converging' or self.fork_branch is None:
            return
        if self.main.target_node is not None or self.fork_branch.target_node is not None:
            return  # not yet at the target

        self.fork_branch.finalize_sampling(self._alloc_sample_id)
        self.fork_branch.retired = True
        self.fork_branch = None
        self.fork_state = 'none'
        self.fork_cooldown = FORK_COOLDOWN_CHUNKS

    def _prune(self, leader_arclen: float) -> None:
        cutoff = leader_arclen - TRAIL_BEHIND
        while self.main.samples and self.main.samples[0].arclen < cutoff:
            self.main.samples.pop(0)
        while self.main.placed_nodes and self.main.placed_nodes[0].arclen < cutoff:
            self.main.placed_nodes.pop(0)

        still_active = []
        for branch in self.branches:
            while branch.samples and branch.samples[0].arclen < cutoff:
                branch.samples.pop(0)
            while branch.placed_nodes and branch.placed_nodes[0].arclen < cutoff:
                branch.placed_nodes.pop(0)
            if branch.retired and not branch.samples:
                continue  # fully drained: drop it
            still_active.append(branch)
        self.branches = still_active


if __name__ == "__main__":
    print("road_gen.py is a library module with no visual output of its own.")
    print("Run 'python visualize.py' instead to see the generator in action.")
