"""Whether a section of a law was brought in whole (contents._whole): by its own number, or part by part to its end,
never more than was read. The pane says "the rest of 1020" is not checked only where some of 1020 really was left out
(2026-12-02: Section 1020 of the Building Code, brought in as 1020.1 to 1020.7, was said partly left out)."""

from design_checker import contents


def _book(pieces, outside, pages, sections=("1019",)):
    """A book brought in by `sections`, with its sections file: pieces {id: [[page, first, last]]}, the parts left out
    [[page, first, last, id]] and the pages read."""
    return {"brought_in": {"sections": list(sections)},
            "pieces": {pid: {"id": pid, "lines": lines} for pid, lines in pieces.items()},
            "sections_header": {"outside": outside, "line_counts": {str(p): 60 for p in pages}}}


# Section 1020 as the Building Code prints it on pp.343-345: its heading left out, every part brought in, 1021 after
WHOLE = dict(
    pieces={"1020.1": [[343, 38, 39]], "1020.2": [[343, 40, 53]], "Table 1020.2": [[344, 3, 18]],
            "1020.2.1": [[344, 19, 20]], "1020.7": [[344, 21, 30], [345, 3, 23]], "1021": [[345, 24, 24]]},
    outside=[[343, 37, 37, "1020"]],
    pages=(343, 344, 345),
)


def test_a_section_brought_in_part_by_part_to_its_end_is_whole():
    assert contents._whole(_book(**WHOLE), "1020") is True


def test_a_section_brought_in_by_its_own_number_is_whole_and_a_book_read_whole_is_too():
    assert contents._whole(_book({}, [], (), sections=("1020",)), "1020") is True
    assert contents._whole({"brought_in": {}, "pieces": {}}, "1020") is True


def test_a_part_left_out_makes_it_partly_brought_in():
    book = _book(**{**WHOLE, "outside": WHOLE["outside"] + [[344, 31, 34, "1020.3"]]})
    assert contents._whole(book, "1020") is False


def test_a_table_of_it_left_out_makes_it_partly_brought_in():
    book = _book(**{**WHOLE, "outside": WHOLE["outside"] + [[346, 3, 20, "Table 1020.3"]]})
    assert contents._whole(book, "1020") is False


def test_a_page_not_read_inside_it_makes_it_partly_brought_in():
    assert contents._whole(_book(**{**WHOLE, "pages": (343, 345)}), "1020") is False


def test_its_start_or_its_end_not_read_makes_it_partly_brought_in():
    # no heading read: it may start on a page before
    assert contents._whole(_book(**{**WHOLE, "outside": []}), "1020") is False
    # nothing read after its last part: it may run on
    pieces = {k: v for k, v in WHOLE["pieces"].items() if k != "1021"}
    assert contents._whole(_book(**{**WHOLE, "pieces": pieces}), "1020") is False


def test_more_than_a_heading_left_out_under_its_number_makes_it_partly_brought_in():
    assert contents._whole(_book(**{**WHOLE, "outside": [[343, 35, 37, "1020"]]}), "1020") is False


def test_a_book_without_the_lists_of_what_was_read_is_never_said_whole():
    book = _book(**WHOLE)
    book["sections_header"] = {}
    assert contents._whole(book, "1020") is False


def _old_whole(book, section):
    """contents._whole as it was before the runs were sorted once per listing (origin/main 501e8d6b6), copied so the
    pin below sets the new way against the old, not against itself."""
    listed = book["brought_in"].get("sections") if isinstance(book["brought_in"], dict) else None
    if not listed:
        return True
    return section in {str(s) for s in listed} or _old_read_to_its_end(book, section)


def _old_read_to_its_end(book, section):
    header = book.get("sections_header") or {}
    outside, counts = header.get("outside"), header.get("line_counts")
    if not isinstance(outside, list) or not isinstance(counts, dict):
        return False
    units = []
    for pid, piece in book["pieces"].items():
        units += [(int(page), int(a), int(b), str(pid), True) for page, a, b in piece.get("lines") or []]
    units += [(int(page), int(a), int(b), str(uid), False) for page, a, b, uid in outside]
    units.sort()
    mine = [i for i, u in enumerate(units) if contents.section_of_piece(u[3]) == section]
    if not mine or units[mine[0]][3] != section:
        return False
    if any(not units[i][4] and units[i][3] != section for i in mine):
        return False
    if sum(b - a + 1 for _, a, b, uid, kept in units if uid == section and not kept) > contents.HEADING_LINES:
        return False
    after = mine[-1] + 1
    if after >= len(units):
        return False
    return all(str(p) in counts for p in range(units[mine[0]][0], units[after][0] + 1))


def test_the_runs_sorted_once_per_listing_answer_every_section_as_sorting_them_afresh():
    """listing() sorts a book's line runs once for all its sections (_book_units, handed to _whole), where each section
    sorted them again: on every book of every law Ithaca inherits and its own, each section is as whole as worked out
    afresh, and the listing says so. The book read whole by parts (1020 of the Building Code) is among them."""
    from design_checker import egress
    from rule_format.rulebook import REPO
    laws = egress.laws("regulations/jurisdictions/new_york/ithaca_city")
    every = contents.books(laws["laws"], REPO / "regulations/jurisdictions/new_york/ithaca_city", None)
    listed = contents.listing(every, [])
    whole_seen = 0
    for entry, book in zip(listed, [b for found in every.values() for b in found]):
        runs = contents._once(lambda book=book: contents._book_units(book))
        for chapter in entry["chapters"]:
            for section in chapter["sections"]:
                if not section["pieces"]:
                    continue
                fresh = _old_whole(book, section["number"])
                assert (contents._whole(book, section["number"], runs) == contents._whole(book, section["number"])
                        == fresh == section["whole"]), section["number"]
                by_number = book["brought_in"].get("sections") if isinstance(book["brought_in"], dict) else None
                whole_seen += bool(by_number) and fresh is True and section["number"] not in {str(s) for s in by_number}
    assert whole_seen                                   # a section brought in part by part to its end, read whole


def test_once_works_its_answer_out_once():
    calls = []
    get = contents._once(lambda: calls.append(1) or [1, 2])
    assert get() is get() and calls == [1]
