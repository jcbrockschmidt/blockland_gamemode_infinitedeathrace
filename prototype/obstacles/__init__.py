from .base import Obstacle
from .gap import Gap
from .holes import Holes
from .bumps import Bumps

# obstacle_gen.py compares one random roll with these types, in this order.
OBSTACLE_CLASSES: tuple[type[Obstacle], ...] = (Gap, Holes, Bumps)

__all__ = ["Obstacle", "Gap", "Holes", "Bumps", "OBSTACLE_CLASSES"]
