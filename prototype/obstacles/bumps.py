from .base import Obstacle


class Bumps(Obstacle):
    """A length of road with bumps."""

    name = "bumps"
    min_sections = 1
    max_sections = 5
    chance = 0.04
    color = (150, 132, 70)
