"""Words written for a house, said for the building checked (Linear GOD-164): "the model says the house has no
basements" on a twelve-unit apartment building reads as Gordium not knowing what is designed. The noun is the add-in's
own (SetupWords.Noun: house for a one- or two-family dwelling, else building). The noun, and a has-none claim said of
the building, are checked in both languages against the same cases (test_data/building_words_cases.json).

A Revit parameter the architect must find in Properties keeps its exact name, written in double quotes
(`named("Gordium: This house has no ramps")`): the add-in's SetupWords.InBuildingWords never rewords text inside them.
"""

import re

THE_HOUSE_HAS = re.compile(r"\bthe house has\b")


def is_dwelling(use) -> bool:
    """Whether a use word is a dwelling the residential code calls a house (one- or two-family): the add-in's
    SetupWords.IsDwelling."""
    return isinstance(use, str) and use.startswith(("one_family", "two_family"))


def noun(use) -> str:
    """"house" for a one- or two-family dwelling; "building" for any other use or none stated (SetupWords.Noun)."""
    return "house" if is_dwelling(use) else "building"


def of_building(words: str, noun: str) -> str:
    """The has-none claim's words ("the model says the house has no basements", has_none.SAID and
    interior/stops.py's has_none_*) said of `noun`: only the phrase "the house has", never another "house" (a room or
    level the reason names by its own name, "Pool House", stays as the model names it; review round 1)."""
    return words if noun == "house" else THE_HOUSE_HAS.sub(f"the {noun} has", words)


def named(mark: str) -> str:
    """A Revit parameter named as Revit shows it, in double quotes so it reads as a name and is never reworded."""
    return f'"{mark}"'


def outside_quotes(words: str) -> str:
    """The text outside double-quoted names (what a "no house on a building" check searches)."""
    return " ".join(words.split('"')[0::2])
