"""Export to Excel (Linear GOD-5): the tabs an architect submits, added to the check's report workbook.

`add_to(wb, ...)` puts in front of the report's own tabs (Check, Inputs, Output): the City's Board of Zoning Appeals
worksheet filled in from the check (worksheet.py), then the building codes' summary and one tab per chapter checked
(code_tabs.py). The workbook opens on the worksheet. Plain code over the check's own view: nothing is decided here."""

from __future__ import annotations

from excel_export import code_tabs, worksheet


class ExportError(Exception):
    """The export couldn't be made from this check (a line of a shape it doesn't know): the report isn't written,
    and the check's own answer stands (design_checker.check says it as the report's error)."""


# The City's zoning worksheet is written only where the check ran the place's zoning: a check whose zoning wasn't
# checked (a place with no zoning rulebook, Buffalo's; or zoning left out in Setup: design_checker/code_books.py) or
# with no zoning section gets none, and the Codes summary says why. The check's zoning lines stay on its Check tab.
NO_ZONING = ("Zoning: no worksheet. Gordium has no zoning rulebook for this place, so no City zoning form is filled "
             "in. Zoning is for you to review.")
NOT_CHECKED = "Zoning: no worksheet. {why}."
ZONING_NOT_CHECKED = "not_checked"     # the zoning section's state where the check didn't run zoning (present.NOT_CHECKED)


def zoning_left_out(view: dict, facts: dict) -> str | None:
    """Why the export writes no zoning worksheet, or None where it writes one."""
    sections = (view or {}).get("sections")
    if not isinstance(sections, list):
        return None
    zoning = next((s for s in sections if isinstance(s, dict) and s.get("key") == "zoning"), None)
    if zoning is None:
        return NO_ZONING                # the check's own sections, none of them zoning: a place with no zoning rules
    if zoning.get("state") == ZONING_NOT_CHECKED:     # its section's own words: why zoning wasn't checked
        return NOT_CHECKED.format(why=str(zoning.get("summary") or "Zoning wasn't checked").rstrip("."))
    return None


def add_to(wb, view: dict, facts: dict, rule_ids, not_applicable=(), which_code: dict | None = None) -> list[str]:
    """Adds the worksheet and the code tabs at the front of `wb` and opens it on the worksheet (on Codes summary where
    no worksheet is written: zoning_left_out); gives their names. Anything that goes wrong is an ExportError: a report
    is never written without its export, nor a check lost."""
    try:
        zoning = worksheet.worksheet(view, facts, rule_ids, not_applicable)
        left_out = zoning_left_out(view, facts)
        codes = code_tabs.code_tabs(view, which_code)
        draft = zoning["draft"] or worksheet.DRAFT
        if left_out:
            # the tab it opens on says the check's verdict line, as the worksheet would (review round 3 of PR C)
            names = code_tabs.write(wb, codes, zoning["address"], draft, 0,
                                    notes=[*([zoning["summary"]] if zoning["summary"] else []), left_out])
        else:
            worksheet.write(wb, zoning, index=0)
            names = [worksheet.SHEET] + code_tabs.write(wb, codes, zoning["address"], draft, 1)
    except Exception as e:
        raise ExportError(f"the Excel export couldn't be made: {type(e).__name__}: {e}") from e
    wb.active = 0
    for ws in wb.worksheets:
        ws.sheet_view.tabSelected = ws.title == names[0]
    return names
