"""Which of a rule's quotes is its own: the one in the section its title names ("Ramp slope (BCNYS 1012.2)": the
1012.2 quote, never 1012.1's scope sentence quoted beside it). A state law's rule lists that quote first, so every
place that cites a rule by its first quote (the results pane's section and "Open the law", the "By code" view, the
check sets, the spreadsheet export) names the rule's own section (the 2026-12-21 correctness audit: 19 results showed
a parent or neighbouring section). Plain code, words only: nothing here reads or changes a result.

    title_section("Ramp slope (BCNYS 1012.2)")            -> "1012.2"
    own_index("Ramp slope (BCNYS 1012.2)", ["1012.1", "1012.2"])   -> 1
"""

import re

# a section number as a code book prints it: 1012.2, R318.7.5.1, BF103.2, Table 1006.3.4(2), Table 601 (a table's
# number may have no dot); never a bare count ("501-1,000 occupants")
_TOKEN = re.compile(r"(?<![\w.,/-])(?:Table\s+[A-Z]{0,2}\d+(?:\.\d+)*(?:\(\d+\))?|[A-Z]{0,2}\d+(?:\.\d+)+(?:\(\d+\))?)"
                    r"(?![\w])")
# a cited law's section is named with its book's short name first ("BCNYS 1020.5", egress._sections)
_BOOK = re.compile(r"^[A-Z]{2,}\s+(?=(?:Table\s+)?[A-Z]{0,2}\d)")


def title_section(title) -> str | None:
    """The section a rule's title names: the first in its closing parenthesis ("(BCNYS Table 1020.3)"), else the first
    in the title ("Table 1017.2 note a: ... (BCNYS)"); None where it names none."""
    if not isinstance(title, str):
        return None
    tail = title[title.rfind(" (") + 2:] if " (" in title else ""
    found = _TOKEN.findall(tail) or _TOKEN.findall(title)
    return " ".join(found[0].split()) if found else None


def bare(section) -> str:
    """A section as compared: its book's short name left off ("BCNYS 1020.5" -> "1020.5"), spaces as one."""
    return _BOOK.sub("", " ".join(str(section or "").split()))


def holding(section: str) -> str | None:
    """The section a table is printed in: Table 1006.3.4(2) is 1006.3.4's (its text introduces the table), Table 504.3
    504.3's; None for a section that is no table."""
    m = re.fullmatch(r"Table\s+(.+?)(?:\(\d+\))?", section)
    return m[1] if m else None


def own_index(title, sections: list) -> int | None:
    """The index of the first quote whose section (`sections`, one per quote, "" where not known) is the one the
    title names, or, for a table, the section the table is printed in (its text says what the table's rows are for);
    None where the title names none or no quote is in it (then nothing is said of the order)."""
    want = title_section(title)
    if want is None:
        return None
    mine = {want, holding(want)} - {None}
    return next((k for k, s in enumerate(sections) if bare(s) in mine), None)
