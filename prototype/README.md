# Infinite Deathrace — road generation prototype

A Python/pygame prototype for the procedural, infinitely-generating road used
by the Blockland "Infinite Deathrace" gamemode. Each stage below only depends
on the public surface of the stage before it — this is meant to be readable
top-to-bottom without needing to hold the whole pipeline in your head at once.

```
road_gen.py  →  obstacle_gen.py  →  brick_layer.py  →  brick_placer.py
 (the road)      (where obstacles      (grid: place,       (draw the
                  go)                   classify, mutate)   graded bricks)
```

`visualize.py` drives all four stages once per frame and is the only entry
point that imports every module above.

## Stage 1 — `road_gen.py`: the road itself

Owns `RoadGenerator`, which produces the road as a sparse sequence of
`ControlNode`s (placed chunk by chunk, each a bounded-random step from the
last) joined by a centripetal Catmull-Rom spline into fine `Node` samples
(position, heading, width) — the spline gives smooth, flowing curves with no
extra tangent bookkeeping needed.

Key properties:
- **Infinite + lightweight**: generation stays a fixed distance ahead of a
  "leader" (the first-place player, simulated for now) and prunes anything
  that falls far enough behind — memory and cost stay flat forever.
- **Never self-intersects**: every chain's heading is clamped to a bounded
  *range* over its trailing window of travel, not just a bounded rate — see
  the long comment above `TURN_LIMIT_RADIANS` for why simpler approaches
  weren't enough.
- **Forks + merges**: a second "branch" chain can peel off the main path
  (sharing its exact starting node), wander independently for a while, then
  both chains curve gradually into a freshly-chosen shared node and merge
  back into one.

This stage has no idea obstacles exist beyond exposing one flag,
`ControlNode.obstacles_allowed` (false while a fork is diverging/converging,
so obstacle placement stays off that more complex geometry) — the decision
of *where* an obstacle actually goes belongs entirely to stage 2.

## Stage 2 — `obstacle_gen.py`: where obstacles go

`ObstacleGenerator` walks the control nodes stage 1 hands out and decides
which spans of control-node *edges* (the segment between one node and the
next) get occupied by an obstacle, using the types registered in the
`obstacles` package (`OBSTACLE_CLASSES`). Each obstacle type owns its own
placement odds and size range (`chance`, `min_sections`/`max_sections`) —
this stage doesn't hardcode per-type constants, it just rolls one shared
dice throw against whatever's registered. Obstacles never overlap, and a
per-chain cooldown keeps a run of plain road between one obstacle and the
next.

This stage never mutates the road or the brick grid — it only answers one
query, `obstacle_at(branch_id, edge_id)`, for stage 3 to consult.

## Stage 3 — `brick_layer.py`: the brick grid

`BrickLayer` rasterizes the road's fine samples onto a fixed grid of
`BRICK_SIZE`-sized cells — the stand-in for actual Blockland bricks. Building
the grid is three sub-stages, run back to back every tick:

1. **Place** (`_place_node`) — from geometry alone (position + width), with
   no awareness obstacles exist.
2. **Tag** (`_tag_obstacle_cells`) — ask stage 2 whether the edge a just-placed
   cell belongs to hosts an obstacle, and if so mark the cell with it. Never
   changes *whether* a cell is placed, only what it's tagged with.
3. **Manipulate** (`_run_pending_obstacle_manipulations`) — once every cell of
   an obstacle instance is placed *and* classified, hand that instance's own
   `Obstacle.modify_bricks()` the chance to actually change the grid (delete
   cells, turn one into a ramp, ...). Only `gap.Gap` does this today; every
   other obstacle type is a pure color tag.

A cell's *shape* (plain square vs. a corner wedge) is decided once, lagged
behind placement by `CLASSIFY_LAG_ARCLEN` of travel so the decision is never
made on a neighbor pattern that's still incomplete — see the module
docstring for the two approaches that were tried and didn't work before
landing on this one. The bookkeeping for "has this obstacle's full footprint
been seen, and is it ready to be manipulated" lives in a small internal
helper, `_ObstacleStaging`, kept separate from the placement/classification
logic it sits alongside.

A cell only ever becomes visible to stage 4 by appearing in `self.shapes` —
existing in `self.arclen` or `self.obstacles` alone isn't enough. This is
what lets a `modify_bricks`-capable obstacle (like `Gap`) hold a cell back
until it's ready to cut/reshape it, so a brick is never seen on screen for
even one frame before an obstacle that's about to delete or ramp it gets the
chance to.

### The `obstacles` package

`obstacles/base.py` defines the `Obstacle` interface: a handful of class
attributes (`name`, `min_sections`/`max_sections`, `chance`, `color`,
`modifies_bricks`) plus one overridable hook, `modify_bricks(cells, layer)`
(no-op by default). `holes.py`, `bumps.py`, `pillars.py` are pure data —
~10 lines each, no behavior. `gap.py` is the only type that overrides
`modify_bricks`, and does so purely through the grid's public surface
(`remove_cell`, `set_ramp`, `shape_of`, `arclen`) — captured explicitly as
the `BrickGrid` Protocol in `base.py`, so an obstacle's allowed surface is
documented in one place without needing a runtime dependency on
`brick_layer.py`.

## Stage 4 — `brick_placer.py`: placing (drawing) the bricks

`place_bricks()` is a pure renderer: it only reads `BrickLayer.shapes` and
`.obstacles`, and knows nothing about how either was decided. In this
prototype "placing" a brick means drawing a colored polygon; a real
Blockland integration would swap this stage out for code that spawns an
actual `Brick` per grid cell, using the exact same grid the other three
stages already built.

## Running it

```
pip install -r requirements.txt
python visualize.py
```

Controls: `Up`/`Down` change the simulated leader's speed, `+`/`-` zoom,
`Space` pauses, `B` toggles the brick-grid view (obstacles are only visible
here), `D` toggles a fine-sample debug overlay, `R` reseeds, `Esc` quits.
