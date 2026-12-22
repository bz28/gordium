"""python -m documentation_steps serve: one JSON question a line in, one JSON answer a line out (apps/revit_documentation/src/Checker.cs).
{"read": ...} is checked; {"read": ..., "action": ...} says what a click writes. python -m documentation_steps check <read.json> prints."""
import json
import sys

from . import actions, stage1


def answer(question: dict) -> dict:
    if "action" in question:
        return actions.writes(question["read"], question["action"])
    return stage1.check(question["read"])


def serve():
    import os
    from pathlib import Path
    from . import exit_measure
    exit_measure.BACKGROUND = True                 # step 06's rooms are measured in one child process: an answer never waits on one
    home = os.environ.get("LOCALAPPDATA")
    exit_measure.CACHE_DIR = Path(home) / "GordiumDocs" / "measured" if home else None
    exit_measure.tidy()                            # what hasn't been used for a month is cleared
    for line in sys.stdin:
        try:
            out = answer(json.loads(line))
        except Exception as x:                     # said to the pane as an error, never as an answer
            out = {"error": str(x) or type(x).__name__}
        print(json.dumps(out, ensure_ascii=False), flush=True)


if __name__ == "__main__":
    from rule_format.rulebook import utf8_console
    utf8_console()
    sys.stdin.reconfigure(encoding="utf-8")         # the add-in sends UTF-8 (Checker.cs)
    if sys.argv[1:2] == ["serve"]:
        serve()
    elif sys.argv[1:2] == ["check"] and len(sys.argv) == 3:
        with open(sys.argv[2], encoding="utf-8") as f:
            print(json.dumps(stage1.check(json.load(f)), ensure_ascii=False, indent=1))
    else:
        sys.exit(__doc__)
