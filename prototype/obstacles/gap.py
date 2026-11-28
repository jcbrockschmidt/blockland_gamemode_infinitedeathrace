from __future__ import annotations

from typing import TYPE_CHECKING

from .base import BrickGrid, Obstacle

if TYPE_CHECKING:
    from brick_layer import Cell

# Grid y decreases to the north (see road_gen.NORTH_HEADING). Thus, a "run" of
# 3 consecutive grid y values is 3 bricks in a north-south line. This is true
# whichever end of the run is farther north.
_RUN_LENGTH = 3


class Gap(Obstacle):
    """A missing part of the road. Unlike the other obstacle types, it always
    occupies exactly one control edge (see min_sections and max_sections).

    It is also the only obstacle type (for now) that manipulates the brick grid
    (see modify_bricks())."""

    name = "gap"
    min_sections = 1
    max_sections = 1
    chance = 0.1
    color = (200, 60, 60)
    modifies_bricks = True

    def modify_bricks(self, cells: set[Cell], layer: BrickGrid) -> None:
        """Cut a real gap into the bricks of this obstacle, with a ramp on
        the south (near) side.

        First find a column (fixed grid x) with 3 consecutive full (not wedge)
        bricks in a north-south line, for example:

            ####        ####       but not   ####
            ####   or      #                   ###
            ####        ####                     ###

        Such a part is sufficiently straight for a clean gap. If the obstacle
        has no such column, it is too curved or irregular. Then nothing
        changes: no gap and no ramp.

        Otherwise, the middle brick of that run gives a grid y coordinate.
        Delete every brick on that row, to cut a gap across the full road width
        at that point. This is not limited to the bricks of this obstacle. From
        each of them, walk east and west along the row, and delete each brick,
        as long as there is one. The width footprint of the road does not
        always reach exactly to the true edge brick. For an example, see the
        note in brick_layer.py about a cell that a different chain already
        claimed. Without this walk, a narrow piece of road could stay over the
        gap on one side or both sides.

        Then change every full brick immediately south of (adjacent to) the
        deleted row into a ramp. Thus, there is something to jump from exactly
        at the edge of the gap. The ramp is not on a row of this obstacle that
        is farther south (possibly a brick or two farther back).
        """
        middle_gy = self._find_gap_row(cells, layer)
        if middle_gy is None:
            return

        gap_row = [cell for cell in cells if cell[1] == middle_gy]
        to_delete = set(gap_row)
        frontier = list(gap_row)
        while frontier:
            gx, gy = frontier.pop()
            for neighbor in ((gx - 1, gy), (gx + 1, gy)):
                if neighbor not in to_delete and neighbor in layer.arclen:
                    to_delete.add(neighbor)
                    frontier.append(neighbor)
        for cell in to_delete:
            layer.remove_cell(cell)

        ramp_gy = middle_gy + 1  # south neighbor of the deleted row
        ramp_row = [cell for cell in cells
                    if cell[1] == ramp_gy and layer.shape_of(cell) == 'square']
        for cell in ramp_row:
            layer.set_ramp(cell)

    @staticmethod
    def _find_gap_row(cells: set[Cell], layer: BrickGrid):
        """Find the first (lowest grid x) run of _RUN_LENGTH consecutive, full
        bricks in `cells` that are adjacent north to south. Return the grid y
        of its middle brick. Return None if there is no such run."""
        rows_by_column: dict[int, set[int]] = {}
        for gx, gy in cells:
            rows_by_column.setdefault(gx, set()).add(gy)

        for gx in sorted(rows_by_column):
            rows = rows_by_column[gx]
            for gy in sorted(rows):
                run = [(gx, gy + i) for i in range(_RUN_LENGTH)]
                if all(cell[1] in rows for cell in run) and all(layer.shape_of(cell) == 'square' for cell in run):
                    return gy + _RUN_LENGTH // 2
        return None
