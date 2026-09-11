"""
Base class for track obstacles.

An obstacle occupies a contiguous run of control-node edges along one
chain (main or a branch) -- how many edges is chosen once, per instance,
from [min_sections, max_sections]. See obstacle_gen.py (stage 2 of road
generation) for how instances actually get placed onto edges; this module
only defines what an obstacle type *is*.
"""

from __future__ import annotations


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

    def __init__(self, sections: int):
        self.sections = sections

    def __repr__(self) -> str:
        return f"{type(self).__name__}(sections={self.sections})"
