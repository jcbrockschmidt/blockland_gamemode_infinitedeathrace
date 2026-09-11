from .base import Obstacle
from .gap import Gap
from .holes import Holes
from .bumps import Bumps
from .pillars import Pillars

# Rolled against a single dice throw, in this order -- see obstacle_gen.py.
OBSTACLE_CLASSES: tuple[type[Obstacle], ...] = (Gap, Holes, Bumps, Pillars)

__all__ = ["Obstacle", "Gap", "Holes", "Bumps", "Pillars", "OBSTACLE_CLASSES"]
