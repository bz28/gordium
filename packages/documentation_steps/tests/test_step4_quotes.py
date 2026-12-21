"""Step 04's numbers and words are the code's own: every quote, every row of Table 509.1, every door of Table 716.1(2)
this step uses, Table 601's floors and every cell of Table 508.4 are read back from the 2025 BCNYS's text."""
import json
import re
from collections import Counter

import pytest
from documentation_steps import fire_protection as fp, mixed_use, tables
from rule_format.rulebook import code_cache

# The code's text is copyrighted and kept outside the repo, in the code cache (rule_format.rulebook.code_cache): the
# 2025 Building Code of New York State as lines of text by PDF page. Without it these tests are skipped.
FOUND = sorted(code_cache().glob("*/gov.ny.building.2025.text_*.jsonl")) if code_cache().exists() else []
if not FOUND:
    pytest.skip(f"the code's text isn't here ({code_cache()})", allow_module_level=True)

ROWS = [r for r in map(json.loads, FOUND[0].read_text(encoding="utf-8").splitlines()) if "page" in r]
PAGES = {}
for r in ROWS:
    PAGES.setdefault(r["page"], []).append(r["text"] or "")
T = tables._read("separations")
FURNITURE = re.compile(r"^(\d{9}|[A-Z ,\-]+|2025 BUILDING CODE OF NEW YORK STATE.*|\d+ 2025 BUILDING CODE.*|.*2025 BUILDING CODE OF NEW YORK STATE \d+)$")


def plain(s):
    return re.sub(r"[^a-z0-9.]+", "", s.lower().replace("’", "").replace("'", ""))


BODY = [(p, line) for p in sorted(PAGES) for line in PAGES[p] if not FURNITURE.match(line.strip())]
TEXT = " ".join(line for _, line in BODY)


def bodies(section):
    """Each place the section is headed, to the next section's heading that isn't inside it."""
    for start in re.finditer(rf"(?<![\d.]){re.escape(section)} [A-Z][a-z]", TEXT):
        end = len(TEXT)
        for m in re.finditer(r"(?<![\d.])(\d{3,4}(?:\.\d+)+) [A-Z][a-z]", TEXT[start.end():start.end() + 20000]):
            if not m.group(1).startswith(section + "."):
                end = start.end() + m.start()
                break
        yield TEXT[start.start():end]


def page_of(title):
    return next(p for p in sorted(PAGES) if any(line.startswith(title) for line in PAGES[p]))


P508, P509, P601, P716 = page_of("TABLE 508.4—"), page_of("[NY] TABLE 509.1—"), page_of("TABLE 601—"), page_of("TABLE 716.1(2)—")


@pytest.mark.parametrize("key", list(T["quotes"]))
def test_quoted_word_for_word_under_its_own_heading(key):
    quote, words = T["quotes"][key], key.split()
    if words[0] == "Table":
        at = page_of(f"TABLE {words[1]}—")
        assert any(plain(quote) in plain(" ".join(PAGES[p])) for p in (at, at + 1)), key
        if len(words) > 2 and len(words[2]) == 1 and words[2].islower():                # a lettered note: under its own letter
            assert any(plain(f"{words[2]}. {quote}") in plain(" ".join(PAGES[p])) for p in (at, at + 1)), key
    else:
        assert any(plain(quote) in plain(b) for b in bodies(words[0])), key


def test_every_quote_is_used_or_shown():
    """No quote sits unused, and the checker cites none that isn't here."""
    source = (tables.RULES.parent / "fire_protection.py").read_text(encoding="utf-8")
    for key in T["quotes"]:
        assert f'"{key}"' in source or key.startswith("Table 508.4 ") and 'f"Table 508.4 {column}"' in source or key in ("509.2", "509.3", "707.5", "708.1", "Table 508.4 b", "Table 508.4 d", "Table 508.4 f"), key
    for cited in re.findall(r'"((?:\d{3}\.[\d.]+|Table 508\.4)(?: [A-Za-z0-9 ]+)?)"', source):
        assert cited in T["quotes"] or cited == "Table 508.4", cited


def test_table_509_1_is_the_codes_every_word():
    """The table's two columns come out of the page woven together, line by line: every word on it is one of ours and
    every word of ours is on it, row for row."""
    lines = PAGES[P509]
    top = next(i for i, l in enumerate(lines) if l.startswith("ROOM OR AREA"))
    end = next(i for i, l in enumerate(lines) if l.startswith("For SI:"))
    table = lines[top + 1:end]
    for i, line in enumerate(table):                       # a word broken at a line's end is joined to the room's next line
        if line.endswith("-") and not line.endswith(" -"):
            head, tail = line[:-1].rsplit(" ", 1)[-1], None
            for later in (i + 1, i + 2):
                first = table[later].split(" ", 1)
                if any(head + first[0] in r["room"].split() for r in T["incidental_509_1"]):
                    table[i], table[later], tail = line[:-len(head) - 1] + head + first[0], first[1] if len(first) > 1 else "", later
                    break
            assert tail is not None, line
    theirs = Counter(" ".join(table).split())
    ours = Counter(w for r in T["incidental_509_1"] for w in f"{r['room']} {r['protection']}".split())
    assert theirs == ours, (theirs - ours, ours - theirs)
    assert len(T["incidental_509_1"]) == 18
    for r in T["incidental_509_1"]:                        # a row whose words sit on one line is on it whole, in order
        whole = f"{r['room']} {r['protection']}"
        if len(whole) < 110 and r["id"] not in ("hydrogen", "electrical"):
            assert whole in table or len(r["room"].split()) > 9, r["id"]
    assert "Refrigerant machinery room 1 hour or provide automatic sprinkler system" in table
    assert "In Group I-2, laundry rooms over 100 square feet 1 hour and provide automatic sprinkler system" in table
    assert "Incinerator rooms 2 hours and provide automatic sprinkler system" in table


def test_each_row_of_table_509_1_keeps_its_own_protection():
    """Rows that share words can't be told apart by counting words: the order of the page's lines pins each to its own."""
    seen = [l for l in PAGES[P509] if re.fullmatch(r"(.* )?\d hours?( (or|and) provide automatic sprinkler system|; or 1 hour and provide automatic sprinkler system)?", l)]
    said = [next(w for w in (" and provide", " or provide", "") if w in l) for l in seen]
    ours = [r["protection"] for r in T["incidental_509_1"] if r["id"] not in ("hydrogen", "electrical")]
    assert said == [next(w for w in (" and provide", " or provide", "") if w in p) for p in ours]
    assert [int(re.search(r"(\d) hours?(?!.*\d hour)", l if "; or" not in l else l.split(";")[0])[1]) for l in seen] == [int(p[0]) for p in ours]


def test_the_only_and_never_of_each_row_are_in_its_words():
    for r in T["incidental_509_1"]:
        for g in r.get("only") or []:
            assert f"Group {g}" in r["room"], r["id"]
        for g in r.get("never") or []:
            assert f"Group {g}" in r["room"] or g == "I-2" and "other than ambulatory care facilities and Group I-2" in r["room"], r["id"]
        assert ("In Group" in r["room"] or r["room"].startswith("Group I-3")) == bool(r.get("only")), r["id"]


def _value(tokens, below):
    """One number of Table 716.1(2) as the text prints it: "3", "3d", "0.5", "1[fn1]/" over "[fn2]" (1 1/2),
    "[fn3]/" over "[fn4]" (3/4), "[fn1]/ 3" (1/3)."""
    t = tokens.pop(0)
    if m := re.fullmatch(r"(\d+(?:\.\d+)?)[a-z]?", t):
        return float(m[1])
    m = re.fullmatch(r"(\d*)\[fn(\d)\]/", t)
    assert m, t
    if tokens and re.fullmatch(r"\d", tokens[0]):
        bottom = int(tokens.pop(0))
    else:
        bottom = int(re.fullmatch(r"\[fn(\d)\]", below.pop(0))[1])
    return int(m[1] or 0) + int(m[2]) / bottom


def test_table_716_1_2s_doors_are_read_from_its_own_rows():
    lines = PAGES[P716] + PAGES[P716 + 1]
    seen = 0
    for kind, rows in T["doors_716_1_2"].items():
        for row in rows:
            at = [i for i, l in enumerate(lines) if l == row["quote"] and lines[i + 1] == row.get("then", lines[i + 1])]
            assert len(at) == 1, row
            below = []
            if "then" in row:
                below = [t for t in row["then"].split() if re.fullmatch(r"\[fn\d\]", t)]
            tokens = row["quote"].split()
            while not re.match(r"\d|\[fn\d\]/", tokens[0]) or tokens[0] == "fire-":
                tokens.pop(0)
            wall = _value(tokens, below)
            assert wall == row["wall"], row
            assert round(_value(tokens, below) * 60) == row["door"], row
            seen += 1
    assert seen == 9
    joined = " ".join(lines)
    for heading in ("Other fire", "Corridor walls", "partitions", "than 1 hour"):
        assert heading in joined
    # the rows are in the table's order: barriers over 1 hour, other 1-hour barriers, corridor walls, other partitions
    every = [next(i for i, l in enumerate(lines) if l == r["quote"] and lines[i + 1] == r.get("then", lines[i + 1]))
             for k in ("fire_barrier", "corridor_partition", "other_partition") for r in T["doors_716_1_2"][k]]
    assert every == sorted(every)


def test_table_601s_floors():
    lines = PAGES[P601]
    i = next(i for i, l in enumerate(lines) if l.startswith("Floor construction and associated"))
    assert lines[i + 1] == f"secondary structural members (see {T['floor_601']}"
    head = next(l for l in lines if l.startswith("A B A B A B"))
    assert len(head.split()) == len(T["floor_601"].split()) == len(mixed_use._t()["types"]) == 12 and head.split()[9] == "HT"


def test_the_units_numbers_are_in_the_quotes():
    q = T["quotes"]
    assert "Groups " + ", ".join(T["unit_groups"][:-1]) + " and " + T["unit_groups"][-1] in q["420.1"]
    assert T["unit_hours"] == 1 and "not less than 1 hour" in q["708.3"] and "not less than 1-hour" in q["711.2.4.3"]
    types = ", ".join(T["unit_half_hour_types"][:-1]) + " and " + T["unit_half_hour_types"][-1]
    assert T["unit_hours_sprinklered"] == 0.5
    for key in ("708.3 exception 2", "711.2.4.3 exception"):
        assert f"Types {types} construction" in q[key] and "Section 903.3.1.1" in q[key] and ("1/2 hour" in q[key] or "1/2-hour" in q[key])
    assert "903.3.1.1" in q["Table 508.4 S"] and q["Table 508.4 c"] == "See Sections 406.3.2 and 406.6.4."


def test_every_cell_of_table_508_4_is_the_codes():
    """All 200 cells, from the page: both halves of the table, against the half heights_areas.yaml keeps."""
    lines = PAGES[P508]
    top = next(i for i, l in enumerate(lines) if l.startswith("S NS S NS"))
    order = mixed_use._t()["separation_508_4"]["order"]
    cells = {}
    for name, line in zip(order, lines[top + 1:top + 11]):
        got = line.split()[-20:]
        assert len(got) == 20 and re.sub(r"\[fn.\]|(?<=\d)[a-e]\b", "", " ".join(line.split()[:-20])).replace("M,S-1", "M, S-1").replace(" ,", ",").startswith(name[:3]), line
        cells[name] = [re.fullmatch(r"(N|NP|\d)[a-f]?", c)[1] for c in got]
    marked = {(name, n) for name, line in zip(order, lines[top + 1:top + 11]) for n, c in enumerate(line.split()[-20:]) if re.fullmatch(r"\d[a-f]", c)}
    assert {(name, order[n // 2]) for name, n in marked if lines[top + 1 + order.index(name)].split()[-20:][n].endswith("c")} == {("R", "F-2, S-2, U"), ("F-2, S-2, U", "R")}
    groups = [g for g in tables.groups() if g != "none"]
    for a in groups:
        for b in groups:
            row, col = mixed_use._sep_row(a), mixed_use._sep_row(b)
            for n, sprinklered in ((0, True), (1, False)):
                cell = cells[row][2 * order.index(col) + n]
                want = None if cell == "NP" else 0 if cell == "N" else int(cell)
                if a != b or cell != "1":           # one classification beside itself: note d, no separation
                    assert mixed_use.separation(a, b, sprinklered) == want, (a, b, sprinklered)
    assert set(T["note_c_508_4"]) == {"S-2", "U"}
