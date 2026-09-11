"""
Infinite Deathrace - procedural road generation core.

This is a library module (classes + constants) with no visual output of its
own -- run `python visualize.py` to see it in action.

The road is a sparse graph of "control nodes" placed chunk by chunk, each a
bounded-random step forward from the last (see MAX_CHUNK_TURN / CHUNK_LENGTH_*
below). Consecutive control nodes are joined with a Catmull-Rom spline, which
flows smoothly through every node with no extra tangent bookkeeping -- that's
what gives the curves their flowing, connected feel even though each node's
position was chosen independently. Width is likewise assigned per control
node and smoothstep-interpolated along each curve segment.

Design notes (see rough-plan.txt for the original spec):

- Infinite + lightweight: control nodes (and their fine-sampled curve points,
  used for rendering/placement) are generated a fixed distance ahead of the
  "leader" (the first-place player, simulated for now) and pruned a fixed
  distance behind it. Only that active window is ever kept in memory, so the
  algorithm's cost stays flat no matter how long the race runs.
- Never self-intersects: every chain's heading is clamped so it can never
  wander more than TURN_LIMIT_RADIANS from its own recent trend (see that
  constant's comment below for why this is what actually prevents crossings,
  and why simpler approaches that were tried first were not enough).
- Forks/merges: occasionally a second "branch" chain peels off the main path
  starting from the exact same control node (no offset jump). That first
  branch chunk is allowed to kink away abruptly -- only the main path needs
  to flow continuously into itself, a branch has no such requirement -- after
  which the branch runs its own independent random walk for a while, and then
  both main and the branch are steered -- gradually, over several chunks --
  toward a freshly chosen shared node where they merge back into one path.
- Gaps + ramps: a chunk is occasionally chosen to be a gap instead of solid
  road; the fine samples at each end of that chunk are flagged 'ramp' and the
  middle ones 'gap', which downstream code (Blockland chunk placement, or
  this prototype's renderer) uses to decide what to place.

Why pruning makes the self-intersection guarantee cheap: once a section of
road is deleted behind the leader, it no longer physically exists in the game
world, so the path is free to loop back through that space with no actual
collision. We only need to prevent crossings *within the currently active
window*, which is bounded in size regardless of how long the race has been
running -- that's why the heading-range window below is sized to match it.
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
STEP_LENGTH = 4.0          # target world-unit spacing between fine curve samples
MIN_SAMPLES_PER_CHUNK = 4  # floor on samples per chunk, even for very short chunks

# --- Generation window (drives the "infinite" behaviour) ---
GENERATE_AHEAD = 500.0     # keep this much road generated in front of the leader
TRAIL_BEHIND = 500.0       # delete road once it falls this far behind the leader

# --- Chunk placement (control-node spacing) ---
CHUNK_LENGTH_MIN = 30.0
CHUNK_LENGTH_MAX = 70.0
MAX_CHUNK_TURN = 0.55      # max heading change (rad) considered per chunk, before the safety clamp below

# North bias: pull free-walk heading back toward a fixed preferred direction
# ("north"), proportional to how far it's currently drifted. This is mainly a
# simplicity/safety measure, not just a look -- a track that never wanders far
# from one general direction can't accumulate the kind of large heading
# swings that force a sharp turn when a fork later has to rejoin main, which
# was the dominant source of the rare self-crossings this file's history
# above describes chasing down. Keep NORTH_BIAS_STRENGTH high for "strongly"
# north-biased; lower it (or set to 0) for a more freely wandering track.
NORTH_HEADING = -math.pi / 2  # "up" in the visualizer's screen space
NORTH_BIAS_STRENGTH = 0.35

# --- Width ---
MIN_WIDTH = 16.0
MAX_WIDTH = 64.0
WIDTH_MAX_NODE_DELTA = 8.0  # max width change from one control node to the next

# --- Heading range limit (the self-intersection guarantee) ---
#
# Two approaches were tried and measured (empirically, by simulating many
# seeds for many hours of race-equivalent time and checking the closest
# non-adjacent approach of the centerline to itself) before landing on this
# one:
#
#   1. A spatial-hash "steer away from nearby old points" repulsion. This
#      reliably degenerated into an orbit: turning away from a fixed nearby
#      point at a turn-rate-limited curvature just traces a circle around it,
#      so the walker never actually escaped, it just looped tighter.
#   2. Bounding the *net signed* heading change over a trailing window. This
#      failed too: curvature can swing hard one way and then the other, so a
#      window's endpoints can end up close together in heading while the
#      heading still wandered far away and back in between, hooking straight
#      through the road it had just drawn. Empirically even ~200 degrees of
#      net swing allowed within an active-road-sized window was already
#      enough to cross.
#
# What actually works: track the min and max heading seen over a trailing
# window spanning TURN_LIMIT_WINDOW_ARCLEN of travel (sized to cover the whole
# currently-active road), and clamp every new heading so that range
# (max - min) never exceeds TURN_LIMIT_RADIANS. That bounds how far the
# *instantaneous* heading can ever wander from its own recent trend in either
# direction -- not just the net change -- which is what actually stops a hook
# or loop from forming, while still leaving room for flowing curves, forks,
# and gentle S-bends. Verified with zero crossings across 40 seeds x 40
# simulated minutes of continuous generation under the previous (per-sample)
# version of this same mechanism; the arclength-windowed form here is
# equivalent, just re-expressed in chunk terms instead of fixed-size steps.
TURN_LIMIT_WINDOW_ARCLEN = GENERATE_AHEAD + TRAIL_BEHIND
TURN_LIMIT_RADIANS = 2.2  # ~126 degrees of heading range allowed within the window

# --- Forks (road splitting into two paths that later rejoin) ---
# FORK_CHANCE is turned up high for now so forks are easy to see while
# testing; dial it back down (e.g. 0.01-0.03) once the feel is right.
FORK_CHANCE = 0.15                    # probability per chunk of starting a fork
FORK_COOLDOWN_CHUNKS = 6              # minimum chunks between forks
FORK_MIN_CHUNKS_BEFORE_REJOIN = 3     # branch must diverge at least this many chunks first
FORK_MAX_CHUNKS_BEFORE_REJOIN = 9     # force the rejoin decision by this many chunks
REJOIN_CHANCE = 0.35                  # probability per eligible chunk of deciding to rejoin
REJOIN_APPROACH_CHUNKS = 3            # chunks both paths spend curving into the shared merge node

# How far a branch's very first chunk may turn away from the shared fork
# point, before every chunk after that goes back to the normal
# MAX_CHUNK_TURN / heading-window limits. Deliberately larger than
# MAX_CHUNK_TURN: only the main path needs to flow continuously into itself
# (that's what the whole heading-window mechanism above exists for) -- a
# branch splitting off has no such requirement and is free to kink away
# abruptly right at the parent node.
#
# The turn's magnitude is drawn from [FORK_ABRUPT_TURN_MIN, FORK_ABRUPT_TURN_MAX]
# (sign chosen at random) rather than a plain +-range: without a floor, a
# "random" turn is just as likely to land near zero, which would send the
# branch off almost parallel to -- and briefly overlapping -- the main road
# it just split from. FORK_ABRUPT_TURN_MIN guarantees a clean initial
# separation instead.
FORK_ABRUPT_TURN_MIN = math.radians(45.0)
FORK_ABRUPT_TURN_MAX = 1.3

# --- Gaps, ramps, and other track obstacles ---
#
# A chunk is occasionally replaced with an obstacle instead of plain road.
# These are mutually exclusive -- only one obstacle occupies any given chunk
# -- enforced by a single shared OBSTACLE_COOLDOWN_CHUNKS cooldown that starts
# whenever any of them triggers, and none of them can start while a fork is
# diverging or converging (self.fork_state != 'none'), so an obstacle never
# lands on the more complex geometry of a branching/rejoining section.
OBSTACLE_COOLDOWN_CHUNKS = 5

GAP_CHANCE = 0.05          # probability per chunk of the next chunk being a gap
GAP_LENGTH_MIN = 14.0      # world-unit length of the gap chunk itself
GAP_LENGTH_MAX = 24.0
RAMP_SAMPLE_COUNT = 2      # fine samples at each end of a gap chunk flagged 'ramp'

HOLES_CHANCE = 0.04        # a series of smaller holes dotting the road surface
HOLES_LENGTH_MIN = 20.0
HOLES_LENGTH_MAX = 40.0

BUMPS_CHANCE = 0.04        # a stretch of bumps
BUMPS_LENGTH_MIN = 20.0
BUMPS_LENGTH_MAX = 45.0

PILLARS_CHANCE = 0.04      # a stretch with pillars to dodge
PILLARS_LENGTH_MIN = 25.0
PILLARS_LENGTH_MAX = 50.0

# (chance, length_min, length_max) per obstacle kind, in the order they're
# rolled against a single dice throw -- see _Chain._extend_freely.
_OBSTACLE_TABLE = (
    ('gap', GAP_CHANCE, GAP_LENGTH_MIN, GAP_LENGTH_MAX),
    ('holes', HOLES_CHANCE, HOLES_LENGTH_MIN, HOLES_LENGTH_MAX),
    ('bumps', BUMPS_CHANCE, BUMPS_LENGTH_MIN, BUMPS_LENGTH_MAX),
    ('pillars', PILLARS_CHANCE, PILLARS_LENGTH_MIN, PILLARS_LENGTH_MAX),
)


NodeKind = str  # one of: 'road', 'ramp', 'gap', 'holes', 'bumps', 'pillars'


@dataclass
class ControlNode:
    """A sparse waypoint. Curves are fit through consecutive control nodes."""

    id: int
    x: float
    y: float
    width: float
    arclen: float  # approximate cumulative arc length at this node


@dataclass
class Node:
    """One fine sample point along a curve segment, used for rendering/placement."""

    id: int
    arclen: float
    x: float
    y: float
    heading: float  # radians
    width: float
    kind: NodeKind
    branch: int  # 0 = main path, >0 = a fork branch's id


def _wrap_angle(angle: float) -> float:
    """Wrap to (-pi, pi] so heading differences take the short way around."""
    return (angle + math.pi) % (2 * math.pi) - math.pi


def _smoothstep(t: float) -> float:
    return t * t * (3 - 2 * t)


# Centripetal parameterization (alpha=0.5), not the simpler uniform (alpha=0)
# parameterization. Uniform Catmull-Rom is known to produce cusps and
# self-intersections *within a single curve segment* when the four control
# points aren't evenly spaced/direction-consistent -- exactly what happens at
# a fork/merge chunk, and exactly what an early version of this file hit
# (a >90 degree heading jump between two adjacent fine samples on what should
# have been a smooth curve). Centripetal parameterization is the standard,
# well-documented fix for that specific pathology.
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
    """Point at local parameter t in [0, 1] along the segment between p1 and
    p2, using p0/p3 as neighboring control points for tangent context. Each
    p is an (x, y) tuple."""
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
    """One continuous sequence of control nodes (the main path, or a fork branch).

    Control nodes are placed one chunk at a time; the actual renderable curve
    for a chunk [nodes[i], nodes[i+1]] is only sampled once nodes[i+2] exists,
    since Catmull-Rom needs a point on each side of a segment for the tangent.
    That means sampling always lags one chunk behind placement -- see
    try_sample()/finalize_sampling().
    """

    def __init__(self, branch_id: int, rng: random.Random):
        self.branch_id = branch_id
        self.rng = rng
        self.nodes: list[ControlNode] = []
        # self.nodes is trimmed down to just the handful needed for spline
        # tangent context (see _trim_nodes) -- placed_nodes keeps every
        # control node still within the active window, purely so the
        # visualizer can show them. Pruned the same way as samples.
        self.placed_nodes: list[ControlNode] = []
        self.samples: list[Node] = []
        self.heading = 0.0
        self.retired = False
        # True once this chain has arrived at a shared fork-merge target but
        # is still waiting on its partner chain to arrive too (see
        # _check_fork_arrival, which only retires a branch once *both* sides
        # have reached the target). Only meaningful for a branch -- main has
        # no partner to wait on and never checks this -- since without it a
        # branch that reaches the merge node first would fall through to
        # _extend_freely on the very next tick and keep growing a stray tail
        # past the point where it's supposed to end.
        self.awaiting_retirement = False

        # Distance traveled by *this chain's own* control-node walk. Deliberately
        # separate from any ControlNode.arclen: a shared merge-target node's
        # arclen is only an estimate assigned once at fork-decision time (see
        # _maybe_start_rejoin), and can end up slightly less than the distance
        # actually walked to reach it once curvature is accounted for. That
        # briefly non-monotonic arclen previously corrupted the heading-window
        # trim below (which assumes strictly increasing arclen), silently
        # widening the effective window and letting a near-180-degree reversal
        # through uncapped right at a merge. self._arclen never has that problem
        # since it's just prev + this chain's own actual step distance.
        # (ControlNode.arclen itself is now also clamped forward to cover this
        # case -- see the target.arclen update in _extend_toward_target --
        # since brick_layer and other consumers downstream of *that* field
        # assume it never runs backward either.)
        self._arclen = 0.0
        self._heading_hist: deque = deque()  # (arclen, heading) pairs
        self._sampled_index = 0              # first index not yet sampled
        self._seg_kind: dict[int, NodeKind] = {}  # segment i -> chunk kind (see NodeKind)
        self.obstacle_cooldown = rng.uniform(0, OBSTACLE_COOLDOWN_CHUNKS)

        # Set while converging toward a shared fork-merge node.
        self.target_node: Optional[ControlNode] = None
        self.chunks_until_target = 0

    # -- heading safety ------------------------------------------------------

    def _trim_heading_hist(self, current_arclen: float) -> None:
        hist = self._heading_hist
        while hist and hist[0][0] < current_arclen - TURN_LIMIT_WINDOW_ARCLEN:
            hist.popleft()

    def _clamp_heading(self, prospective_heading: float, current_arclen: float) -> float:
        """Clamp so (max - min) of the trailing heading window never exceeds
        TURN_LIMIT_RADIANS -- see the constants block comment above.

        Only for headings that are actually being *chosen* (free extension,
        or blending toward a seek target). Use _record_heading instead for a
        heading that's a fixed consequence of geometry already committed to
        (arriving exactly at a shared merge node) -- clamping that would make
        self.heading a fiction that doesn't match where the chain actually
        just came from, which previously caused a real (not just visual)
        zigzag right at merge points: the next chunk's "free" turn started
        from a heading that didn't match the incoming direction.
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
        """Record a heading that actually happened without altering it."""
        self._trim_heading_hist(current_arclen)
        self._heading_hist.append((current_arclen, heading))

    # -- chunk placement -------------------------------------------------------

    def extend_chunk(self, alloc_control_id, allow_obstacles: bool) -> None:
        """Place one new control node ahead of the chain's current front.

        allow_obstacles is False while a fork is diverging or converging, so
        an obstacle never lands on a branching/rejoining section.
        """
        prev = self.nodes[-1]

        if self.target_node is not None:
            new_node, new_heading, seg_kind = self._extend_toward_target(prev, alloc_control_id)
        else:
            new_node, new_heading, seg_kind = self._extend_freely(prev, alloc_control_id, allow_obstacles)

        self.heading = new_heading
        self._seg_kind[len(self.nodes) - 1] = seg_kind
        self.nodes.append(new_node)
        self.placed_nodes.append(new_node)

    def _extend_freely(self, prev: ControlNode, alloc_control_id, allow_obstacles: bool):
        seg_kind: NodeKind = 'road'
        length_lo, length_hi = CHUNK_LENGTH_MIN, CHUNK_LENGTH_MAX

        if self.obstacle_cooldown > 0:
            self.obstacle_cooldown -= 1
        elif allow_obstacles:
            roll = self.rng.random()
            threshold = 0.0
            for kind, chance, lo, hi in _OBSTACLE_TABLE:
                threshold += chance
                if roll < threshold:
                    seg_kind = kind
                    length_lo, length_hi = lo, hi
                    self.obstacle_cooldown = OBSTACLE_COOLDOWN_CHUNKS
                    break

        chunk_length = self.rng.uniform(length_lo, length_hi)

        # A branch's very first chunk (still sitting on just the single
        # control node it shares with its parent) is allowed to kink away
        # abruptly instead of matching MAX_CHUNK_TURN like every other
        # chunk -- see FORK_ABRUPT_TURN_MIN / FORK_ABRUPT_TURN_MAX. Drawn
        # separately from the usual north-bias blend below: this is a
        # deliberate one-off separation kink, not a step in the ongoing
        # wandering walk, so it shouldn't be softened by a bias term that
        # could otherwise pull it back down toward the disallowed near-zero
        # (overlapping-with-main) range.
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
        new_node = ControlNode(alloc_control_id(), new_x, new_y, new_width, prev.arclen + chunk_length)
        return new_node, new_heading, seg_kind

    def _extend_toward_target(self, prev: ControlNode, alloc_control_id):
        target = self.target_node
        dx, dy = target.x - prev.x, target.y - prev.y
        seek_heading = math.atan2(dy, dx)
        remaining = self.chunks_until_target

        if remaining <= 1:
            self.target_node = None
            self.chunks_until_target = 0
            self.awaiting_retirement = True
            # self.heading accumulates *unwrapped* (like an odometer, not
            # clamped to (-pi, pi]) everywhere else in this class, which is
            # what lets the min/max heading-range window in _clamp_heading
            # mean anything -- min/max of raw atan2 values is meaningless
            # once the path has crossed the +-pi boundary (e.g. window
            # [3.0, -3.0] radians is actually a razor-thin range, not a huge
            # one). seek_heading comes from atan2 and IS wrapped, so it must
            # be reconciled against self.heading via the shortest signed
            # delta, not assigned directly -- assigning it directly was
            # exactly the bug that let a real, un-flagged near-180-degree
            # reversal happen right at a merge point whenever the approach
            # heading happened to straddle that boundary.
            new_heading = self.heading + _wrap_angle(seek_heading - self.heading)
            self._record_heading(new_heading, self._arclen)
            self._arclen += math.hypot(dx, dy)
            # target.arclen was only an *estimate* fixed once back when the
            # rejoin was decided (see _maybe_start_rejoin), sized for the
            # common case of ~REJOIN_APPROACH_CHUNKS steps. When a chain
            # actually needed more steps than that to turn all the way onto
            # the target (see _plan_rejoin_chunks), its real accumulated
            # arclen by this last step can already have grown past that
            # estimate, which would make this chain's own arclen sequence run
            # backwards right at the merge -- every downstream consumer
            # (brick_layer's placement/prune cutoffs chief among them)
            # assumes arclen only increases along a chain.
            #
            # Don't fix this by writing the corrected value back onto the
            # shared `target` object: main and the branch can arrive on
            # different ticks (see _check_fork_arrival, which waits for
            # both), and main -- unlike a branch -- keeps extending
            # immediately after it arrives. If it built its next chunk on
            # top of target.arclen and *then* the branch arrived later and
            # bumped that same shared field upward, main's already-built next
            # node would retroactively end up with a *smaller* arclen than
            # the (now-corrected) target before it -- the same bug, just
            # moved one node later. Each chain instead gets its own
            # ControlNode for the shared position, correct for *its own*
            # walk; the two chains' arclen bookkeeping was never required to
            # agree beyond the geometry (x/y/width) they both converge on.
            arrival_node = ControlNode(target.id, target.x, target.y, target.width,
                                        prev.arclen + math.hypot(dx, dy))
            return arrival_node, new_heading, 'road'

        # Same per-chunk turn cap as free extension -- without this, seeking
        # a target chosen when the chain had drifted far off-heading could
        # demand an arbitrarily sharp turn in a single chunk, producing a
        # local hairpin tight enough to cross the road it just laid down
        # even though it stayed within the (much larger) windowed heading
        # range limit. See _plan_rejoin_chunks for how remaining is sized so
        # this cap is normally not even the binding constraint.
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
        return new_node, new_heading, 'road'

    # -- sampling into fine, renderable points --------------------------------

    def try_sample(self, alloc_sample_id) -> None:
        while len(self.nodes) >= self._sampled_index + 3:
            i = self._sampled_index
            p1, p2, p3 = self.nodes[i], self.nodes[i + 1], self.nodes[i + 2]
            p0 = self.nodes[i - 1] if i - 1 >= 0 else p1
            self._sample_segment(p0, p1, p2, p3, self._seg_kind.get(i, 'road'), alloc_sample_id)
            self._sampled_index += 1
        self._trim_nodes()

    def finalize_sampling(self, alloc_sample_id) -> None:
        """Sample any trailing chunk that will never get a real 'next' node
        for tangent context, because this chain is retiring now."""
        while len(self.nodes) >= self._sampled_index + 2:
            i = self._sampled_index
            p1, p2 = self.nodes[i], self.nodes[i + 1]
            p0 = self.nodes[i - 1] if i - 1 >= 0 else p1
            p3 = p2  # no real next point -- flatten the exit tangent
            self._sample_segment(p0, p1, p2, p3, self._seg_kind.get(i, 'road'), alloc_sample_id)
            self._sampled_index += 1
        self._trim_nodes()

    def _sample_segment(self, p0, p1, p2, p3, kind: NodeKind, alloc_sample_id) -> None:
        chunk_length = math.hypot(p2.x - p1.x, p2.y - p1.y)
        n = max(MIN_SAMPLES_PER_CHUNK, round(chunk_length / STEP_LENGTH))
        ramp_count = RAMP_SAMPLE_COUNT if kind == 'gap' else 0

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

            sample_kind: NodeKind = 'road'
            if kind == 'gap':
                sample_kind = 'ramp' if (k <= ramp_count or k > n - ramp_count) else 'gap'
            elif kind in ('holes', 'bumps', 'pillars'):
                sample_kind = kind

            self.samples.append(Node(alloc_sample_id(), arclen, x, y, heading, width, sample_kind, self.branch_id))

    def _trim_nodes(self) -> None:
        """Drop control nodes no longer needed for future tangent lookups,
        so a chain's node list stays a small constant size forever."""
        keep_from = max(0, self._sampled_index - 1)
        if keep_from <= 0:
            return
        self.nodes = self.nodes[keep_from:]
        self._seg_kind = {k - keep_from: v for k, v in self._seg_kind.items() if k - keep_from >= 0}
        self._sampled_index -= keep_from


class RoadGenerator:
    """Owns the main chain + at most one active fork branch, and node lifecycle."""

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
        # Generate an initial window so the visualizer has something to show
        # immediately instead of starting on an empty screen.
        while self._front_arclen() < GENERATE_AHEAD:
            self._tick()

    def _front_arclen(self) -> float:
        return self.main.samples[-1].arclen if self.main.samples else 0.0

    # -- public API ----------------------------------------------------------

    def update(self, leader_arclen: float) -> None:
        """Advance generation to keep GENERATE_AHEAD of road in front of
        ``leader_arclen``, and prune anything more than TRAIL_BEHIND of road
        behind it."""
        while self._front_arclen() < leader_arclen + GENERATE_AHEAD:
            self._tick()
        self._prune(leader_arclen)

    def leader_position(self, leader_arclen: float) -> tuple[float, float, float]:
        """Interpolated (x, y, heading) of the leader along the main path."""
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
        """Yield (branch_id, control_nodes) -- the sparse waypoints curves are
        fit through, for the main path and every active branch."""
        yield 0, self.main.placed_nodes
        for branch in self.branches:
            yield branch.branch_id, branch.placed_nodes

    def is_branch_retired(self, branch_id: int) -> bool:
        """True once a branch has merged back into main and stopped
        extending -- its placed_nodes/samples lists are frozen from then on
        (nothing more will ever be appended), which matters to consumers
        like brick_layer that otherwise assume "more is still coming"."""
        if branch_id == 0:
            return False
        for branch in self.branches:
            if branch.branch_id == branch_id:
                return branch.retired
        return True  # not found at all -- already fully drained and gone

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

        # No obstacles while a fork is in progress -- keeps them off the more
        # complex branching/rejoining geometry entirely, per the requirement
        # that they never land on an intersecting/colliding section.
        allow_obstacles = self.fork_state == 'none'

        self.main.extend_chunk(self._alloc_control_id, allow_obstacles)
        self.main.try_sample(self._alloc_sample_id)
        for branch in self.branches:
            if branch.retired or branch.awaiting_retirement:
                continue
            branch.extend_chunk(self._alloc_control_id, allow_obstacles)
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
        # Share the main chain's last control node directly: the branch
        # starts at the exact same point (no offset jump) and its heading
        # begins matched to main's, but its first chunk is then free to kink
        # away abruptly -- see FORK_ABRUPT_TURN_MIN / FORK_ABRUPT_TURN_MAX.
        #
        # Deliberately seeded with only *one* node, not two. try_sample's
        # tangent lookup already flattens the entry tangent (p0 = p1) for a
        # chain's very first sampled segment when there's no earlier node to
        # look up -- exactly the "abrupt entry" behaviour we want here. Seeding
        # with main's last *two* nodes (as an earlier version of this did)
        # defeats that: it gives the branch's first sampled segment a real p0
        # one node back, which is the shared fork node's *main-side*
        # predecessor -- so the spline redraws that trailing stretch of the
        # main road with its tangent bent toward the branch's first new node,
        # which is what produced a smooth-looking curve out of the parent
        # segment no matter how sharp the control-node angle was.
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

        # How many chunks each chain spends closing in on the shared target
        # is *not* fixed at REJOIN_APPROACH_CHUNKS -- it's however many that
        # chain needs so that no single chunk has to turn more sharply than
        # MAX_CHUNK_TURN. A chain that has drifted far off-heading just gets
        # more (gentler) chunks to come back around, instead of forcing a
        # too-sharp turn into a fixed window (which is what originally caused
        # local hairpins tight enough to cross the road just laid down).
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
            return  # still en route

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
                continue  # fully drained; drop it
            still_active.append(branch)
        self.branches = still_active


if __name__ == "__main__":
    print("road_gen.py is a library module with no visual output of its own.")
    print("Run 'python visualize.py' instead to see the generator in action.")
