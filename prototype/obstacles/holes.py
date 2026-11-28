from .base import Obstacle


class Holes(Obstacle):
    """A series of smaller holes across the road surface."""

    name = "holes"
    min_sections = 1
    max_sections = 5
    chance = 0.04
    color = (95, 92, 90)
