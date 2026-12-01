"""Export to Excel (Linear GOD-5): the tabs an architect submits, added to the check's report workbook.

`add_to(wb, ...)` puts in front of the report's own tabs (Check, Inputs, Output): the City's Board of Zoning Appeals
worksheet filled in from the check (worksheet.py), then the building codes' summary and one tab per chapter checked
(code_tabs.py). The workbook opens on the worksheet. Plain code over the check's own view: nothing is decided here."""

from __future__ import annotations

from excel_export import code_tabs, worksheet


def add_to(wb, view: dict, facts: dict, rule_ids, not_applicable=(), which_code: dict | None = None) -> list[str]:
    """Adds the worksheet and the code tabs at the front of `wb` and opens it on the worksheet; gives their names."""
    zoning = worksheet.worksheet(view, facts, rule_ids, not_applicable)
    worksheet.write(wb, zoning, index=0)
    codes = code_tabs.code_tabs(view, which_code)
    names = [worksheet.SHEET] + code_tabs.write(wb, codes, zoning["address"], zoning["draft"] or worksheet.DRAFT, 1)
    wb.active = 0
    for ws in wb.worksheets:
        ws.sheet_view.tabSelected = ws.title == worksheet.SHEET
    return names
