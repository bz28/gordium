# documentation_steps

The checker behind Revit Documentation (`apps/revit_documentation`): steps 01 (confirm room uses), 02 (classify
occupancies), 03 (check mixed uses) and 04 (map fire protection) of Phase II, under the 2025 Building Code of New York State. Plain Python, no AI: the same model and the
same rules give the same answer (principle 3); anything not known is asked or left for review, never a pass
(principle 4); every finding cites its section and quotes the code (principle 5).

The add-in reads the model and sends it as one JSON line (`documentation_steps/read_format.md`); this answers with what
each room is, what is asked, and what passes. A click asks it what to write; the add-in only writes it.

    python -m documentation_steps serve          one JSON question a line in, one answer a line out
    python -m documentation_steps check <read>   prints the answer for a saved read

## Files

| Path | Contents |
|---|---|
| `documentation_steps/rules/uses.yaml` | The room uses the architect picks from, each with its decision table and Table 1004.5 row |
| `documentation_steps/rules/decisions.yaml` | How a use gets its group: rows with the section and the code's own words |
| `documentation_steps/rules/facts.yaml` | The questions a group can turn on, each with its section |
| `documentation_steps/rules/groups.yaml`, `steps.yaml` | Groups and their colours, the steps. Table 1004.5's factors are read from the Building Code rulebook (`regulations/.../records/occupant_load_factors.yaml`) |
| `documentation_steps/stage1.py` | Steps 01 and 02 |
| `documentation_steps/occupant_count.py`, `rules/occupants.yaml` | Step 05, Count occupants (1004): each room's occupant load by Table 1004.5, each floor's total, the occupant load schedule compared and written. Its docstring says what step 06 reads: `check(...)["occupants"]["rooms"]`, each room's `people` and `group` |
| `documentation_steps/room_use.py`, `group.py` | The suggested use from a room's name; the group from a use and its facts |
| `documentation_steps/fire_protection.py`, `rules/separations.yaml` | Step 04: the walls, floors and doors between rooms the code treats differently, what each must be rated (Table 508.4, 420, Table 509.1, Table 716.1(2)) and whether the rating typed in Revit meets it |
| `documentation_steps/connect_rooms.py`, `rules/connect_rooms.yaml` | Step 07, Connect rooms (1016.2, 1016.2.1): every room traced through the floor's doors to each exit; `different_exits` answers Step 06's "each way leads to a different exit" |
| `documentation_steps/actions.py` | What a click writes |
| `tests/` | The tests; `test_quotes.py` checks every quote letter for letter against the code's text, kept outside the repo (skipped without it: `$GORDIUM_DOCS_CODE_BOOK`); `test_step4_quotes.py` does the same for step 04, every table cell included, from the code's text in the code cache (`$GORDIUM_CODE_CACHE`) |

## Tests

    python -m pytest packages/documentation_steps
