"""Why a Building Code rule doesn't apply, in the architect's own words, and the per-group rules of a building of two
or more groups. Plain code, no AI.

Words (`words`): a rule set aside by its applies_when on the building facts says what the architect stated that sets
it aside, in plain words naming the mark ("Not applicable, as you stated: the building has no sprinkler system
(Gordium: Sprinkler system)"), never its formula, a measure's name, True/False/None or "name = value" (Europa's
restaurant, PR #409's pinned words). Only the facts that decide it are named:
each stated fact the formula reads without which it would no longer be set aside (all of them where no one alone
decides it). A fact worked out from a statement (code_scope.DERIVED: group_h_present from the occupancy groups) is said
as that statement, with what it means for this rule ("the building's groups are A-2 and B, none of them Group H"). Where a fact
that decides it wasn't stated (the model shows it, or its value isn't the statement's own), a neutral sentence names
the marks, never the code.

Two or more groups (`groups_reached`, `reached_why`): code_scope gives the building one occupancy_group, the group, or
"mixed" for two or more. A rule written for some groups (903.2.1.2 for Group A-2, Table 1017.2's rows) is then not
applicable to "mixed", even where a stated group is one of its own: a portion of the building is that group, and its
requirements reach that portion (BCNYS Section 508, Mixed Use and Occupancy; 1004.4 for the means of egress). So such a
rule is never "not applicable" in a building of two or more groups where its applies_when holds, or can't be worked
out, for one of the stated groups: it is a person's check (needs review), as the building's "two or more groups" flags
are (903.2's, Table 1017.2's). The checker decides it (egress._flag_item for a flag, each_part.check_parts for each
part's rows), so every surface reads the same answer. A rule none of whose groups is stated stays not applicable, and
says so ("none of them Group H"). Never a pass: a row moved here is always needs review.
"""

from rule_format import formula
from rule_format.formula import EvaluationError, FormulaError, MissingMeasure

from design_checker import code_scope

# the building facts as stated (the building block's, each of the right kind: code_scope._given), in the law's values
# beside the measures worked out from them (egress._law_values); read by no formula
GIVEN = "building_facts_given"
GROUP = "occupancy_group"

# a stated value in the mark's own words (the Revit add-in's dropdowns: Marks.cs SprinklerWords, StandpipeWords...),
# "none" in lower case, as a sentence says it
VALUE_WORDS = {"sprinkler": {"none": "none", "nfpa_13": "NFPA 13", "nfpa_13r": "NFPA 13R", "nfpa_13d": "NFPA 13D"},
               "standpipe": {"none": "none", "class_i": "Class I", "class_ii": "Class II", "class_iii": "Class III"},
               "method": {"prescriptive": "Prescriptive", "work_area": "Work area", "performance": "Performance"},
               "level": {"level_1": "Level 1", "level_2": "Level 2", "level_3": "Level 3"},
               # Chapters 5 and 6's B5: the type as 602 names it ("Construction type: Type VB")
               "construction_type": {**{t: f"Type {t}" for t in code_scope.CONSTRUCTION_TYPES},
                                     code_scope.CONSTRUCTION_MIXED: "more than one type"}}
# a system stated, as a sentence says it: (where it is none, where it is one)
SYSTEM_SAID = {"sprinkler_system": ("the building has no sprinkler system", "the building's sprinkler system is {word}"),
               "standpipe_system": ("the building has no standpipe system", "the building's standpipe system is {word}")}
# a group fact worked out from the occupancy groups (code_scope.DERIVED), as the groups it asks about
GROUP_FACTS = {"group_h_present": "Group H", "group_r_present": "Group R",
               "group_i1_i2_i3_present": "Group I-1, I-2 or I-3", "occupancy_group_i4": "Group I-4"}
# the families of groups said by their letter where a rule lists every one of them
FAMILIES = {"A": ("A-1", "A-2", "A-3", "A-4", "A-5"), "F": ("F-1", "F-2"), "H": ("H-1", "H-2", "H-3", "H-4", "H-5"),
            "I": ("I-1", "I-2", "I-3", "I-4"), "R": ("R-1", "R-2", "R-3", "R-4"), "S": ("S-1", "S-2")}

NOT_APPLICABLE_STATED = "Not applicable, as you stated: {said}"
# where what decides it isn't the statement alone (the model shows it, or Gordium works it out beside the statement):
# the marks named, never a claim about where the value came from
NOT_APPLICABLE_NEUTRAL = "Not applicable to the building's facts as Gordium has them: {marks}"
# a stated NFPA 13R system 903.3.1.2 doesn't count (code_scope.nfpa_13r_counts False): why, each limit by its mark
NOT_COUNTED_13R = ("the building's sprinkler system is NFPA 13R, which 903.3.1.2 doesn't count {why} "
                   "(Gordium: Sprinkler system; {marks})")
NOT_COUNTED_WHY = {
    "groups": ("outside Group R occupancies", "Gordium: Occupancy groups"),
    "stories": ("above four stories above grade plane", "Gordium: Stories above grade plane: {stories}"),
    "heights": ("outside its heights of fire department vehicle access", "Gordium: 13R heights within limits: No"),
    "high_rise": ("in a Group R-2 high-rise", "Gordium: High-rise building: Yes")}


def _13r_not_counted(name: str, values: dict, given: dict) -> str | None:
    """A stated NFPA 13R system that 903.3.1.2 doesn't count (sprinklered_903_3_1_2 no beside the stated system),
    with the limit the statements break (code_scope.nfpa_13r_counts' order), in words; None for anything else."""
    if name != "sprinklered_903_3_1_2" or values.get(name) is not False or given.get("sprinkler_system") != "nfpa_13r" \
            or code_scope.nfpa_13r_counts(given) is not False:
        return None
    groups = given.get("occupancy_groups") or []
    stories = given.get("stories_above_grade_plane")
    if not any(g.startswith("R-") or g == "I-1" for g in groups):
        key = "groups"
    elif isinstance(stories, (int, float)) and stories > code_scope.NFPA_13R_STORIES:
        key = "stories"
    elif given.get("nfpa_13r_heights_within") is False:
        key = "heights"
    else:
        key = "high_rise"
    why, marks = NOT_COUNTED_WHY[key]
    return NOT_COUNTED_13R.format(why=why, marks=marks.format(stories=stories))
# a per-group rule in a building of two or more groups (the person's check, never "not applicable")
REACHED_HEAD = ("A person checks this (Gordium doesn't decide it): the building has two or more groups as you stated "
                "them")
REACHED_WHY = (REACHED_HEAD + " ({stated}), and this rule reaches {groups} among them. Each portion of the building "
               "follows its own group's requirements (BCNYS Section 508, Mixed Use and Occupancy; for the means of "
               "egress, 1004.4, Multiple occupancies), and Gordium can't tell yet which rooms are which group")
# its card's headline (ui_data.person_check): the decision it is, never a judgment word from the rule's own quote
REACHED_HEADLINE = "Decide which group each room is, then check this rule for that part (BCNYS 508)"
# a per-group rule that fails under every stated group's own requirement (each_part._groups_reached): certain
FAILS_EVERY_GROUP = ("Does not comply under any of the groups you stated ({groups}): {each}. Each portion of the building "
                     "follows its own group's requirements (BCNYS Section 508), and a means of egress serving two or more "
                     "occupancies meets the more stringent requirements of all of them (1004.4)")


def _joined(words: list[str], last: str = "and") -> str:
    return words[0] if len(words) == 1 else ", ".join(words[:-1]) + f" {last} " + words[-1]


def groups_words(groups, last: str = "or") -> str:
    """Groups as the code names them: "Group H" where every one of a family is listed, else each ("Group A-1 or
    A-2", "Group A, B or E")."""
    listed = [g for g in dict.fromkeys(groups) if isinstance(g, str) and g != code_scope.MIXED]
    out, done = [], set()
    for g in listed:
        family = next((f for f, members in FAMILIES.items() if g in members), None)
        if family and all(m in listed for m in FAMILIES[family]):
            if family not in done:
                out.append(family)
                done.add(family)
        else:
            out.append(g)
    return ("Groups " if last == "and" and len(out) > 1 else "Group ") + _joined(out, last) if out else ""


def stated_groups(values: dict) -> list[str] | None:
    """The groups stated, in order, each once, where the building has two or more (occupancy_group "mixed"); else
    None."""
    given = values.get(GIVEN) if isinstance(values.get(GIVEN), dict) else {}
    groups = list(dict.fromkeys(g for g in given.get("occupancy_groups") or [] if isinstance(g, str)))
    return groups if values.get(GROUP) == code_scope.MIXED and len(groups) > 1 else None


def given_words(fact: str, value, notes=()) -> str | None:
    """A building fact as the architect stated it, in plain words with its mark ("the building has no sprinkler
    system (Gordium: Sprinkler system)", "the building's groups are A-2 and B, none of them Group H (Gordium:
    Occupancy groups)", "Care facility: No"), `notes` (what a group fact means for the rule) after the groups; None
    where it has no words. Never "name = value" nor a value as code says it ("None")."""
    if fact not in code_scope.MARK or value is None:
        return None
    kind, mark = code_scope.FACTS.get(fact), code_scope.MARK[fact]
    if kind == "groups" and isinstance(value, list) and value:
        groups = [str(g) for g in dict.fromkeys(value)]
        head = "the building's groups were" if fact == "previous_occupancy_groups" else "the building's groups are"
        if len(groups) == 1:
            head = "the building was Group" if fact == "previous_occupancy_groups" else "the building is Group"
        said = f"{head} {_joined(groups)}" + "".join(f", {n}" for n in notes)
        return f"{said} ({mark})"
    if fact in SYSTEM_SAID and kind in VALUE_WORDS and value in VALUE_WORDS[kind]:
        none, some = SYSTEM_SAID[fact]
        return f"{none if value == 'none' else some.format(word=VALUE_WORDS[kind][value])} ({mark})"
    word = None
    if kind in VALUE_WORDS:
        word = VALUE_WORDS[kind].get(value)
    elif isinstance(value, bool):
        word = {"None": "none"}.get(w := (code_scope.STATED_WORDS.get(fact) or {}).get(value), w) or \
            ("Yes" if value else "No")
    elif kind == "count" and type(value) is int:
        word = str(value)
    return f"{mark.removeprefix('Gordium: ')}: {word}" if word else None


def _listed_groups(when: str) -> list[str]:
    """The groups a formula compares the occupancy group with ('occupancy_group in ["A-1", "A-2", "mixed"]': A-1 and
    A-2), in its order."""
    try:
        return list(dict.fromkeys(v for m, v in formula.compared_strings(when) if m == GROUP and v != code_scope.MIXED))
    except FormulaError:
        return []


def _group_note(name: str, value, groups: list, when: str) -> str | None:
    """What a group fact worked out from the stated groups means for the rule ("none of them Group H", "not Group
    I-2"), or None."""
    many = len(groups) > 1
    if name == GROUP:
        listed = _listed_groups(when)
        if listed and not set(groups) & set(listed):
            return ("none of them " if many else "not ") + groups_words(listed)
        if not listed and value != code_scope.MIXED:          # a rule for a building of two or more groups alone
            return "one group, not two or more"
        return None
    if name in GROUP_FACTS:
        if value is False:
            return ("none of them " if many else "not ") + GROUP_FACTS[name]
        return f"{GROUP_FACTS[name]} among them" if many else None
    if name == "group_r_alone" and value is False:
        return "not all of them Group R" if many else "not Group R"
    return None


def _false(when: str, values: dict, kinds: dict) -> bool:
    try:
        return formula.evaluate(when, values, kinds) is False
    except (MissingMeasure, EvaluationError, FormulaError, ArithmeticError):
        return False


def words(when, values: dict, kinds: dict) -> str | None:
    """Why a rule set aside by `when` (its applies_when, worked out false on `values`) doesn't apply, in the
    architect's words (the module's note), or None where it can't be read."""
    if not isinstance(when, str):
        return None
    try:
        read = sorted(n for n in formula.names(when) if values.get(n) is not None)
    except FormulaError:
        return None
    needed = [n for n in read if not _false(when, {k: v for k, v in values.items() if k != n}, kinds)] or read
    given = values.get(GIVEN) if isinstance(values.get(GIVEN), dict) else {}
    said, notes, unsaid, special = {}, {}, [], {}
    for n in needed:
        fact = code_scope._stated_fact(n)
        raw = given.get(fact)
        try:          # the value is the statement's own (a No the model contradicts isn't read, nor one the model shows)
            own = raw is not None and (n not in code_scope.DERIVED or code_scope.DERIVED[n][1](raw) == values[n])
        except Exception:
            own = False
        if not own and (why := _13r_not_counted(n, values, given)):
            special.setdefault(fact, why)          # a stated 13R system 903.3.1.2 doesn't count: said why
            said.setdefault(fact, raw)
            continue
        if not own or given_words(fact, raw) is None:
            unsaid.append(n)
            continue
        said.setdefault(fact, raw)
        note = _group_note(n, values[n], list(dict.fromkeys(raw)), when) if fact == "occupancy_groups" else None
        if note and note not in notes.setdefault(fact, []):
            notes[fact].append(note)
    if not unsaid and said:
        order = sorted(said, key=lambda f: list(code_scope.MARK).index(f))
        return NOT_APPLICABLE_STATED.format(said="; ".join(special.get(f) or given_words(f, said[f], notes.get(f) or ())
                                                           for f in order))
    from design_checker.each_part import MEASURE_NAMES
    marks = list(dict.fromkeys(
        code_scope.MARK[code_scope._stated_fact(n)].removeprefix("Gordium: ") if code_scope._stated_fact(n) in code_scope.MARK
        else MEASURE_NAMES.get(n) or n.replace("_", " ") for n in needed))
    return NOT_APPLICABLE_NEUTRAL.format(marks=_joined(marks)) if marks else None


def groups_reached(when, values: dict, kinds: dict) -> list[str]:
    """In a building of two or more groups, the stated groups a rule set aside by `when` reaches: those for which
    `when` holds, or can't be worked out, with the occupancy group that one (the module's note). [] where the building
    has one group, where `when` doesn't read the occupancy group, or where it isn't worked out false on the building."""
    groups = stated_groups(values)
    if not groups or not isinstance(when, str):
        return []
    try:
        if GROUP not in formula.names(when):
            return []
    except FormulaError:
        return []
    if not _false(when, values, kinds):
        return []
    return [g for g in groups if not _false(when, {**values, GROUP: g}, kinds)]


def reached_why(values: dict, groups: list[str]) -> str:
    """A per-group rule's person's check in a building of two or more groups, naming the groups it reaches."""
    given = values.get(GIVEN) if isinstance(values.get(GIVEN), dict) else {}
    stated = given.get("occupancy_groups")
    stated = _joined([str(g) for g in dict.fromkeys(stated)]) if isinstance(stated, list) and stated else "two or more"
    return REACHED_WHY.format(stated=stated, groups=groups_words(groups, "and"))
