"""Which code books a check runs: the books in force at the lot's address that Gordium checks, as the architect chose
them in Setup (Ben's adjustment 6, "the address decides the codes"; Linear GOD-7, "run checks dependent on whatever
code book an architect selects"). Plain code over the registry, no AI; it decides no result, only which laws are run.

    p = place_of(facts)          # the lot's place: its jurisdiction (its parcel map's), else its address's state-wide one
    books(p)                     # [{key, title, by, kind}]: the place's zoning (where Gordium has it), then each state law
    chosen(facts, p)             # the keys of the books chosen (facts["code_books"]; none given: every one)

- **The place.** A place with zoning only from its own parcel map: the lot facts' jurisdiction, which a host names
  only after that map found the lot (place_of). Otherwise the address's strict ending ("..., NY 14201") decides the
  state-wide place (rule_format.place.place_for_address), and an address without one is asked for. An address's words
  never place a lot (Ben, 2026-12-08: eleven review rounds showed reading towns from free text can't be made safe).
- **No zoning here** (a state-wide place: New York State outside every place Gordium has a zoning rulebook for): no
  district is asked or checked; the results carry one "not checked" item in the place's own words (statewide.yaml
  `no_zoning_words`), so the design is never said to comply while its zoning wasn't checked (principle 4), and it is one
  line, never a needs-review row per zoning rule.
- **A book left out in Setup** is never run, and shows no row of its own: one "not checked" item says it was left out,
  which holds the design at needs review (never a pass of what wasn't checked).
"""

from pathlib import Path

from rule_format.place import (NoStateZip, Place, UnknownPlace, place, place_for_address, state_zip,
                               zoning_places_for_zip)

from design_checker import present

ZONING = "zoning"                     # the place's own zoning code's key (a state law's is its folder, <state>/<name>)
FACT = "code_books"                   # the lot fact: the keys chosen in Setup (a list), or not given: every one
ZONING_ID = "code_books.zoning"       # the item saying zoning wasn't checked (no rulebook here, or left out)
LEFT_OUT_ID = "code_books.left_out#"  # ... and one per state book left out, its key after the #
# (review round 2: no Setup tick chooses the books yet, so the words name none: the choice is the lot fact code_books)
LEFT_OUT_WHY = ("The {title} was left out of the code books chosen for this check: it wasn't checked, so the design "
                "isn't said to comply with it. Review it yourself, or check again with it chosen")
ZONING_LEFT_OUT_WHY = ("Zoning ({title}) was left out of the code books chosen for this check: it wasn't checked, so "
                       "the design isn't said to comply with it. Review it yourself, or check again with it chosen")
NOT_CHECKED_SHORT = "not checked"
# a book the architect left out in Setup, as its one line and its section say it (GOD-21, the Setup redesign's code
# books screen: "Its rules then show 'left out by you, not checked', never pass"); the lot fact code_books lists the
# books chosen, so a book a place adds after a project chose its books reads as left out too (still never a pass)
LEFT_OUT_SHORT = "left out by you, not checked"


def place_of(facts: dict) -> Place:
    """The lot's place (module docstring). Its words never place it in a place with zoning (Ben, 2026-12-08): that
    place is the lot facts' jurisdiction, which a host names only from that place's own parcel map (the Revit add-in:
    a Look up that found the lot there, saved with the project for that address; the Rhino plugin, the City's own:
    its lookup, or the architect's yes to "is this lot in the City?"). Without one, the address's strict ending
    decides the state-wide place (rule_format.place.place_for_address: "..., NY 14201"), else the lot is refused in
    plain words (ValueError) asking for the address with its town, state and ZIP code.

    A jurisdiction named beside an address whose ending contradicts it is refused, never checked: another state, New
    York City, or a ZIP code that isn't one of the named place's own (a saved place kept after the address changed)."""
    facts = facts or {}
    named, address = facts.get("jurisdiction"), facts.get("address")
    try:
        found = place_for_address(address) if isinstance(address, str) else None
        unread = None
    except NoStateZip as e:
        found, unread = None, e       # no "<state> <ZIP code>" ending: asked for, unless a place is named
    except UnknownPlace as e:         # another state, New York City, a state and ZIP code that disagree: refused
        #                               whatever place is named, never checked as the place named
        raise ValueError(f"lot facts: {e}") from None
    if not named:
        if found is not None:
            return found
        if unread is not None:
            raise ValueError(f"lot facts: {unread}")
        raise ValueError("lot facts: no jurisdiction given, and no address to find it from: type the project's "
                         "address, with its town, state and ZIP code (it decides which codes apply)")
    from design_checker.egress import refuse_state_alone
    refuse_state_alone(named)         # a state law's folder named as the place: refused in its own words
    try:
        p = place(named)
    except UnknownPlace as e:
        raise ValueError(f"lot facts: {e}") from None
    if not p.has_zoning:              # a state-wide place is the place of an address, never of none (review round 4)
        if found is None:
            raise ValueError(f"lot facts: {p.name} is checked by the project's address: type it, with its town, "
                             f"state and ZIP code (it decides which codes apply)")
        if found.folder.resolve() != p.folder.resolve():
            raise ValueError(f"lot facts: the address {address!r} is in {found.name}, but the facts name {p.name}: "
                             "check again so the codes of the address are used")
        return p
    if found is not None:             # the place's own parcel map placed the lot: its ZIP code must be the place's
        zip_code = state_zip(address)[1]
        if zip_code not in (p.addresses.get("zip_codes") or []):
            raise ValueError(f"lot facts: the address {address!r} has the ZIP code {zip_code}, which isn't one of "
                             f"{p.name}'s: look the address up again in Project details, so the codes of the address are used")
    return p


def resolved(facts: dict) -> dict:
    """The lot facts with their jurisdiction named (place_of): what every later step reads."""
    p = place_of(facts)
    return facts if facts.get("jurisdiction") == p.jurisdiction else {**facts, "jurisdiction": p.jurisdiction}


def books(p) -> list[dict]:
    """The code books Gordium checks at the place, in the Setup form's order: the place's zoning code (where Gordium has
    a rulebook for it), then each state law it inherits. Each {key, title (as the law names the book), by, kind}: the
    titles are the Codes view's (codes_in_force), so the form, the check and the results name each book alike."""
    from design_checker.codes_in_force import codes
    p = place(p)
    out = []
    for c in codes(p.jurisdiction):
        if c["gordium"] in ("checks", "checks_part") and c.get("key"):
            out.append({"key": c["key"], "title": c["title"], "by": c.get("by"),
                        "kind": ZONING if c["key"] == ZONING else "state"})
    return out


def chosen(facts: dict, p) -> set[str]:
    """The keys of the books the check runs: facts["code_books"] where given (every key one of books(p), at least one),
    else every book Gordium checks at the place. Anything else is refused in words (ValueError), never read as all."""
    p = place(p)
    keys = [b["key"] for b in books(p)]
    given = (facts or {}).get(FACT)
    if given is None:
        return set(keys)
    if not (isinstance(given, list) and all(isinstance(k, str) for k in given)):
        raise ValueError(f"lot facts: {FACT} must be a list of code book keys")
    unknown = sorted(set(given) - set(keys))
    if unknown:
        raise ValueError(f"lot facts: {FACT} names {', '.join(unknown)}, which Gordium doesn't check at {p.name} "
                         f"(it checks {', '.join(keys)})")
    if not given:
        raise ValueError("lot facts: no code book chosen: tick at least one in Project details (Code books)")
    return set(given)


OFF = "zoning_off"                    # the lot fact a host sends with zoning turned off (Linear GOD-109)
ZONING_OFF_NAME = "Zoning: not checked"
ZONING_OFF_WHY = ("Gordium doesn't check zoning for now: this check covers the building codes only, so the design "
                  "isn't said to comply with zoning. Review zoning against the local zoning code yourself")


def zoning_off(facts: dict) -> bool:
    """Whether the host turned zoning off (the lot fact zoning_off: the Revit add-in's ZoningSwitch, Linear GOD-109)."""
    return (facts or {}).get(OFF) is True


def facts_read(p) -> dict[str, list[str]]:
    """Which lot facts each code book Gordium checks at the place reads, by its key: what the Setup form asks only where
    a book in use reads it (Linear GOD-109: a fact no rule in use reads is never asked; its saved value stays). Derived,
    never kept by hand:

    - a state law: the lot facts its rules' formulas name (applies_when, met_when, check, review_when), the facts its
      code choice reads (code_scope.FACTS and READS: which book governs), and the ground its story places are measured
      from (story_place.GROUND_FACTS);
    - the place's zoning: every lot fact. Its measuring reads the lot (yards, the street, the ground) beside its
      rulebooks' formulas, and what that measuring reads isn't listed anywhere, so the superset: never a fact it reads
      left unasked."""
    from model_measurement.project import FACT_FIELDS
    from model_measurement.routes.story_place import GROUND_FACTS
    from design_checker import code_scope, egress
    from design_checker.setup_facts import _formulas
    p = place(p)
    lot = set(FACT_FIELDS)
    always = set(code_scope.READS) | set(GROUND_FACTS)
    out = {}
    for law in egress.laws(p.jurisdiction)["laws"]:
        named = set().union(*(n for _, _, n in _formulas(law["rules"]))) if law["rules"] else set()
        out[law["key"]] = sorted((named | always) & lot)
    if p.has_zoning:
        out[ZONING] = sorted(lot)
    return out


def zoning_runs(facts: dict, p) -> bool:
    """Whether the check runs the place's zoning: Gordium has it here, it was chosen, and the host hasn't turned
    zoning off."""
    p = place(p)
    return p.has_zoning and ZONING in chosen(facts, p) and not zoning_off(facts)


def _item(item_id: str, name: str, reason: str, **more) -> dict:
    return {"id": item_id, "rule": None, "name": name, "group": "code_books", "status": present.NOT_CHECKED,
            "mark": present.MARK[present.NOT_CHECKED], "proposed": "", "required": "", "margin": "", "sign": "",
            "zoom": None, "measure": None, "objects": [], "points": None, "hint": None, "code_not_checked": True,
            "reason": reason, "detail": {"line": "", "quotes": [], "citation": "", "links": [], "calc": None,
                                          "scope": "", "precision": "", "at_limit": None}, **more}


def zoning_title(p, facts: dict | None = None) -> str:
    """The zoning section's title: "Zoning (City of Ithaca)", or "Local zoning" where Gordium has none, or "Zoning"
    where the host turned zoning off (zoning_off)."""
    if zoning_off(facts):
        return "Zoning"
    p = place(p)
    return f"Zoning ({p.name})" if p.has_zoning else "Local zoning"


LOOK_UP_WORDS = (" If the lot is in the {name}, look its address up in Gordium's Project details: Gordium checks the {name}'s "
                 "zoning only once the {name}'s own parcel map finds the lot (its ZIP code {zip} is shared with the "
                 "towns around it)")


def no_zoning_words(p, address) -> str:
    """Why local zoning isn't checked at a state-wide place, in its own words (statewide.yaml no_zoning_words), and,
    where the address's ZIP code is also one of a place Gordium has zoning for, how its zoning is checked there: only
    its own parcel map tells its lots from its neighbours' (the Town of Ithaca shares the City's 14850)."""
    p = place(p)
    words = p.no_zoning_words or f"Gordium has no zoning rulebook for {p.name}"
    found = state_zip(address) if isinstance(address, str) else None
    for z in zoning_places_for_zip(found[1] if found else None):
        words += LOOK_UP_WORDS.format(name=z.name, zip=found[1])
    return words


def zoning_item(facts: dict, p) -> dict | None:
    """The one item saying zoning wasn't checked (no rulebook here, or left out in Setup), or None where it runs."""
    p = place(p)
    if zoning_runs(facts, p):
        return None
    if zoning_off(facts):              # turned off by the host: one line, the same at every place (GOD-109)
        return _item(ZONING_ID, ZONING_OFF_NAME, ZONING_OFF_WHY, code_book=ZONING)
    if not p.has_zoning:
        words = no_zoning_words(p, (facts or {}).get("address"))
        return _item(ZONING_ID, "Local zoning: not checked", words, code_book=ZONING)
    title = next((b["title"] for b in books(p) if b["key"] == ZONING), zoning_title(p))
    return _item(ZONING_ID, f"{zoning_title(p)}: {LEFT_OUT_SHORT}", ZONING_LEFT_OUT_WHY.format(title=title),
                 code_book=ZONING)


def left_out_item(law: dict, title: str) -> dict:
    """The one item of a state book left out in Setup that would have run (egress.check): never a row of its rules."""
    return {**_item(LEFT_OUT_ID + law["key"], f"{title}: {LEFT_OUT_SHORT}", LEFT_OUT_WHY.format(title=title),
                    code_book=law["key"]),
            "group": present.LAW_GROUP, "law": law["title"], "law_short": law["short"], "law_key": law["key"],
            "code": None}


def title_of(found: dict, law: dict) -> str:
    """A state law's book title as the codes list names it ("2025 Building Code of New York State (BCNYS)"), else its
    results title."""
    try:
        return next(b["title"] for b in books(found_place(found)) if b["key"] == law["key"])
    except (StopIteration, UnknownPlace, ValueError):
        return law["title"]


def found_place(found: dict):
    """The place egress.laws read (its `jurisdiction`)."""
    return place(found["jurisdiction"])


def listed(p, chosen_keys: set[str], ran: dict | None = None) -> list[dict]:
    """What the results' code menu lists: every book Gordium checks at the place, by name, each saying whether it was
    chosen and whether it ran ({key: True} from the check: a state book that covers another kind of building doesn't
    run, chosen or not), in the Setup form's order."""
    ran = ran or {}
    return [{**b, "chosen": b["key"] in chosen_keys, "ran": bool(ran.get(b["key"]))} for b in books(p)]


def stated_values(facts: dict) -> dict:
    """The values a check with no zoning reads (no zoning measuring ran): the facts egress and the code choice read,
    as stated. A fact not stated is left out (not known: its rows need review)."""
    from design_checker import code_scope
    keys = set(code_scope.FACTS) | set(code_scope.READS)
    return {k: v for k, v in (facts or {}).items() if k in keys and v is not None}


def uses(p) -> list[str]:
    """The use words a check here reads (its own uses.yaml, or the one its use_words_from names), in the file's order."""
    from design_checker import code_scope
    return list(code_scope.use_names(Path(place(p).uses_folder)))
