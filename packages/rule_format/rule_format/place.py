"""The registry of places: each place's settings file, regulations/jurisdictions/<state>/<place>/jurisdiction.yaml,
read and checked in one place. Code that needs to know something about a place (its name, its boundary codes, its
coordinate system, its law file, which lookup and measuring code serve it) asks here, never types it in.

    place("new_york/ithaca_city")          # by <state>/<place>, by its folder in the repo, or by any folder path
    places()                                # every place in the repo that has a settings file
    plugin_place()                          # the place the Rhino plugin checks (the only one, for now)
    only_place(who, then)                   # the one place, for a tool that reads one (else a plain error)
    place_for_address("288 Linwood Ave, Buffalo, NY 14209")   # the state-wide place of an address ending with its
                                            # state's two letters and ZIP code, else a plain error: never a place with
                                            # zoning (only its own parcel map places a lot there)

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

STATEWIDE_REQUIRED = {"name": str, "no_zoning_words": str, "inherits": list, "addresses": dict}
USES = "4_term_definitions/uses.yaml"   # a place's use words (the Setup form's Use choices)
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
    # its use words: its own (4_term_definitions/uses.yaml, in the words of the laws it inherits: the client-model eval
    # of 2026-12-08 found a city's zoning chart offered at a Buffalo address), or another place's its use_words_from names
    other = settings.get("use_words_from")
    if other is not None and not isinstance(other, str):
        out.append("use_words_from must be text (a place's folder) where given")
    elif other is not None:
        uses = folder.parent.parent / other
        if not (uses / SETTINGS).is_file() or not (uses / USES).is_file():
            out.append(f"use_words_from {other!r}: no place with a {USES} there")
    elif not (folder / USES).is_file():
        out.append(f"no use words: a {USES} of its own, or use_words_from naming a place's")
    a = settings["addresses"]
    if isinstance(a.get("state_words"), list) and not any(isinstance(w, str) and len(w) == 2 and w.isalpha()
                                                          for w in a["state_words"]):
        out.append("addresses.state_words names no state's two letters (the only state an address's ending gives)")
    for k in ("state_words", "zip_prefixes"):
        words = a.get(k)
        if not (isinstance(words, list) and words and all(isinstance(w, str) and w.strip() and w == w.lower()
                                                           for w in words)):
            out.append(f"addresses.{k} must be a list of lowercase words")
    if any(not w.isdigit() for w in a.get("zip_prefixes") or [] if isinstance(w, str)):
        out.append("addresses.zip_prefixes must be digits")
    for i, n in enumerate(settings.get("not_covered") or []):
        # by ZIP code only: an address's words never place it (place_for_address), so a list of words would be
        # read by no one and only seem to refuse
        if not (isinstance(n, dict) and set(n) == {"why", "zip_prefixes"} and isinstance(n["why"], str)
                and n["why"].strip() and isinstance(n["zip_prefixes"], list) and n["zip_prefixes"]
                and all(isinstance(z, str) and z.isdigit() for z in n["zip_prefixes"])):
            out.append(f"not_covered[{i}] needs exactly its why in words and a list of zip_prefixes (digits)")
    return out + inherit_problems(folder, {"inherits": settings["inherits"]})


def statewide_use_problems(folder: Path, use_cache: bool = True, entries=None) -> tuple[list[str], list[str]]:
    """What's wrong with a state-wide place's own use words (its 4_term_definitions/uses.yaml; none, nothing): each is
    checked as the uses file of the law its source quotes, that law one the place inherits and named in the source
    (`law`), so every quote is the book's exact words where the code cache holds the book (skipped quotes are listed,
    "not checked here", never passed). (problems, the quotes not checked here.) Read by `python -m rule_format`. `entries`: the file's
    entries as read (a test's edited copy), else read from the file."""
    from .rulebook import Context, load, validate_terms
    path = Path(folder) / USES
    if entries is None and not path.is_file():
        return [], []
    try:
        entries = load(path) if entries is None else entries
        settings = yaml.safe_load((Path(folder) / STATEWIDE_SETTINGS).read_text(encoding="utf-8")) or {}
    except Exception as e:  # reported, never raised
        return [f"can't be read ({type(e).__name__}: {e})"], []
    if not isinstance(entries, dict) or not entries:
        return ["file must be a non-empty mapping of id -> entry"], []
    inherits = [k for k in settings.get("inherits") or [] if isinstance(k, str)]
    out, skipped, by_law = [], [], {}
    for key, entry in entries.items():
        sources = entry.get("sources") if isinstance(entry, dict) else None
        if not (isinstance(sources, list) and sources and all(isinstance(s, dict) for s in sources)):
            out.append(f"{key}: needs its sources, each quoting a law this place inherits")
            continue
        for i, s in enumerate(sources):
            if s.get("law") not in inherits:
                out.append(f"{key}: source {i + 1} names law {s.get('law')!r}, not one this place inherits "
                           f"({', '.join(inherits) or 'none'})")
                continue
            own = {k: v for k, v in s.items() if k != "law"}      # that law's own document, as its own files cite it
            by_law.setdefault(s["law"], {}).setdefault(key, {**entry, "sources": []})["sources"].append(own)
    root = Path(folder).parents[1]
    for law, part in by_law.items():
        try:
            ctx = Context.for_jurisdiction(root / law, use_cache=use_cache)
        except Exception as e:  # reported, never raised
            out.append(f"{law}: can't load its sources ({type(e).__name__}: {e})")
            continue
        out += [f"{x} (quoting {law})" for x in validate_terms(part, ctx, "uses")]
        skipped += ctx.skipped
    return out, skipped


def statewide_places(repo: Path = REPO) -> list[Place]:
    """Every state-wide place under regulations/jurisdictions/ (a statewide.yaml), in a stable order."""
    return [_read(str(p.parent.resolve())) for p in sorted((Path(repo) / JURISDICTIONS).glob(f"*/*/{STATEWIDE_SETTINGS}"))]



# ---- the place of an address (Ben, 2026-12-08: the place is never read from an address's wording) -----------------
# Eleven rounds of cold review showed that telling a town from a street, a unit or a state in free text can't be made
# safe: each fix opened another way to check a lot under the wrong place's codes. So an address's words decide only
# the state-wide place, from a strict ending ("..., NY 14201"), and never a place with a zoning rulebook: that one is
# decided only by its own parcel map (the Setup form's Look up: site_lookup finds the lot there), saved with the project
# and sent as the lot's jurisdiction (design_checker.code_books.place_of).

# the two letters USPS writes for each state (Publication 28, Appendix B), and DC and Puerto Rico
US_STATES = frozenset(
    "al ak az ar ca co ct de fl ga hi id il in ia ks ky la me md ma mi mn ms mo mt ne nv nh nj nm ny nc nd oh ok or pa "
    "ri sc sd tn tx ut vt va wa wv wi wy dc pr".split())
# the address's end: a separator, the state's two letters, an optional comma, the 5-figure ZIP code (ZIP+4's "-1234"
# allowed), and an optional closing "USA" or "United States"; nothing else may follow
_STATE_ZIP_AT_END = re.compile(
    r"(?:^|[\s,])([A-Za-z]{2})\s*,?\s+(\d{5})(?:-\d{4})?(?:\s*,?\s*(?:usa|u\.s\.a\.|united states))?\s*\.?\s*$",
    re.IGNORECASE)
EXAMPLE = "\"..., Buffalo, NY 14201\""


class NoStateZip(UnknownPlace):
    """An address that doesn't end with a state's two letters and a ZIP code ("..., NY 14201"): its place is asked,
    never guessed from its words. A place a host named beside it (from its own parcel map) stands
    (design_checker.code_books.place_of)."""


class OtherState(UnknownPlace):
    """An address in a state Gordium doesn't check, or whose state and ZIP code disagree."""


def state_zip(text) -> tuple[str, str] | None:
    """The address's state (its two letters, lowercase) and ZIP code (5 figures), read only from its strict ending
    ("..., Ithaca, NY 14850", "NY, 14850-1234", a closing "USA"), else None. A line break counts as a comma."""
    found = _STATE_ZIP_AT_END.search(_one_line(text))
    return (found.group(1).lower(), found.group(2)) if found else None


def _one_line(text) -> str:
    """An address as read: its lines joined by ", ", one space between words, no comma, period or space at its ends
    (the one tidying every reader of an address's ending uses: review of 000e13026, a check crashed on "NY 14850,")."""
    return " ".join(re.sub(r"[\r\n]+", ", ", str(text or "")).split()).strip(" ,.")


def place_for_address(text, repo: Path = REPO) -> "Place | None":
    """The state-wide place an address is in, from its strict ending alone (state_zip), or None for no address (blank,
    or Revit's placeholder). Never a place Gordium has a zoning rulebook for: that is decided only by the place's own
    parcel map (module note above). In order:

    1. no "<two letters> <ZIP code>" ending: NoStateZip (the address is asked for with its town, state and ZIP code);
    2. letters that aren't a state's, or another state's: OtherState (a New York ZIP code after "CT" is asked about,
       never read as either state);
    3. a ZIP code that isn't the state's own (USPS: statewide.yaml addresses.zip_prefixes): OtherState;
    4. a ZIP code the state's settings say its state law doesn't govern (New York City: statewide.yaml not_covered,
       from the City's own ZIP code list): NotCovered, in its words;
    5. else the state-wide place: the state's law alone, local zoning not checked."""
    one_line = _one_line(text)
    if one_line.lower() in NO_ADDRESS:
        return None
    states = statewide_places(repo)
    checked = ", ".join(s.name for s in states) or "none"
    found = state_zip(one_line)
    if found is None:
        raise NoStateZip(f"Gordium can't tell which codes apply to {one_line!r}: type the address with its town, "
                         f"state and ZIP code ({EXAMPLE}). Gordium checks addresses in {checked}")
    letters, zip_code = found
    for s in states:
        a = s.settings["addresses"]
        own = {w for w in a["state_words"] if len(w) == 2 and w.isalpha()}
        in_state = zip_code.startswith(tuple(a["zip_prefixes"]))
        if letters not in own:
            if in_state and letters in US_STATES:
                raise OtherState(f"{one_line!r} ends with {letters.upper()} but a {s.name} ZIP code ({zip_code}): "
                                 f"check the address ({EXAMPLE})")
            continue
        if not in_state:
            raise OtherState(f"{one_line!r} names {letters.upper()} but the ZIP code {zip_code}, which isn't one of "
                             f"{s.name}'s: check the address")
        for n in s.settings.get("not_covered") or []:
            if zip_code.startswith(tuple(str(x) for x in n.get("zip_prefixes") or [])):
                raise NotCovered(" ".join(n["why"].split()))
        return s
    if letters in US_STATES:
        raise OtherState(f"{one_line!r} is in a state Gordium doesn't check yet. Gordium checks addresses in {checked}")
    raise NoStateZip(f"Gordium can't tell which codes apply to {one_line!r}: {letters.upper()} isn't a state. Type "
                     f"the address with its town, state and ZIP code ({EXAMPLE})")


def zoning_places_for_zip(zip_code: str | None, repo: Path = REPO) -> list[Place]:
    """The places Gordium has zoning for whose ZIP codes include this one (jurisdiction.yaml addresses.zip_codes): a
    lot placed state-wide by its ZIP code may be in one, which only its parcel map can tell (the Setup form says so)."""
    return [p for p in places(repo) if zip_code and zip_code in (p.addresses.get("zip_codes") or [])]
