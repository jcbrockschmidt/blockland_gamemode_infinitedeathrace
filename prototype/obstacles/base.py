"""
Base class for track obstacles.

An obstacle occupies a contiguous run of control node edges on one chain (main
or a branch). The number of edges is selected once for each instance, from
[min_sections, max_sections]. See obstacle_gen.py (stage 2 of road generation)
for how instances are placed onto edges. This module only defines what an
obstacle type *is*.
"""

from __future__ import annotations

from typing import TYPE_CHECKING, Protocol

if TYPE_CHECKING:
    from collections.abc import Mapping

    from brick_layer import BrickShape, Cell


class BrickGrid(Protocol):
    """Structural contract for what Obstacle.modify_bricks() can do to the
    grid. It is exactly the part of the BrickLayer interface that gap.py uses.
    gap.py is the only obstacle that overrides modify_bricks so far. This is a
    Protocol, and not an import of the concrete BrickLayer. Thus, this module
    documents the boundary and does not depend on brick_layer.py, even for type
    checks."""

    arclen: "Mapping[Cell, float]"

    def remove_cell(self, cell: "Cell") -> None: ...
    def set_ramp(self, cell: "Cell") -> None: ...
    def shape_of(self, cell: "Cell") -> "BrickShape | None": ...


class Obstacle:
    name: str = "obstacle"
    min_sections: int = 1
    max_sections: int = 1

    # Probability, for each eligible edge, that this obstacle starts there.
    # obstacle_gen.py compares it with one random roll that all obstacle types
    # share, so the sum of the chances must be well below 1.
    chance: float = 0.0

    # Placeholder look for this obstacle type (see the module docstring in
    # visualize.py for how it is drawn).
    color: tuple[int, int, int] = (255, 255, 255)

    # True for an obstacle type that overrides modify_bricks() to really change
    # the grid (delete cells, reshape one, and so on). brick_layer.py reads
    # this flag. If it is True, brick_layer.py keeps the cells of the instance
    # out of self.shapes, so that nothing renders or places them. It does this
    # until the whole instance is classified and modify_bricks() is complete
    # (see the docstring of brick_layer.py). Leave False (the default) for an
    # obstacle that is only a color or label. A hold of its cells would only
    # delay their first display, with no benefit.
    modifies_bricks: bool = False

    def __init__(self, sections: int):
        self.sections = sections

    def __repr__(self) -> str:
        return f"{type(self).__name__}(sections={self.sections})"

    def modify_bricks(self, cells: set[Cell], layer: BrickGrid) -> None:
        """Called once for each obstacle instance. At that time, every brick of
        the instance is placed *and* has a classified shape, and
        brick_placer.py did not place anything yet. The docstring of
        brick_layer.py tells why that lag is important. The call lets an
        obstacle type change the grid (delete cells, change the shape of a
        cell, and so on) before it is ever drawn.

        `cells` is the complete, final set of grid cells of this obstacle
        instance, across every edge that it spans. Change `layer` only through
        its public helpers (remove_cell, set_ramp, shape_of, and so on). Do not
        access its private state.

        Default: does nothing. Most obstacle types do not need this.
        """
        return
