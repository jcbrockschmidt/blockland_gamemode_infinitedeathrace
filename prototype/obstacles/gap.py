from __future__ import annotations

from typing import TYPE_CHECKING

from .base import Obstacle

if TYPE_CHECKING:
    from brick_layer import BrickLayer, Cell

# Grid-y decreases going north (see road_gen.NORTH_HEADING) -- so a "run" of
# 3 consecutive grid-y values is 3 bricks stacked north-south regardless of
# which end of the run is more north.
_RUN_LENGTH = 3


class Gap(Obstacle):
    """A missing stretch of road. Unlike the other obstacle types this
    always occupies exactly one control edge -- see min/max_sections.

    Also the only obstacle type (for now) that manipulates the brick grid
    -- see modify_bricks()."""

    name = "gap"
    min_sections = 1
    max_sections = 1
    chance = 0.1
    color = (200, 60, 60)
    modifies_bricks = True

    def modify_bricks(self, cells: set[Cell], layer: BrickLayer) -> None:
        """Cut an actual gap into this obstacle's bricks, with a ramp on
        the south (near) side.

        First look for a column (fixed grid-x) with 3 consecutive full
        (non-wedge) bricks running north-south -- e.g.

            ####        ####       but not   ####
            ####   or      #                   ###
            ####        ####                     ###

        (a straight-enough stretch to cut a clean gap into). If no such
        column exists anywhere in this obstacle, it's too curved/irregular
        and is left alone entirely -- no gap, no ramp.

        Otherwise, the middle brick of that run gives a grid-y coordinate;
        every brick on that row gets deleted, cutting a gap the full width
        of the road at that point. That's not limited to this obstacle's
        own bricks: starting from each of them, this walks east and west
        along the row, deleting whatever brick it finds, for as long as
        there is one -- the road's width-footprint doesn't always reach
        exactly to the true edge brick (see e.g. brick_layer.py's note on a
        cell already claimed by a different chain), which would otherwise
        leave a sliver of road hanging over the gap on one or both sides.
        Then every full brick immediately south of (adjacent to) that now-
        deleted row becomes a ramp, so there's something to jump from right
        at the gap's edge -- not some other, further-south row of this same
        obstacle, which could be a brick or two further back.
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
    def _find_gap_row(cells: set[Cell], layer: BrickLayer):
        """Return the grid-y of the middle brick of the first (lowest
        grid-x) run of _RUN_LENGTH consecutive, full, north-south-adjacent
        bricks found within `cells` -- or None if no such run exists."""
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
