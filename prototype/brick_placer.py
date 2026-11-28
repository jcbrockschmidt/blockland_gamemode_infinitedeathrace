"""
Stage 4 of road generation: takes the brick grid that brick_layer.py (stage 3)
builds, and places the real bricks.

In this prototype, to "place" a brick is to draw it on screen. There is no
Blockland world yet in which to spawn a Brick object. A real integration would
replace place_bricks() with code that spawns one Brick for each grid cell
(square or corner wedge, as in BrickLayer.shapes). That code would use the same
grid that this module reads.

brick_layer.py tags some bricks as part of an obstacle (see its stage 2 tag
pass). This module draws such a brick in the color of the obstacle type, not in
the plain road color. The tag does not change the shape (square or corner
wedge): it is only a color change at placement time. modify_bricks() of an
obstacle can change a brick into a 'ramp' (stage 3, see gap.Gap). A ramp always
has its own color, whichever obstacle tagged it.
"""

from __future__ import annotations

import pygame

import brick_layer

COLOR_BRICK = (120, 122, 130)
COLOR_BRICK_CORNER = (150, 152, 162)
COLOR_BRICK_RAMP = (235, 140, 40)
COLOR_BRICK_EDGE = (70, 72, 78)


def place_bricks(surface, camera, layer: brick_layer.BrickLayer) -> None:
    """Draw every classified brick in `layer` onto `surface`."""
    size = brick_layer.BRICK_SIZE
    for (gx, gy), shape in layer.shapes.items():
        tl = camera.world_to_screen(gx * size, gy * size)
        tr = camera.world_to_screen((gx + 1) * size, gy * size)
        bl = camera.world_to_screen(gx * size, (gy + 1) * size)
        br = camera.world_to_screen((gx + 1) * size, (gy + 1) * size)

        obstacle = layer.obstacles.get((gx, gy))
        if shape == 'ramp':
            points = [tl, tr, br, bl]
            color = COLOR_BRICK_RAMP
        elif shape == 'square':
            points = [tl, tr, br, bl]
            color = obstacle.color if obstacle else COLOR_BRICK
        else:
            cut_corner = shape.rsplit('_', 1)[-1]  # tl / tr / bl / br
            corners = {'tl': tl, 'tr': tr, 'bl': bl, 'br': br}
            points = [pt for key, pt in corners.items() if key != cut_corner]
            color = obstacle.color if obstacle else COLOR_BRICK_CORNER

        pygame.draw.polygon(surface, color, points)
        pygame.draw.polygon(surface, COLOR_BRICK_EDGE, points, 1)
