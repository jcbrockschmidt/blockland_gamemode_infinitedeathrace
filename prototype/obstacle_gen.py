"""
Infinite Deathrace - obstacle placement (stage 2 of road generation).

Stage 1 (road_gen.py) produces the road itself -- control nodes, width,
branches -- with no awareness of obstacles at all. This module walks the
control nodes stage 1 hands out and decides which spans of control-node
*edges* (the segment between one control node and the next) are occupied
by an obstacle, using the obstacle types registered in the `obstacles`
package. It never feeds anything back into stage 1: chunk length, heading,
width, forks, etc. are entirely road_gen's decision, unaffected by whether
an edge ends up hosting an obstacle.

An edge is identified by the id of the control node at its far end
(ControlNode.id), which road_gen already hands out uniquely across every
chain. Obstacles never overlap: each edge hosts at most one obstacle, and
placement keeps a cooldown of plain-road edges between one obstacle and
the next (per chain). Obstacles also never start on an edge where
ControlNode.obstacles_allowed is False -- road_gen sets that to False for
edges created while a fork is diverging/converging, keeping obstacles off
that more complex branching/rejoining geometry entirely.

Downstream code (this prototype's visualizer, or eventually Blockland
brick placement) queries obstacle_at(branch_id, edge_id) to find out
whether/what obstacle a given fine sample's edge belongs to -- see
road_gen.Node.edge_id. Brick placement itself (brick_layer.py /
brick_placer.py) never consults this: bricks are placed the same way
regardless of what obstacles land on top of them.
"""

from __future__ import annotations

import random
from typing import Optional

from obstacles import OBSTACLE_CLASSES, Obstacle
from road_gen import ControlNode, RoadGenerator

# Minimum number of plain-road edges kept between the end of one obstacle
# and the start of the next, per chain.
OBSTACLE_COOLDOWN_EDGES = 5


class _PendingObstacle:
    def __init__(self, obstacle: Obstacle):
        self.obstacle = obstacle
        self.edges_placed = 1  # the edge it was rolled on already counts as one


class _ChainObstacles:
    """Obstacle-placement state for one chain (main or a single branch)."""

    def __init__(self, rng: random.Random):
        self.rng = rng
        self._cooldown = rng.uniform(0, OBSTACLE_COOLDOWN_EDGES)
        self._pending: Optional[_PendingObstacle] = None
        self.by_edge_id: dict[int, Obstacle] = {}

    def consider_edge(self, control_node: ControlNode) -> None:
        edge_id = control_node.id

        if self._pending is not None:
            self.by_edge_id[edge_id] = self._pending.obstacle
            self._pending.edges_placed += 1
            if self._pending.edges_placed >= self._pending.obstacle.sections:
                self._pending = None
                self._cooldown = OBSTACLE_COOLDOWN_EDGES
            return

        if not control_node.obstacles_allowed:
            return
        if self._cooldown > 0:
            self._cooldown -= 1
            return

        roll = self.rng.random()
        threshold = 0.0
        for cls in OBSTACLE_CLASSES:
            threshold += cls.chance
            if roll >= threshold:
                continue
            sections = self.rng.randint(cls.min_sections, cls.max_sections)
            obstacle = cls(sections)
            self.by_edge_id[edge_id] = obstacle
            if sections <= 1:
                self._cooldown = OBSTACLE_COOLDOWN_EDGES
            else:
                self._pending = _PendingObstacle(obstacle)
            return


class ObstacleGenerator:
    """Owns per-chain obstacle placement, mirroring RoadGenerator's own
    main-chain-plus-branches structure. Call update() once per tick, right
    after RoadGenerator.update()."""

    def __init__(self, seed: Optional[int] = None):
        self.rng = random.Random(seed)
        self._chains: dict[int, _ChainObstacles] = {}
        self._last_seen_id: dict[int, int] = {}

    def update(self, gen: RoadGenerator) -> None:
        live_branch_ids = set()
        for branch_id, control_nodes in gen.iter_control_nodes():
            live_branch_ids.add(branch_id)
            chain = self._chains.setdefault(branch_id, _ChainObstacles(self.rng))
            last_seen = self._last_seen_id.get(branch_id, -1)
            for node in control_nodes:
                if node.id <= last_seen:
                    continue
                chain.consider_edge(node)
                last_seen = node.id
            self._last_seen_id[branch_id] = last_seen

        for branch_id in list(self._chains.keys()):
            if branch_id not in live_branch_ids:
                del self._chains[branch_id]
                self._last_seen_id.pop(branch_id, None)

    def obstacle_at(self, branch_id: int, edge_id: int) -> Optional[Obstacle]:
        chain = self._chains.get(branch_id)
        return chain.by_edge_id.get(edge_id) if chain else None
