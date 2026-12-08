"""The registry of places: each place's settings file, regulations/jurisdictions/<state>/<place>/jurisdiction.yaml,
read and checked in one place. Code that needs to know something about a place (its name, its boundary codes, its
coordinate system, its law file, which lookup and measuring code serve it) asks here, never types it in.

    place("new_york/ithaca_city")          # by <state>/<place>, by its folder in the repo, or by any folder path
    places()                                # every place in the repo that has a settings file
    plugin_place()                          # the place the Rhino plugin checks (the only one, for now)
    only_place(who, then)                   # the one place, for a tool that reads one (else a plain error)
    place_for_address("288 Linwood Ave, Buffalo, NY")   # the place an address is in: the one whose zoning Gordium has,
                                            # else its state's state-wide place (state law alone), else a plain error

A state-wide place (regulations/jurisdictions/<state>/<state>_statewide/statewide.yaml) is an address in the state
outside every place Gordium has a zoning rulebook for: the state's law is checked there on its own and zoning is not
(Place.has_zoning is False). It is never one of places() (no jurisdiction.yaml), so the Rhino plugin never reads it.

A place with no settings file is a plain error (UnknownPlace), never another place's settings in its stead.
Plain code, no AI.
"""

import functools
import json
import re
from dataclasses import dataclass
from pathlib import Path

import yaml

from .rulebook import REPO, STATE_SETTINGS, STATEWIDE_SETTINGS, building_code_rulebook

SETTINGS = "jurisdiction.yaml"
JURISDICTIONS = "regulations/jurisdictions"
# The plugin's copy of its place's settings (Rhino's Python can't read YAML): made by `python -m rule_format place
# --write`, checked current by `python -m rule_format` (CI), read by design_checker/rhino_logic.py.
PLUGIN_FILE = REPO / "packages/design_checker/design_checker/place.json"
ADAPTER_KINDS = ("lookup", "measurement")
DAYLIGHT_RULES = ("us_federal", "none")      # the daylight-saving rules rhino_logic.city_day knows
ADDRESS_LISTS = {"own_words": 1, "also_written": 0, "zip_codes": 1, "state_words": 1, "county_words": 0,
                 "nearby_places": 0, "shares_mail_with": 1}   # each list the plugin reads, and how many it needs
MATCHED_LOWERCASE = set(ADDRESS_LISTS) - {"shares_mail_with"}   # matched against a lowercased address (rhino_logic)
ONE_WORD = MATCHED_LOWERCASE - {"also_written"}           # matched word by word (also_written: as a phrase)
REQUIRED = {"name": str, "boundary": dict, "coordinates": dict, "time_zone": dict, "districts": dict, "law": dict,
            "addresses": dict, "adapters": dict}


class UnknownPlace(ValueError):
    """No settings for a place (no folder, or no jurisdiction.yaml in it), or settings that can't be used."""


@dataclass(frozen=True)
class Place:
    """One place's settings, as read from its jurisdiction.yaml (`settings`), with the values code asks for."""
    folder: Path                 # regulations/jurisdictions/<state>/<place> (absolute)
    settings: dict

    @property
    def key(self) -> str:
        """<state>/<place>, e.g. new_york/ithaca_city."""
        return f"{self.folder.parent.name}/{self.folder.name}"

    @property
    def jurisdiction(self) -> str:
        """The folder as lot facts and the checker name it: regulations/jurisdictions/<state>/<place> for a place
        in the repo, else the folder's own path (a test's place)."""
        try:
            return self.folder.relative_to(REPO).as_posix()
        except ValueError:
            return self.folder.as_posix()

    @property
    def name(self) -> str:
        return self.settings["name"]

    @property
    def has_zoning(self) -> bool:
        """Whether Gordium has a zoning rulebook here: a place whose settings name its zoning code. A state-wide place
        (statewide.yaml) and a tool's stand_in have none: a check there runs the state law alone, with no district."""
        return bool((self.settings.get("law") or {}).get("zoning_code"))

    @property
    def no_zoning_words(self) -> str | None:
        """What a check here says of zoning when Gordium has none for the place (statewide.yaml's own words), else None."""
        words = self.settings.get("no_zoning_words")
        return " ".join(words.split()) if isinstance(words, str) and words.strip() else None

    @property
    def uses_folder(self) -> Path:
        """The folder whose 4_term_definitions/uses.yaml gives the use words a check here reads (the Setup form's Use
        choices): the place's own, or for a state-wide place the place its use_words_from names."""
        other = self.settings.get("use_words_from")
        return self.folder.parent.parent / other if isinstance(other, str) and other.strip() else self.folder

    @property
    def swis(self) -> tuple[str, ...]:
        return tuple(str(s) for s in self.settings["boundary"].get("swis") or ())

    @property
    def neighbours(self) -> dict[str, str]:
        return {str(k): v for k, v in (self.settings["boundary"].get("neighbours") or {}).items()}

    @property
    def epsg(self) -> int:
        return int(self.settings["coordinates"]["epsg"])

    @property
    def district_column(self) -> re.Pattern:
        """A zoning-chart column that is a district, as the chart prints it."""
        return _compiled(self.settings["districts"]["chart_column"])

    @property
    def shared_columns(self) -> dict[str, list[str]]:
        """A zoning-chart column that holds several districts (as the chart prints its heading) -> those districts, as
        the city writes them (Ithaca: "Central Business" -> CBD-50 ... CBD-140, chart p.4-5)."""
        return {str(k): [str(d) for d in v] for k, v in (self.settings["districts"].get("shared_columns") or {}).items()}

    def law_file(self, role: str) -> str:
        """A document in 1_source_documents/ by what it is (zoning_code, zoning_chart)."""
        name = (self.settings.get("law") or {}).get(role)
        if not isinstance(name, str) or not name.strip():
            raise UnknownPlace(f"{self.key}: {SETTINGS} names no {role} under law")
        return name

    def adapter(self, kind: str) -> str:
        """The folder name of the place's own lookup or measuring code."""
        name = (self.settings.get("adapters") or {}).get(kind)
        if not name:
            raise UnknownPlace(f"{self.key}: {SETTINGS} names no {kind} adapter")
        return name

    @property
    def addresses(self) -> dict:
        return self.settings["addresses"]

    @property
    def time_zone(self) -> dict:
        return self.settings["time_zone"]

    @property
    def sample_site(self) -> dict | None:
        """{"folder": absolute path, "address"} of the sample lot GordiumStart offers, or None."""
        s = self.settings.get("sample_site")
        return None if not s else {"folder": REPO / s["folder"], "address": s["address"]}

    @property
    def inherits(self) -> tuple[Path, ...]:
        """The state law folders whose law applies here too (jurisdiction.yaml `inherits`, each <state>/<name>,
        a folder with a state.yaml), in the order listed: New York's Residential Code for Ithaca."""
        return tuple(self.folder.parent.parent / k for k in self.settings.get("inherits") or ())

    def inherited_rulebooks(self) -> tuple[tuple[Path, Path | None], ...]:
        """(state law folder, its rulebook or None) for each folder this place inherits, in the order listed: the
        building code rules a check of a design here runs beside the place's zoning (design_checker/egress.py).
        The one way a state's rules reach a check: through a place that inherits them."""
        return tuple((folder, building_code_rulebook(folder)) for folder in self.inherits)

    @property
    def test_sites(self) -> Path:
        """test_data/test_sites/<state>/<place>: the place's real lots and hand-worked scenarios."""
        return REPO / "test_data/test_sites" / self.key


@functools.lru_cache(maxsize=16)
def _compiled(pattern: str) -> re.Pattern:
    return re.compile(pattern)


def folder_of(where) -> Path:
    """The folder a place is named by: <state>/<place>, regulations/jurisdictions/<state>/<place> (from the repo), or
    a folder path."""
    p = Path(where)
    if p.is_absolute():
        return p
    if p.parts[:2] == tuple(JURISDICTIONS.split("/")):
        return REPO / p
    return REPO / JURISDICTIONS / p


def place(where) -> Place:
    """A place's settings. `where`: <state>/<place>, its folder in the repo (as lot facts name it), any folder, or a
    Place already read (given back as it is)."""
    if isinstance(where, Place):
        return where
    if where is None or str(where).strip() in ("", "."):
        raise UnknownPlace("no place given: say which place (regulations/jurisdictions/<state>/<place>)")
    return _read(str(folder_of(where).resolve()))


@functools.lru_cache(maxsize=32)
def _read(folder: str) -> Place:
    f = Path(folder)
    path = f / SETTINGS
    if not path.is_file() and (f / STATEWIDE_SETTINGS).is_file():
        return _read_statewide(f)
    if not path.is_file():
        raise UnknownPlace(f"no settings for {_shown(f)}: {_shown(path)} is missing (every place has one: "
                           "docs/adding_a_place.md)")
    try:
        settings = yaml.safe_load(path.read_text(encoding="utf-8"))
    except yaml.YAMLError as e:
        raise UnknownPlace(f"{_shown(path)} can't be read: {e}") from None
    problems = settings_problems(settings)
    problems += inherit_problems(f, settings) if not problems else []
    if problems:
        raise UnknownPlace(f"{_shown(path)}: " + "; ".join(problems))
    return Place(f, settings)


def _shown(p: Path) -> str:
    try:
        return p.relative_to(REPO).as_posix()
    except ValueError:
        return p.as_posix()


def settings_problems(settings) -> list[str]:
    """What's wrong with a settings file's contents, field by field (the registry refuses a file with any)."""
    if not isinstance(settings, dict):
        return ["must be a mapping of settings"]
    out = [f"{k} must be a {t.__name__}" if k in settings else f"no {k}"
           for k, t in REQUIRED.items() if not isinstance(settings.get(k), t)]
    if out:
        return out
    if not settings["name"].strip():
        out.append("name is empty")
    if not settings["boundary"].get("swis"):
        out.append("boundary names no swis codes")
    if not isinstance(settings["coordinates"].get("epsg"), int) or isinstance(settings["coordinates"]["epsg"], bool):
        out.append("coordinates.epsg must be a whole number (the EPSG code)")
    tz = settings["time_zone"]
    if not isinstance(tz.get("standard_utc_offset_hours"), (int, float)) or isinstance(tz["standard_utc_offset_hours"], bool):
        out.append("time_zone.standard_utc_offset_hours must be a number")
    if tz.get("daylight_saving") not in DAYLIGHT_RULES:
        out.append(f"time_zone.daylight_saving must be one of {', '.join(DAYLIGHT_RULES)}")
    try:
        pattern = re.compile(str(settings["districts"].get("chart_column") or ""))
        if not settings["districts"].get("chart_column"):
            out.append("districts.chart_column is missing")
        elif pattern.fullmatch(""):
            out.append("districts.chart_column matches an empty heading (it must match only district names)")
    except re.error as e:
        out.append(f"districts.chart_column isn't a pattern ({e})")
    shared = settings["districts"].get("shared_columns")
    if shared is not None and not (isinstance(shared, dict) and shared and all(
            isinstance(k, str) and k.strip() and isinstance(v, list) and v and len(set(v)) == len(v)
            and all(isinstance(d, str) and d.strip() for d in v) for k, v in shared.items())):
        out.append("districts.shared_columns must map a chart column's heading to its list of districts")
    if not settings["law"].get("zoning_code"):
        out.append("law names no zoning_code")
    out += [f"law.{k} must name a file" for k, v in settings["law"].items() if not (isinstance(v, str) and v.strip())]
    out += [f"adapters names no {k}" for k in ADAPTER_KINDS if not settings["adapters"].get(k)]
    a = settings["addresses"]
    if not str(a.get("tail") or "").strip():
        out.append("addresses.tail is missing")
    elif not str(a["tail"]).startswith(", "):
        out.append('addresses.tail must start with ", " (it is added to the end of a typed address)')
    if not str(a.get("shares_mail_as") or "").strip():
        out.append("addresses.shares_mail_as is missing")
    for k, at_least in ADDRESS_LISTS.items():     # the plugin reads each at once (rhino_logic), so none may be missing
        words = a.get(k)
        if not isinstance(words, list) or not all(isinstance(w, str) and w.strip() for w in words):
            out.append(f"addresses.{k} must be a list of words")
        elif len(words) < at_least:
            out.append(f"addresses.{k} names none")
        elif k in MATCHED_LOWERCASE and any(w != w.lower() for w in words):
            out.append(f"addresses.{k} must be lowercase (a typed address is lowercased before it is matched)")
        elif k in ONE_WORD and any(len(w.split()) != 1 for w in words):
            out.append(f"addresses.{k} must be single words (each is matched against one word of an address)")
    site = settings.get("sample_site")
    if site is not None and not (isinstance(site, dict) and all(str(site.get(k) or "").strip()
                                                               for k in ("folder", "address"))):
        out.append("sample_site must give a folder and an address")
    if "plain_words" in settings and settings["plain_words"] is not True:   # rulebook.py: plain_words_problems
        out.append("plain_words must be true (the rulebook's architect-visible words carry no engineer's key), "
                   "or left out")
    return out


def inherit_problems(folder: Path, settings: dict) -> list[str]:
    """What's wrong with a place's `inherits`: a list of <state>/<name>, each a state law folder (one with a
    state.yaml) in the place's own state. Required (and not empty) once the place's state has a state law folder.
    A name that is no such folder is refused, never ignored: a place that silently inherited nothing would be
    checked against too little law."""
    names = settings.get("inherits", [])
    if not (isinstance(names, list) and all(isinstance(n, str) and n.strip() for n in names)):
        return ["inherits must be a list of state law folders (<state>/<name>)"]
    out = []
    for n in names:
        target = folder.parent.parent / n          # regulations/jurisdictions/<state>/<name>, beside the place
        if len(Path(n).parts) != 2 or Path(n).is_absolute():
            out.append(f"inherits {n!r}: name it as <state>/<name>")
        elif not (target / STATE_SETTINGS).is_file():
            out.append(f"inherits {n!r}: no state law folder there ({_shown(target / STATE_SETTINGS)} is missing)")
        elif Path(n).parts[0] != folder.parent.name:
            out.append(f"inherits {n!r}: a place inherits only its own state's law")
    if len(set(names)) != len(names):
        out.append("inherits names a folder twice")
    state_law = sorted(f"{folder.parent.name}/{s.parent.name}" for s in folder.parent.glob(f"*/{STATE_SETTINGS}"))
    if state_law and not names:
        out.append(f"inherits names no state law, but {', '.join(state_law)} is this state's: list it under inherits "
                   "(a place that silently inherited nothing would be checked against too little law)")
    return out


def stand_in(folder, name: str, inherits=()) -> Place:
    """A place with no jurisdiction.yaml (a tool's or a test's: the Children's Odyssey eval inherits Maine's state law
    alone), as the real Place, never a class of its own that copies a few. Its name, folder and the values worked out
    from them (key, jurisdiction, inherits, inherited_rulebooks, test_sites) work; the values read from
    jurisdiction.yaml's settings (boundary, coordinates, districts, time zone, law files, addresses, adapters) are
    absent and raise. A test that runs the caller through it (test_the_odyssey_answer_maker_loads_maines_law_...)
    is what catches a caller that starts reading one. `inherits`: <state>/<name> of each state law folder, as
    jurisdiction.yaml lists them."""
    return Place(Path(folder), {"name": name, "inherits": list(inherits)})


def places(repo: Path = REPO) -> list[Place]:
    """Every place under regulations/jurisdictions/ that has a settings file, in a stable order."""
    return [_read(str(p.resolve())) for p in sorted((Path(repo) / JURISDICTIONS).glob(f"*/*/{SETTINGS}"))
            for p in [p.parent]]


def only_place(who: str, then: str, repo: Path = REPO) -> Place:
    """The one place with settings, for a tool that reads one place. None, or more than one, is a plain error that
    says `then` (what to do), never the first one in its stead."""
    found = places(repo)
    if len(found) != 1:
        raise UnknownPlace(f"{who} reads one place, and {len(found)} have settings "
                           f"({', '.join(p.key for p in found) or 'none'}): {then}")
    return found[0]


def plugin_place(repo: Path = REPO) -> Place:
    """The place the Rhino plugin checks: the only place with settings, for now (a second one needs a place
    picker in the plugin first)."""
    return only_place("the plugin", "it needs a place picker first", repo)


def plugin_settings(p: Place) -> dict:
    """What the plugin's own code (rhino_logic, in Rhino's Python) needs of its place, as plain JSON data."""
    return {"jurisdiction": p.jurisdiction, "name": p.name, "time_zone": p.time_zone, "addresses": p.addresses}


def plugin_file_text(repo: Path = REPO) -> str:
    """The plugin's place.json, as `python -m rule_format place --write` writes it."""
    p = plugin_place(repo)
    body = {"_made_by": f"python -m rule_format place --write, from {_shown(p.folder / SETTINGS)}: never edit by hand",
            **plugin_settings(p)}
    return json.dumps(body, indent=1, ensure_ascii=False) + "\n"


def clear_cache() -> None:
    """Forget the settings read (a test that writes a place)."""
    _read.cache_clear()


# ---- state-wide places, and the place an address is in (Ben's adjustment 6: "the address decides the codes") --------

STATEWIDE_REQUIRED = {"name": str, "no_zoning_words": str, "inherits": list, "use_words_from": str, "addresses": dict}
NO_ADDRESS = ("", "enter address here")      # blank, or Revit's own Project Address placeholder: no address given


class NotCovered(UnknownPlace):
    """An address the state's settings say its state law doesn't govern (New York City: its own codes), in words."""


def _read_statewide(f: Path) -> "Place":
    path = f / STATEWIDE_SETTINGS
    try:
        settings = yaml.safe_load(path.read_text(encoding="utf-8"))
    except yaml.YAMLError as e:
        raise UnknownPlace(f"{_shown(path)} can't be read: {e}") from None
    problems = statewide_problems(f, settings)
    if problems:
        raise UnknownPlace(f"{_shown(path)}: " + "; ".join(problems))
    return Place(f, settings)


def statewide_problems(folder: Path, settings) -> list[str]:
    """What's wrong with a state-wide place's settings (the registry refuses a file with any). Its `inherits` is
    required and not empty: a state-wide check is the state law alone, so a file inheriting none would check nothing."""
    if not isinstance(settings, dict):
        return ["must be a mapping of settings"]
    out = [f"{k} must be a {t.__name__}" if k in settings else f"no {k}"
           for k, t in STATEWIDE_REQUIRED.items() if not isinstance(settings.get(k), t)]
    if out:
        return out
    if not settings["inherits"]:
        out.append("inherits names no state law (a state-wide place checks the state law alone)")
    if "law" in settings:
        out.append("law: a state-wide place has no law of its own (no zoning code)")
    uses = folder.parent.parent / settings["use_words_from"]
    if not (uses / SETTINGS).is_file() or not (uses / "4_term_definitions/uses.yaml").is_file():
        out.append(f"use_words_from {settings['use_words_from']!r}: no place with a 4_term_definitions/uses.yaml there")
    a = settings["addresses"]
    for k in ("state_words", "zip_prefixes"):
        words = a.get(k)
        if not (isinstance(words, list) and words and all(isinstance(w, str) and w.strip() and w == w.lower()
                                                           for w in words)):
            out.append(f"addresses.{k} must be a list of lowercase words")
    if any(not w.isdigit() for w in a.get("zip_prefixes") or [] if isinstance(w, str)):
        out.append("addresses.zip_prefixes must be digits")
    for i, n in enumerate(settings.get("not_covered") or []):
        if not (isinstance(n, dict) and isinstance(n.get("why"), str) and n["why"].strip()
                and all(isinstance(n.get(k, []), list) for k in ("words", "zip_prefixes"))):
            out.append(f"not_covered[{i}] needs its why in words, and lists of words and zip_prefixes")
    return out + inherit_problems(folder, {"inherits": settings["inherits"]})


def statewide_places(repo: Path = REPO) -> list[Place]:
    """Every state-wide place under regulations/jurisdictions/ (a statewide.yaml), in a stable order."""
    return [_read(str(p.parent.resolve())) for p in sorted((Path(repo) / JURISDICTIONS).glob(f"*/*/{STATEWIDE_SETTINGS}"))]


def _words(text: str) -> str:
    """An address as matched: lowercased, every mark but the period and comma made a space, a comma its own word, one
    space between words, and a space at each end (so a phrase matches whole words only)."""
    return " " + " ".join(re.sub(r"[^\w.,]+", " ", text.lower()).replace(",", " , ").split()) + " "


def _has(address: str, phrase: str) -> bool:
    return _words(phrase).strip() != "" and _words(phrase) in address


def _zips(address: str) -> list[str]:
    """The address's ZIP code: five figures at its end (ZIP+4's four after them, and a closing "USA", allowed), never
    a house number ("14201 Elm St, Dallas, TX" is not a New York ZIP code)."""
    found = _ZIP_AT_END.search(address)
    return [found.group(1)] if found else []


_COUNTRY = r"(?:usa|u\.s\.a\.|us|u\.s\.|united states|united states of america)"
_ZIP_AT_END = re.compile(r" (\d{5})(?: \d{4})?(?: ,)?(?: " + _COUNTRY + r")? $")
_COUNTRY_AT_END = re.compile(r"(?: ,)? " + _COUNTRY + r" $")
# a county's part before the state ("..., Ithaca, Tompkins County, NY"): its last word
COUNTY_ENDS = ("county", "co", "co.", "cty")
# the states as an address writes them (USPS's two letters, and their names): an address ending in one Gordium has no
# state-wide place for is in another state, whatever its ZIP code says ("Dallas, TX 14201" is never New York)
US_STATES = (
    "al ak az ar ca co ct de fl ga hi id il in ia ks ky la me md ma mi mn ms mo mt ne nv nh nj nm ny nc nd oh ok or pa "
    "ri sc sd tn tx ut vt va wa wv wi wy dc pr").split() + [
    "alabama", "alaska", "arizona", "arkansas", "california", "colorado", "connecticut", "delaware", "florida",
    "georgia", "hawaii", "idaho", "illinois", "indiana", "iowa", "kansas", "kentucky", "louisiana", "maine", "maryland",
    "massachusetts", "michigan", "minnesota", "mississippi", "missouri", "montana", "nebraska", "nevada",
    "new hampshire", "new jersey", "new mexico", "new york", "north carolina", "north dakota", "ohio", "oklahoma",
    "oregon", "pennsylvania", "rhode island", "south carolina", "south dakota", "tennessee", "texas", "utah", "vermont",
    "virginia", "washington", "west virginia", "wisconsin", "wyoming", "district of columbia", "puerto rico"]
# the last word of a street before its town, where an address has no commas ("106 Ithaca Rd Ithaca NY")
STREET_ENDS = set(
    "st street rd road ave av avenue dr drive ln la lane pl place blvd boulevard way ct court ter terrace pkwy parkway "
    "hwy highway cir circle aly alley plz plaza sq square row trl trail walk path ext hl hill".split())


# the compass words written after a street ("1 Cayuga St N"): part of the street, never a town
DIRECTIONS = set("n s e w ne nw se sw north south east west".split())

# the words that name a unit in a building, never a town: those numbered ("Apt 2", "Suite A100", "Fl 3", "No. 2"), and
# those that never take a number or letter (USPS Publication 28: "Rear", "Upper"), so a letter after them is a town's
UNIT_WORDS = set("apt apartment unit suite ste rm room floor flr fl bldg building lot dept spc space trlr no".split())
UNIT_ALONE = set("rear upper lower bsmt basement ph penthouse ofc office".split())


def _units_out(words: list[str], final: bool = True) -> list[str]:
    """The words with a building's unit taken out, never a town: a unit word with what numbers it ("apt 2", "apt b12",
    "building c", "ste. 100"), a unit word alone ("rear"), a word starting with figures ("2", "3b", "2nd": "#2" is "2"
    once matched), a letter that isn't a compass letter, and the marks left alone ("."). Kept (cold review rounds 9 and
    10): a compass letter or word before more words ("e ithaca", "apt e ithaca": East Ithaca is never the City), a word
    with figures that doesn't start with them ("brooklyn11201"), a two-letter word ending the address ("ste pa": another
    state), "fl" ending the address after no figure ("1 Main St Fl": Florida), and "no" not before figures. final: these
    words end the address (the last comma part)."""
    left, i, n = [], 0, len(words)
    while i < n:
        w = words[i].strip(".")
        more = i + 1 < n
        if w in DIRECTIONS and more:
            left.append(words[i])                                   # a compass word before more words: a town's
            i += 1
        elif not re.search(r"\w", w) or re.match(r"\d", w) or len(w) == 1 or re.search(r"\d", w) and len(w) <= 4:
            i += 1                                                  # "2", "3b", "b", "b12" ("#B12"); never "brooklyn11201"
        elif w in UNIT_ALONE:
            i += 1
        elif w in UNIT_WORDS:
            nxt = words[i + 1].strip(".") if more else ""
            if w == "fl" and final and not more and not (i and re.match(r"\d", words[i - 1])):
                left.append(words[i])                               # "1 Main St Fl": Florida, never a floor
                i += 1
                continue
            if w == "no" and not re.search(r"\d", nxt):
                left.append(words[i])
                i += 1
                continue
            takes = bool(nxt) and (re.search(r"\d", nxt) is not None
                                   or len(nxt) <= 2 and nxt not in DIRECTIONS and not (final and i + 2 == n and len(nxt) == 2)
                                   or nxt in DIRECTIONS and i + 2 == n)          # "Apt E": the unit, ending the address
            i += 2 if takes else 1
        else:
            left.append(words[i])
            i += 1
    return left


def _street_town(words: list[str], own: set[str], shown: str, final: bool = True) -> str | None:
    """The town written in an address's first part after its street, or None for a street alone (with its compass word,
    unit, or the place's own town). The street ends at its first street word and the street words after it ("100
    Spring Hill Rd"): what follows is the town ("1 Main St Rock Hill", "1 Main St East Ithaca"). With no street word,
    only a number and one word is a street ("1 Broadway"); a town alone is that town ("Lansing"); else it is asked."""
    ends = [i for i, w in enumerate(words) if w.rstrip(".") in STREET_ENDS]
    if ends:
        k = ends[0] + 1
        while k < len(words) and words[k].rstrip(".") in STREET_ENDS:
            k += 1
        after = words[k:]
        if after and after[0].rstrip(".") in DIRECTIONS:
            rest_ = _units_out(after[1:], final)
            if not rest_:
                return None                                         # "1 Cayuga St N", "1 Cayuga St N Apt 2"
            if _words(" ".join(rest_)) in own:
                raise UnknownPlace(f"{shown!r}: Gordium can't tell the town from the street. Put a comma before the "
                                   f"town, then its state and ZIP code (\"{' '.join(words[:k + 1]).title()}, "
                                   f"{' '.join(rest_).title()}, ...\" if the compass word is the street's)")
            return _words(" ".join(after))                         # "east ithaca", "n lansing"
        left = _units_out(after, final)
        return None if not left or _words(" ".join(left)) in own else _words(" ".join(left))
    numbered = bool(words) and re.search(r"\d", words[0])
    body = _units_out(words[1:], final) if numbered else words
    town = _words(" ".join(body))
    if not body or town in own:
        return None
    if not numbered:
        return town                                                 # "Lansing", "East Ithaca"
    if len(body) == 1:
        return None                                                 # "1 Broadway"
    if any(_words(" ".join(body[i:])) in own and body[i - 1].rstrip(".") not in DIRECTIONS for i in range(1, len(body))):
        return None                                                 # "1 The Commons Ithaca"
    raise UnknownPlace(f"{shown!r}: Gordium can't tell the town from the street. Add the town, state and ZIP code "
                       "(\"..., Ithaca, NY 14850\")")


class NoState(UnknownPlace):
    """An address whose state can't be read at all (no state words, no ZIP code: a street alone, "106 Ithaca Rd"): the
    one address a place named in the lot facts may stand beside (code_books.place_of; the Rhino plugin's test lots)."""


class OtherState(UnknownPlace):
    """An address whose state Gordium can read and that isn't one it checks, or whose state, town and ZIP code
    disagree: refused whatever place is named (never checked as the place named)."""


def _ends(words: str, phrase: str) -> bool:
    """Whether the matched words end with the phrase, whole words only."""
    return _words(phrase).strip() != "" and words.endswith(_words(phrase))


def _trim(words: str) -> str:
    """The matched words with the commas at their end taken off."""
    return re.sub(r"(?: ,)+ $", " ", words)


def _drop(words: str, phrase: str) -> str:
    """The words with the phrase they end with taken off (and the commas then at their end)."""
    return _trim(words[:len(words) - len(_words(phrase)) + 1])


def _town_named(before: str, name: str) -> bool:
    """Whether the town (the words just before the state) is `name`: the whole of the last comma's part ("..., East
    Ithaca, NY" is not Ithaca); with no comma, the words end with it just after a street's last word ("106 Ithaca Rd
    Ithaca NY") or it is every word ("Brooklyn NY")."""
    if " , " in before:
        return _words(before.rsplit(" , ", 1)[1]) == _words(name)
    if not _ends(before, name):
        return False
    ahead = before[:len(before) - len(_words(name)) + 1].split()
    return not ahead or ahead[-1].rstrip(".") in STREET_ENDS


def _no_town(before: str, known: list[str]) -> bool:
    """Whether the address names no town: nothing before the state, the last comma's part a street (it starts with a
    house number), or, with no comma, a street that ends with no town Gordium knows."""
    if not before.strip(" ,"):
        return True
    if " , " in before:
        return bool(re.match(r" \d", " " + before.rsplit(" , ", 1)[1]))
    return bool(re.match(r" \d", before)) and not any(_ends(before, k) for k in known)


def place_for_address(text, repo: Path = REPO) -> Place | None:
    """The place an address is in, from its words alone (no map is asked; the Setup form's lookup still checks a lot
    against its place's own map): None for no address (blank, or Revit's placeholder). An address is read from its end,
    as it is written: "<street>, <town>, [<county>,] <state> <ZIP>" (a line break is a comma). Never a place guessed:
    whatever can't be told is a plain error saying what to add (UnknownPlace; OtherState for another state, or a state,
    town and ZIP code that disagree). In order:

    1. its state: a state-wide place's state words at its end, or its ZIP code's first figures (a ZIP code of another
       state, or another state's name at the end, is another state);
    2. an address the state's `not_covered` names (New York City: its town, borough or neighbourhood, or ZIP code) is
       refused in its words (NotCovered);
    3. a place in that state Gordium has a zoning rulebook for, when the town is its name (own_words or also_written)
       and not a neighbour's (boundary.neighbours: the Town of Ithaca); its ZIP code, where given, must be one of the
       place's. An address naming no town in a ZIP code a place shares with nearby towns asks for the town;
    4. else the state-wide place (the state law alone, no zoning), which needs the ZIP code: it is what tells New York
       City's many neighbourhoods from the rest of the State."""
    raw = re.sub(r"[\r\n]+", ",", str(text or "")).strip().rstrip(".")      # "..., Ithaca, NY." as "..., NY"
    address = _words(raw)
    if address.strip(" ,") in NO_ADDRESS:
        return None
    shown = " ".join(str(text).split())
    zips = _zips(address)
    rest = _trim(address[:_ZIP_AT_END.search(address).start()] + " " if zips else _COUNTRY_AT_END.sub(" ", address))
    states = statewide_places(repo)
    for s in states:
        a = s.settings["addresses"]
        word = next((w for w in sorted(a["state_words"], key=len, reverse=True) if _ends(rest, w)), None)
        other = None if word else next((w for w in US_STATES if _ends(rest, w)), None)
        if zips and not any(z.startswith(tuple(a["zip_prefixes"])) for z in zips) or not zips and not word:
            continue
        if other:
            raise OtherState(f"{shown!r} names {other.upper() if len(other) == 2 else other.title()} but a {s.name} ZIP "
                             f"code ({zips[0]}): check the address")
        before = _drop(rest, word) if word else rest
        zoned = [p for p in places(repo) if p.folder.parent.resolve() == s.folder.parent.resolve()]
        counties = {w for p in zoned for w in p.addresses.get("county_words") or [] if w not in COUNTY_ENDS}
        if " , " in before and (before.rsplit(" , ", 1)[1].split()[-1] in COUNTY_ENDS
                                or before.rsplit(" , ", 1)[1].strip() in counties):
            before = _trim(before.rsplit(" , ", 1)[0] + " ")      # "..., Ithaca, Tompkins County (Co., or Tompkins), NY"
        for n in s.settings.get("not_covered") or []:
            if any(_town_named(before, w) for w in n.get("words") or []) or any(
                    z.startswith(tuple(str(x) for x in n.get("zip_prefixes") or [])) for z in zips):
                raise NotCovered(" ".join(n["why"].split()))
        known = [w for p in zoned for w in [*(p.addresses.get("own_words") or []), *(p.addresses.get("also_written") or []),
                                            *p.neighbours.values(), *(p.addresses.get("nearby_places") or [])]]
        no_town = _no_town(before, known)
        for p in zoned:
            a = p.addresses
            if no_town:
                if any(z in (a.get("zip_codes") or []) for z in zips):
                    raise UnknownPlace(f"{shown!r} gives no town, and its ZIP code is shared by {p.name} and towns "
                                       f"near it: add the town (\"..., Ithaca, NY {zips[0]}\")")
                continue
            if any(_town_named(before, o) for o in p.neighbours.values()):
                continue
            if any(_town_named(before, n) for n in [*(a.get("own_words") or []), *(a.get("also_written") or [])]):
                if zips and not any(z in (a.get("zip_codes") or []) for z in zips):
                    raise OtherState(f"{shown!r} names {p.name} but the ZIP code {zips[0]}, which isn't one of its "
                                     "own: check the address")
                return p
            # no comma before the town, and the words end with the place's name after something that isn't a street's
            # last word ("400 Mitchell St Apt 2 Ithaca NY"): which town it is can't be told, so it is asked, never
            # taken as the State's (review round 4: City addresses lost their zoning)
            # ... nor in the last comma's part ("400 Mitchell St, Apt 2 Ithaca, NY": a unit or a street, its figures or
            # a street's word, never a town such as "East Ithaca")
            tail = _words(before.rsplit(" , ", 1)[1]) if " , " in before else before
            if any(_ends(tail, n) for n in [*(a.get("own_words") or []), *(a.get("also_written") or [])]) and (
                    " , " not in before or re.search(r"\d", tail)
                    or any(w.rstrip(".") in STREET_ENDS for w in tail.split())):
                raise UnknownPlace(f"{shown!r}: Gordium can't tell the town from the street. Put a comma before the "
                                   f"town (\"400 Mitchell St Apt 2, Ithaca, NY 14850\")")
        if not zips:
            raise UnknownPlace(f"{shown!r} has no ZIP code: add it (\"..., Buffalo, NY 14201\"). Outside the places "
                               f"Gordium has zoning for, the ZIP code tells which of {s.name}'s codes apply (New York "
                               "City has its own)" if not no_town else
                               f"{shown!r} names no town: add the town and ZIP code (\"..., Buffalo, NY 14201\")")
        return s
    # another state only where the address is written with its town (a comma) or a ZIP code: "5 Highland Ct" is a
    # street (Court), never Connecticut (review round 3)
    if zips or " , " in rest and any(_ends(rest, w) for w in US_STATES):
        raise OtherState(f"{shown!r} is in a state Gordium doesn't check yet. Gordium checks addresses in "
                         f"{', '.join(s.name for s in states) or 'none'}")
    # no state read: only a street alone, or one with a zoning place's own town, is NoState (a place named beside it
    # stands); any other town written is never left to a place named beside it (review rounds 4 and 5: "1 Main St,
    # Brooklyn" and "1 Main St, Cayuga Heights" were checked as the City of Ithaca's)
    own = {_words(n) for p in places(repo) for n in [*(p.addresses.get("own_words") or []),
                                                     *(p.addresses.get("also_written") or [])]}
    # the towns Gordium knows by name that aren't a place's own (New York City's words, each place's neighbours and
    # nearby places): an address ending with one is that town, whatever its street looks like ("1 Richmond Hill",
    # "1 Lansing", "1 Main St, Apt 2 Lansing": cold review round 7)
    nyc = [(n, {_words(w) for w in n.get("words") or []}) for st in states for n in st.settings.get("not_covered") or []]
    others = {_words(w) for p in places(repo) for w in [*p.neighbours.values(), *(p.addresses.get("nearby_places") or [])]}
    split = rest.split(" , ")
    tails = [_words(" ".join(_units_out(part.split(), final=k == len(split) - 1))) for k, part in enumerate(split)]
    for n, ws in nyc:
        if any(_ends(t, w) for t in tails for w in ws):
            raise NotCovered(" ".join(n["why"].split()))
    if any(_ends(t, w) for t in tails for w in others - own):
        raise UnknownPlace(f"{shown!r} names a town near {', '.join(sorted({p.name for p in places(repo)}))} with no "
                           "state: add the town, state and ZIP code (\"..., Lansing, NY 14882\"), so its own codes are used")
    # a street alone, read part by part (cold review rounds 6 to 8): the first part a street, its compass word and its
    # unit, then the place's own town; every later part a unit or the place's own town. Anything else is a town (never
    # left to the place named beside it), or, where the street can't be told from a town, asked for.
    parts = [p.split() for p in rest.split(" , ")]
    town = _street_town(parts[0], own, shown, final=len(parts) == 1)
    for k, part in enumerate(parts[1:], 1):
        left = _units_out(part, final=k == len(parts) - 1)
        if town is None and left and _words(" ".join(left)) not in own:
            town = _words(" ".join(left))
    named = town is not None
    if named:
        for s in states:
            for n in s.settings.get("not_covered") or []:
                if any(_ends(town, w) for w in n.get("words") or []):
                    raise NotCovered(" ".join(n["why"].split()))
        raise UnknownPlace(f"{shown!r} names {town.strip().title()} with no state: add the state and ZIP code "
                           "(\"..., Lansing, NY 14882\"), so the town's own codes are used")
    raise NoState(f"Gordium can't tell which state {shown!r} is in: add the town, state and ZIP code (\"..., "
                       f"Buffalo, NY 14201\"). Gordium checks addresses in {', '.join(s.name for s in states) or 'none'}")
