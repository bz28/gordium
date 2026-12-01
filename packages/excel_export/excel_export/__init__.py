"""Export to Excel (Linear GOD-5): the tabs an architect submits, added to the check's report workbook.

`add_to(wb, ...)` puts in front of the report's own tabs (Check, Inputs, Output): the City's Board of Zoning Appeals
worksheet filled in from the check (worksheet.py), then the building codes' summary and one tab per chapter checked
(code_tabs.py). The workbook opens on the worksheet. Plain code over the check's own view: nothing is decided here."""

from __future__ import annotations

from excel_export import code_tabs, worksheet


class ExportError(Exception):
    """The export couldn't be made from this check (a line of a shape it doesn't know): the report isn't written,
    and the check's own answer stands (design_checker.check says it as the report's error)."""


def add_to(wb, view: dict, facts: dict, rule_ids, not_applicable=(), which_code: dict | None = None) -> list[str]:
    """Adds the worksheet and the code tabs at the front of `wb` and opens it on the worksheet; gives their names.
    Anything that goes wrong is an ExportError: a report is never written without its export, nor a check lost."""
    try:
        zoning = worksheet.worksheet(view, facts, rule_ids, not_applicable)
        worksheet.write(wb, zoning, index=0)
        codes = code_tabs.code_tabs(view, which_code)
        names = [worksheet.SHEET] + code_tabs.write(wb, codes, zoning["address"], zoning["draft"] or worksheet.DRAFT, 1)
    except Exception as e:
        raise ExportError(f"the Excel export couldn't be made: {type(e).__name__}: {e}") from e
    wb.active = 0
    for ws in wb.worksheets:
        ws.sheet_view.tabSelected = ws.title == worksheet.SHEET
    return names
