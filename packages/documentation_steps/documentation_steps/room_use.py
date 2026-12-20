"""Step 01: what a room's name (and the marks Gordium already keeps on it) says it is used for. A proposal only: the
architect confirms every use. A name that says two things, or nothing, has no proposal."""
import difflib
import re
import unicodedata
from dataclasses import dataclass
from functools import cache

from . import tables

# Gordium: Use (the egress marks' own words for a room) -> the uses it can mean here
EGRESS = {"corridor": ["corridor"], "lobby": ["lobby"], "day care": ["day_care"], "accessory storage": ["storage", "closet"],
          "kitchen": ["dwelling_living", "commercial_kitchen"], "toilet": ["toilet"], "closet": ["closet", "janitor"],
          "workroom": ["workroom"]}
# Gordium: Function (Marks.cs, RoomFunctions) -> its Table 1004.5 row, where the mark's words aren't the row's id
FUNCTIONS = {"accessory storage or mechanical equipment room": "accessory_storage_mechanical", "business area": "business",
             "exhibit gallery or museum": "exhibit_gallery_museum", "assembly with fixed seats": "seats",
             "assembly_fixed_seats": "seats", "assembly concentrated (chairs only, not fixed)": "assembly_concentrated",
             "assembly standing space": "assembly_standing", "assembly unconcentrated (tables and chairs)": "assembly_unconcentrated",
             "courtroom (other than fixed seating)": "courtroom", "shop or vocational room": "vocational_shop",
             "industrial area": "industrial", "inpatient treatment area": "inpatient_treatment", "outpatient area": "outpatient",
             "institutional sleeping area": "institutional_sleeping", "information technology equipment facility": "information_technology",
             "library stack area": "library_stack", "rink or pool": "rink_pool", "rink or pool deck": "pool_deck",
             "storage, stock or shipping area": "storage_stock_shipping", "stage or platform": "stage_platform"}
SAME_LOAD = {"storage_stock_shipping": "accessory_storage_mechanical", "rink_pool": "pool"}   # the row -> the row our use counts by


@dataclass(frozen=True)
class Proposal:
    """`uses`: what it can be, the likeliest reading first; one only is a proposal, two or more or none is unclear."""
    uses: tuple = ()

    @property
    def use(self):
        return self.uses[0] if len(self.uses) == 1 else None


def words(text: str) -> list[str]:
    plain = unicodedata.normalize("NFKD", text or "").encode("ascii", "ignore").decode().lower()
    return ["room" if t == "rm" else t for t in re.findall(r"[a-z]+|\d+[a-z]*", plain)]


@cache
def _phrases() -> dict[tuple, list[str]]:
    out = {}
    for u in tables.uses().values():
        for n in u.names:
            got = out.setdefault(tuple(words(n)), [])
            if u.id not in got:
                got.append(u.id)
    return out


_LONGEST = 4


def _part(tokens: list[str]) -> tuple | None:
    """The uses one part of a name says ("Mercantile storage": storage, its last words), () when the part says nothing
    of the use ("2nd floor"), None when its last words aren't known."""
    end = len(tokens)
    while end > 0:
        for n in range(min(_LONGEST, end), 0, -1):
            if got := _phrases().get(tuple(tokens[end - n:end])):
                if n > 1 or _says(tokens[:end - 1], tokens[end - 1], got):
                    return (*got, *_whose(tokens[:end - n], got))
                return (*got, UNKNOWN)
        if tokens[end - 1] not in tables.ignored() and not tokens[end - 1][0].isdigit():
            return None
        end -= 1
    return ()


# rooms whose own words don't say who is in them: "Infant classroom" is day care or a classroom, "Infant storage" storage
OPEN_TO = {"classroom", "dormitory", "common_room", "shop_class"}


def _whose(before: list[str], uses: list[str]) -> tuple:
    """The care or the religious education the words before a classroom or an activity room name: it can be that too."""
    if not OPEN_TO & set(uses):
        return ()
    return tuple(u for n in range(len(before)) for m in range(n + 1, len(before) + 1) for u in _phrases().get(tuple(before[n:m]), [])
                 if u in ("day_care", "religious_education") and u not in uses)[:1]


def _says(before: list[str], word: str, uses: list[str]) -> bool:
    """Whether a last word of one's own names the room: "Hall" does, and "Main hall"; "Dance hall" is another thing."""
    rest = [t for t in before if t not in tables.ignored() and not t[0].isdigit()]
    return word not in tables.weak() or not rest or bool(set(_part(rest) or ()) & set(uses))


def from_name(name: str) -> tuple:
    """Every use the name can mean. The parts of "Kitchen / Dining" are each read, and their uses put together; a part
    in words not known ends it unclear: nothing is proposed from the rest alone."""
    all_of_it = words(name)
    for said in (all_of_it, [t for t in all_of_it if not t[0].isdigit()]):          # "Live/Work Unit 3"
        if whole := _phrases().get(tuple(said)):
            return tuple(whole)
    found, unknown, each = [], False, []
    for part in re.split(r"[/&+,;()\[\]]|\band\b|\s-\s", name or "", flags=re.I):
        got = _part(words(part))
        if got is None:
            unknown = True
        else:
            found += [u for u in got if u not in found]
            each += [set(got)] if got else []
    if len(each) > 1 and not unknown and len(both := set.intersection(*each) - {UNKNOWN}) == 1:
        return (*both, *(u for u in found if u not in both))          # "Kitchen / Dining": the one use both words say, first
    return (*(u for u in found if u != UNKNOWN), UNKNOWN) if unknown or UNKNOWN in found else tuple(found)


UNKNOWN = "?"
HOME = ("Dwelling", "Residential")


def _narrow(have: tuple, only: list[str]) -> tuple:
    """Two readings of one room: where they agree; else both, so the room is unclear."""
    if not have or have == (UNKNOWN,):
        return tuple(only)
    return tuple(u for u in have if u in only) or tuple(dict.fromkeys([*have, *only]))


def propose(room: dict, homes: bool = True, building_groups: list[str] | None = None) -> Proposal:
    """`homes`: whether any room of the building is plainly a dwelling's (a bedroom, a living room); with none, "Dining"
    or "Kitchen" isn't taken for a home's. `building_groups`: Gordium: Occupancy groups, when stated."""
    got = from_name(room.get("name") or "")
    home = lambda u: u != UNKNOWN and tables.uses()[u].list in HOME
    if building_groups:
        homes = homes or any(g.startswith("R") for g in building_groups)      # a bedroom is a home whatever is stated
        if all(g.startswith("R") for g in building_groups) and any(home(u) for u in got):
            got = tuple(u for u in got if home(u) or u == UNKNOWN)
    if not homes and any(not home(u) and u != UNKNOWN for u in got):
        got = tuple(u for u in got if not home(u))
    # a room plainly named for what serves others ("Stair hall", "Laundry") isn't put in doubt by a mark less exact than its
    # name: Residential, or another room of that kind
    serves = len(got) == 1 and got[0] != UNKNOWN and tables.uses()[got[0]].main is False
    if f := (room.get("function") or "").strip().casefold():
        row = FUNCTIONS.get(f, f.replace(" ", "_"))
        row = SAME_LOAD.get(row, row)
        if not (serves and row == "residential") and (only := [u.id for u in tables.uses().values() if u.load == row]):
            got = _narrow(got, only)
    only = EGRESS.get((room.get("egress_use") or "").strip().casefold())
    if only and not (serves and all(tables.uses()[u].main is False for u in only)):
        got = _narrow(got, only)
    # one use beside words not known is still unclear, and is offered first
    known = tuple(u for u in got if u != UNKNOWN)
    if not known and (near := _misspelt(words(room.get("name") or ""))):
        return Proposal((*near, UNKNOWN))
    if UNKNOWN in got and len(known) == 1:
        return Proposal((known[0], UNKNOWN))
    return Proposal(known)


def _misspelt(tokens: list[str]) -> list[str]:
    """The uses of a long word one slip away from the name's last ("Caferteria"): offered, never proposed."""
    last = next((t for t in reversed(tokens) if t not in tables.ignored() and not t[0].isdigit()), "")
    near = difflib.get_close_matches(last, [p[0] for p in _phrases() if len(p) == 1 and len(p[0]) > 5], 1, 0.85) if len(last) > 5 else []
    return _phrases()[(near[0],)] if near else []


def plainly_home(room: dict) -> bool:
    got = from_name(room.get("name") or "")
    return bool(got) and all(u != UNKNOWN and tables.uses()[u].list in HOME for u in got)
