from .base import Obstacle


class Bumps(Obstacle):
    """A stretch of bumps."""

    name = "bumps"
    min_sections = 1
    max_sections = 5
    chance = 0.04
    color = (150, 132, 70)
