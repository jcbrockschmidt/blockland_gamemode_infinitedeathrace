from .base import Obstacle
from .gap import Gap
from .holes import Holes
from .bumps import Bumps
from .pillars import Pillars

# obstacle_gen.py compares one random roll with these types, in this order.
OBSTACLE_CLASSES: tuple[type[Obstacle], ...] = (Gap, Holes, Bumps, Pillars)

__all__ = ["Obstacle", "Gap", "Holes", "Bumps", "Pillars", "OBSTACLE_CLASSES"]
