from .base import Obstacle


class Pillars(Obstacle):
    """A stretch with pillars to dodge."""

    name = "pillars"
    min_sections = 1
    max_sections = 5
    chance = 0.04
    color = (180, 95, 210)
