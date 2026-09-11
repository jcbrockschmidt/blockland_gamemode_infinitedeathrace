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
    chance = 0.05
    color = (200, 60, 60)

    def modify_bricks(self, cells: set[Cell], layer: BrickLayer) -> None:
        """Cut an actual gap into this obstacle's bricks, with a ramp on
        the south (near) side.

        First look for a column (fixed grid-x) with 3 consecutive full
        (non-wedge) bricks running north-south -- e.g.

            ####        ####       but not   ####
            ####   or      #                    ##
            ####        ####                     ###

        (a straight-enough stretch to cut a clean gap into). If no such
        column exists anywhere in this obstacle, it's too curved/irregular
        and is left alone entirely -- no gap, no ramp.

        Otherwise, the middle brick of that run gives a grid-y coordinate;
        every one of this obstacle's bricks on that row (any column) gets
        deleted, cutting a gap the full width of the road at that point.
        Then every remaining full brick on this obstacle's southmost row
        becomes a ramp, so there's something to jump from.
        """
        middle_gy = self._find_gap_row(cells, layer)
        if middle_gy is None:
            return

        gap_row = [cell for cell in cells if cell[1] == middle_gy]
        for cell in gap_row:
            layer.remove_cell(cell)

        remaining_full = [cell for cell in cells
                           if cell[1] != middle_gy and layer.shape_of(cell) == 'square']
        if not remaining_full:
            return
        south_gy = max(gy for _gx, gy in remaining_full)
        for cell in remaining_full:
            if cell[1] == south_gy:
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
