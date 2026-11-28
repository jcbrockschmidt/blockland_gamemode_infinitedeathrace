# Infinite Deathrace — road generation prototype

This is a Python/pygame prototype of the road for the Blockland "Infinite
Deathrace" gamemode. The road is procedural and has no end. Each stage
depends only on the public interface of the stage before it. Thus, you can read
the code from top to bottom, one stage at a time.

```
road_gen.py  →  obstacle_gen.py  →  brick_layer.py  →  brick_placer.py
 (the road)      (where obstacles      (grid: place,       (draw the
                  go)                   classify,           classified
                                        manipulate)         bricks)
```

`visualize.py` runs all four stages once in each frame. It is the only entry
point that imports every module above.

## Stage 1 — `road_gen.py`: the road itself

This module owns `RoadGenerator`, which makes the road in two levels:

- A sparse sequence of `ControlNode`s. The generator places them chunk by chunk.
  Each node is a random step, with limits, from the last one.
- Fine `Node` samples (position, heading, width). A centripetal Catmull-Rom
  spline through the control nodes gives these samples. The spline makes smooth,
  continuous curves and needs no extra tangent data.

Key properties:

- **Infinite and lightweight**: generation stays a fixed distance ahead of a
  "leader" (the first-place player, simulated for now). It also prunes
  everything that is sufficiently far behind the leader. Thus, memory use and
  cost stay constant for a race of any length.
- **No self-intersection**: the generator clamps the heading of every chain.
  Over a recent window of travel, the heading must stay in a limited *range*. A
  limit on the rate of change alone is not sufficient. For why simpler methods
  failed, see the long comment above `TURN_LIMIT_RADIANS`.
- **Forks and merges**: a second "branch" chain can split from the main path, at
  exactly the same node. The branch moves independently for a time. Then both
  chains gradually curve into a new shared node and merge into one chain.

This stage knows nothing about obstacles. It only supplies one flag,
`ControlNode.obstacles_allowed`. The flag is false while a fork diverges or
converges, so that obstacles stay off that more complex geometry. Stage 2 alone
decides *where* an obstacle goes.

## Stage 2 — `obstacle_gen.py`: where obstacles go

`ObstacleGenerator` reads the control nodes from stage 1. An *edge* is the
segment between one control node and the next. The generator decides which spans
of edges get an obstacle. It uses the types in the `obstacles` package
(`OBSTACLE_CLASSES`).

- Each obstacle type sets its own probability and size range (`chance`,
  `min_sections`/`max_sections`).
- This stage hardcodes no constants for a specific type. It compares one shared
  random roll with all registered types.
- Obstacles never overlap.
- A cooldown for each chain keeps a length of plain road between obstacles.

This stage never changes the road or the brick grid. It only answers one query,
`obstacle_at(branch_id, edge_id)`, for stage 3.

## Stage 3 — `brick_layer.py`: the brick grid

`BrickLayer` rasterizes the fine road samples onto a fixed grid of cells. Each
cell is `BRICK_SIZE` wide and replaces a real Blockland brick. The grid has
three sub-stages, which run one immediately after the other on every tick:

1. **Place** (`_place_node`): uses only geometry (position and width). It does
   not know that obstacles exist.
2. **Tag** (`_tag_obstacle_cells`): asks stage 2 whether the edge of a newly
   placed cell has an obstacle. If so, it marks the cell with that obstacle. It
   never changes *whether* a cell is placed. It only changes the tag.
3. **Manipulate** (`_run_pending_obstacle_manipulations`): runs after every cell
   of an obstacle instance is placed *and* classified. It lets
   `Obstacle.modify_bricks()` of that instance change the grid (delete cells,
   change one into a ramp, ...). Only `gap.Gap` does this today. Every other
   obstacle type only adds a color tag.

The code decides the *shape* of a cell (plain square or corner wedge) only once.
This decision stays `CLASSIFY_LAG_ARCLEN` of travel behind placement. Thus, the
neighbor pattern is always complete at the time of the decision. The module
docstring describes two earlier methods that failed.

A small internal helper, `_ObstacleStaging`, tracks whether the full footprint
of an obstacle was seen and is ready to be manipulated. The helper is separate
from the placement and classification logic next to it.

A cell becomes visible to stage 4 only when it is in `self.shapes`. An entry in
`self.arclen` or `self.obstacles` alone is not sufficient. Because of this, an
obstacle that overrides `modify_bricks` (such as `Gap`) can hold a cell until
the obstacle is ready to cut or reshape it. A brick that the obstacle will
delete or change into a ramp is thus never visible, not even for one frame.

### The `obstacles` package

`obstacles/base.py` defines the `Obstacle` interface:

- A few class attributes: `name`, `min_sections`/`max_sections`, `chance`,
  `color`, and `modifies_bricks`.
- One hook that a subclass can override: `modify_bricks(cells, layer)`. By
  default, it does nothing.

`holes.py`, `bumps.py`, and `pillars.py` are only data (~10 lines each, with no
behavior). `gap.py` is the only type that overrides `modify_bricks`. It uses only
the public interface of the grid (`remove_cell`, `set_ramp`, `shape_of`,
`arclen`). The `BrickGrid` Protocol in `base.py` states this interface
explicitly. Thus, one place documents what an obstacle can use, with no runtime
dependency on `brick_layer.py`.

## Stage 4 — `brick_placer.py`: place (draw) the bricks

`place_bricks()` only renders. It only reads `BrickLayer.shapes` and
`.obstacles`, and knows nothing about how the earlier stages decided them. In
this prototype, to "place" a brick is to draw a colored polygon. A real
Blockland integration would replace this stage with code that spawns a real
`Brick` for each grid cell. That code would use exactly the same grid that the
other three stages built.

## How to run it

```
pip install -r requirements.txt
python visualize.py
```

Controls:

| Key | Action |
| --- | --- |
| `Up`/`Down` | Change the speed of the simulated leader |
| `+`/`-` | Zoom |
| `Space` | Pause |
| `B` | Show or hide the brick grid view (obstacles are visible only here) |
| `D` | Show or hide the debug overlay of fine samples |
| `R` | Reseed |
| `Esc` | Quit |
