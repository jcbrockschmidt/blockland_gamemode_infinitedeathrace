"""
Base class for track obstacles.

An obstacle occupies a contiguous run of control-node edges along one
chain (main or a branch) -- how many edges is chosen once, per instance,
from [min_sections, max_sections]. See obstacle_gen.py (stage 2 of road
generation) for how instances actually get placed onto edges; this module
only defines what an obstacle type *is*.
"""

from __future__ import annotations

from typing import TYPE_CHECKING, Protocol

if TYPE_CHECKING:
    from collections.abc import Mapping

    from brick_layer import BrickShape, Cell


class BrickGrid(Protocol):
    """Structural contract for what Obstacle.modify_bricks() may do to the
    grid -- exactly the BrickLayer surface gap.py (the only obstacle
    overriding modify_bricks so far) uses. A Protocol instead of importing
    the concrete BrickLayer, so this module documents the boundary without
    depending on brick_layer.py even for type checking."""

    arclen: "Mapping[Cell, float]"

    def remove_cell(self, cell: "Cell") -> None: ...
    def set_ramp(self, cell: "Cell") -> None: ...
    def shape_of(self, cell: "Cell") -> "BrickShape | None": ...


class Obstacle:
    name: str = "obstacle"
    min_sections: int = 1
    max_sections: int = 1

    # Probability, per eligible edge, that this obstacle starts there. Rolled
    # by obstacle_gen.py against a single dice throw shared by all obstacle
    # types, so these should sum to comfortably less than 1.
    chance: float = 0.0

    # Placeholder look for this obstacle type -- see the module docstring in
    # visualize.py for how it's drawn.
    color: tuple[int, int, int] = (255, 255, 255)

    # True for an obstacle type that overrides modify_bricks() to actually
    # change the grid (delete cells, reshape one, ...). brick_layer.py uses
    # this to decide whether it needs to hold this instance's cells back
    # from self.shapes (and thus from ever being rendered/placed) until the
    # whole instance is classified and modify_bricks() has run -- see its
    # docstring. Leave False (the default) for an obstacle that's purely a
    # color/label; holding its cells back would only add needless latency
    # before they're ever shown.
    modifies_bricks: bool = False

    def __init__(self, sections: int):
        self.sections = sections

    def __repr__(self) -> str:
        return f"{type(self).__name__}(sections={self.sections})"

    def modify_bricks(self, cells: set[Cell], layer: BrickGrid) -> None:
        """Called once per obstacle instance, after every brick belonging to
        it has been placed *and* had its shape classified (see
        brick_layer.py's docstring on why that lag matters) but before
        brick_placer.py places anything -- gives an obstacle type a chance
        to alter the grid (delete cells, change a cell's shape, ...) before
        it's ever drawn.

        `cells` is the complete, final set of grid cells belonging to this
        obstacle instance -- across every edge it spans. Mutate `layer`
        through its public helpers (remove_cell, set_ramp, shape_of, ...);
        don't reach into its private state.

        Default: no-op. Most obstacle types don't need this.
        """
        return
