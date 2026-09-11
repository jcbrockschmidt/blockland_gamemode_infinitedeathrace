"""
Stage 4 of road generation: takes the brick grid built by brick_layer.py
(stage 3) and places the actual bricks.

In this prototype, "placing" a brick means drawing it on screen -- there's
no Blockland world to spawn a Brick object into yet. A real integration
would replace place_bricks() with code that spawns a Brick per grid cell
(square vs. corner wedge per BrickLayer.shapes), using the same grid this
module reads from.

A brick that brick_layer.py tagged as belonging to an obstacle (see its
stage-2 obstacle-tagging pass) is drawn in that obstacle type's color
instead of the plain road color -- its shape (square vs. corner wedge) is
unaffected, this is purely a color swap at placement time. A brick an
obstacle's modify_bricks() turned into a 'ramp' (stage 3, see gap.Gap) gets
its own distinct color regardless of which obstacle tagged it.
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
