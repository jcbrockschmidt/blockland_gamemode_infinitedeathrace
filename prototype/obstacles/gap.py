from .base import Obstacle


class Gap(Obstacle):
    """A missing stretch of road. Unlike the other obstacle types this
    always occupies exactly one control edge -- see min/max_sections."""

    name = "gap"
    min_sections = 1
    max_sections = 1
    chance = 0.05
    color = (200, 60, 60)
