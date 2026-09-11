"""
Real-time visualizer for the Infinite Deathrace road generation algorithm.

Run:
    pip install -r requirements.txt
    python visualize.py

Controls:
    Up/Down      spezooed up / slow down the simulated leader
    +/-          m in / out
    Space        pause / resume
    B            toggle brick-grid view (see brick_layer.py)
    D            toggle debug overlay (fine sample dots)
    R            reseed / restart with a new random track
    Esc / close  quit
"""

from __future__ import annotations

import math
import sys

import pygame

import brick_layer
from road_gen import (
    RoadGenerator,
    GENERATE_AHEAD,
    TRAIL_BEHIND,
    TURN_LIMIT_RADIANS,
)

SCREEN_W, SCREEN_H = 1100, 850
FPS = 60

LEADER_SPEED_DEFAULT = 100.0   # world units / second
LEADER_SPEED_STEP = 4.0

ZOOM_DEFAULT = 0.5            # pixels per world unit
ZOOM_MIN, ZOOM_MAX = 0.1, 50.0
ZOOM_STEP = 1.50

COLOR_BG = (24, 26, 30)
COLOR_ROAD_MAIN = (150, 150, 158)
COLOR_ROAD_BRANCH = (120, 150, 170)
COLOR_RAMP = (235, 140, 40)
COLOR_GAP_EDGE = (200, 60, 60)
COLOR_HOLES_ROAD = (95, 92, 90)
COLOR_HOLES_DOT = (18, 17, 16)
COLOR_BUMPS_ROAD = (150, 132, 70)
COLOR_PILLAR_MARK = (180, 95, 210)
COLOR_LEADER = (250, 230, 60)
COLOR_TEXT = (230, 230, 230)
COLOR_GRID_DEBUG = (60, 90, 60)
COLOR_CONTROL_NODE = (255, 215, 40)
COLOR_BRICK = (120, 122, 130)
COLOR_BRICK_CORNER = (150, 152, 162)
COLOR_BRICK_EDGE = (70, 72, 78)


def edge_points(node):
    half = node.width / 2.0
    px, py = -math.sin(node.heading), math.cos(node.heading)
    left = (node.x + px * half, node.y + py * half)
    right = (node.x - px * half, node.y - py * half)
    return left, right


def road_color(branch: int, kind: str):
    if kind == 'ramp':
        return COLOR_RAMP
    if kind == 'holes':
        return COLOR_HOLES_ROAD
    if kind == 'bumps':
        return COLOR_BUMPS_ROAD
    return COLOR_ROAD_MAIN if branch == 0 else COLOR_ROAD_BRANCH


class Camera:
    def __init__(self):
        self.zoom = ZOOM_DEFAULT
        self.x = 0.0
        self.y = 0.0

    def world_to_screen(self, x, y):
        sx = SCREEN_W / 2 + (x - self.x) * self.zoom
        sy = SCREEN_H / 2 + (y - self.y) * self.zoom
        return (sx, sy)


def draw_path(surface, camera: Camera, branch_id: int, nodes, debug: bool):
    for prev, cur in zip(nodes, nodes[1:]):
        if prev.kind == 'gap' or cur.kind == 'gap':
            # Draw the void edges in red so the gap is visible, but don't
            # fill any ground there.
            pl, pr = edge_points(prev)
            cl, cr = edge_points(cur)
            pygame.draw.line(surface, COLOR_GAP_EDGE, camera.world_to_screen(*pl), camera.world_to_screen(*cl), 2)
            pygame.draw.line(surface, COLOR_GAP_EDGE, camera.world_to_screen(*pr), camera.world_to_screen(*cr), 2)
            continue

        pl, pr = edge_points(prev)
        cl, cr = edge_points(cur)
        poly = [camera.world_to_screen(*pl), camera.world_to_screen(*cl),
                camera.world_to_screen(*cr), camera.world_to_screen(*pr)]
        pygame.draw.polygon(surface, road_color(branch_id, cur.kind), poly)

        if cur.kind in ('holes', 'pillars'):
            # Deterministic pseudo-random lateral offset (from the sample id)
            # so markers look scattered across the road width rather than
            # running in a perfectly straight line down the center.
            frac = ((cur.id * 37) % 100) / 100.0 - 0.5
            px, py = -math.sin(cur.heading), math.cos(cur.heading)
            mx = cur.x + px * frac * cur.width
            my = cur.y + py * frac * cur.width
            if cur.kind == 'holes':
                pygame.draw.circle(surface, COLOR_HOLES_DOT, camera.world_to_screen(mx, my),
                                    max(2, int(2 * camera.zoom / 5)))
            else:
                pygame.draw.circle(surface, COLOR_PILLAR_MARK, camera.world_to_screen(mx, my),
                                    max(3, int(3 * camera.zoom / 5)))

    if debug:
        for n in nodes:
            pygame.draw.circle(surface, COLOR_GRID_DEBUG, camera.world_to_screen(n.x, n.y), 2)


def draw_control_nodes(surface, camera: Camera, control_nodes) -> None:
    size = max(3, int(3 * camera.zoom / 5))
    for n in control_nodes:
        sx, sy = camera.world_to_screen(n.x, n.y)
        pygame.draw.rect(surface, COLOR_CONTROL_NODE, (sx - size, sy - size, size * 2, size * 2), 1)


def draw_bricks(surface, camera: Camera, shapes) -> None:
    size = brick_layer.BRICK_SIZE
    for (gx, gy), shape in shapes.items():
        tl = camera.world_to_screen(gx * size, gy * size)
        tr = camera.world_to_screen((gx + 1) * size, gy * size)
        bl = camera.world_to_screen(gx * size, (gy + 1) * size)
        br = camera.world_to_screen((gx + 1) * size, (gy + 1) * size)

        if shape == 'square':
            points = [tl, tr, br, bl]
            color = COLOR_BRICK
        else:
            cut_corner = shape.rsplit('_', 1)[-1]  # tl / tr / bl / br
            corners = {'tl': tl, 'tr': tr, 'bl': bl, 'br': br}
            points = [pt for key, pt in corners.items() if key != cut_corner]
            color = COLOR_BRICK_CORNER

        pygame.draw.polygon(surface, color, points)
        pygame.draw.polygon(surface, COLOR_BRICK_EDGE, points, 1)


def draw_pillar_markers(surface, camera: Camera, nodes) -> None:
    """Bumps/pillars aren't grid-snapped (see brick_layer.py), so in brick
    view they're drawn as a separate overlay on top of the brick floor.
    Holes need no such overlay there -- they're already visible as missing
    bricks in the grid itself."""
    for n in nodes:
        if n.kind != 'pillars':
            continue
        frac = ((n.id * 37) % 100) / 100.0 - 0.5
        px, py = -math.sin(n.heading), math.cos(n.heading)
        mx = n.x + px * frac * n.width
        my = n.y + py * frac * n.width
        pygame.draw.circle(surface, COLOR_PILLAR_MARK, camera.world_to_screen(mx, my),
                            max(3, int(3 * camera.zoom / 5)))


def main():
    pygame.init()
    pygame.display.set_caption("Infinite Deathrace - road generation prototype")
    screen = pygame.display.set_mode((SCREEN_W, SCREEN_H))
    clock = pygame.time.Clock()
    font = pygame.font.SysFont("consolas", 16)

    seed = 1
    gen = RoadGenerator(seed=seed)
    bricks = brick_layer.BrickLayer()
    camera = Camera()

    leader_arclen = 0.0
    leader_speed = LEADER_SPEED_DEFAULT
    paused = False
    debug = False
    brick_view = False

    running = True
    while running:
        dt = clock.tick(FPS) / 1000.0

        for event in pygame.event.get():
            if event.type == pygame.QUIT:
                running = False
            elif event.type == pygame.KEYDOWN:
                if event.key == pygame.K_ESCAPE:
                    running = False
                elif event.key == pygame.K_SPACE:
                    paused = not paused
                elif event.key == pygame.K_d:
                    debug = not debug
                elif event.key == pygame.K_b:
                    brick_view = not brick_view
                elif event.key == pygame.K_UP:
                    leader_speed += LEADER_SPEED_STEP
                elif event.key == pygame.K_DOWN:
                    leader_speed = max(0.0, leader_speed - LEADER_SPEED_STEP)
                elif event.key in (pygame.K_PLUS, pygame.K_EQUALS, pygame.K_KP_PLUS):
                    camera.zoom = min(ZOOM_MAX, camera.zoom * ZOOM_STEP)
                elif event.key in (pygame.K_MINUS, pygame.K_KP_MINUS):
                    camera.zoom = max(ZOOM_MIN, camera.zoom / ZOOM_STEP)
                elif event.key == pygame.K_r:
                    seed += 1
                    gen = RoadGenerator(seed=seed)
                    bricks = brick_layer.BrickLayer()
                    leader_arclen = 0.0

        if not paused:
            leader_arclen += leader_speed * dt
            gen.update(leader_arclen)
            bricks.update(gen, leader_arclen)

        lx, ly, lheading = gen.leader_position(leader_arclen)
        camera.x, camera.y = lx, ly

        screen.fill(COLOR_BG)

        if brick_view:
            draw_bricks(screen, camera, bricks.shapes)
            for _branch_id, nodes in gen.iter_paths():
                draw_pillar_markers(screen, camera, nodes)
        else:
            for branch_id, nodes in gen.iter_paths():
                if len(nodes) >= 2:
                    draw_path(screen, camera, branch_id, nodes, debug)

        for _branch_id, control_nodes in gen.iter_control_nodes():
            draw_control_nodes(screen, camera, control_nodes)

        # Leader marker
        pygame.draw.circle(screen, COLOR_LEADER, camera.world_to_screen(lx, ly), 6)
        heading_tip = (lx + math.cos(lheading) * 8, ly + math.sin(lheading) * 8)
        pygame.draw.line(screen, COLOR_LEADER, camera.world_to_screen(lx, ly), camera.world_to_screen(*heading_tip), 2)

        stats = gen.stats()
        hud_lines = [
            f"seed={seed}  speed={leader_speed:.0f}u/s  zoom={camera.zoom:.1f}px/u  {'PAUSED' if paused else ''}",
            f"main nodes={stats['main_nodes']}  branches={stats['branch_count']}  branch nodes={stats['branch_nodes']}",
            f"generate_ahead={GENERATE_AHEAD:.0f}  trail_behind={TRAIL_BEHIND:.0f}  turn_limit={math.degrees(TURN_LIMIT_RADIANS):.0f}deg",
            f"brick_view={'ON' if brick_view else 'off'}  brick_size={brick_layer.BRICK_SIZE:.0f}u  bricks={len(bricks.shapes)}",
            "Up/Down: speed   +/-: zoom   Space: pause   B: bricks   D: debug   R: reseed   Esc: quit",
        ]
        for i, line in enumerate(hud_lines):
            screen.blit(font.render(line, True, COLOR_TEXT), (10, 10 + i * 20))

        pygame.display.flip()

    pygame.quit()
    sys.exit(0)


if __name__ == "__main__":
    main()
