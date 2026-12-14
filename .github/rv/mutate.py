# Throwaway revert proof for PR #478 (never merged): applies one named mutation (one or more edits).
import sys
R = "apps/revit_addin/src/Gordium.Revit.Reading/"
A = "apps/revit_addin/src/Gordium.Revit.Addin/"
M = {
 "verdict_open_minus_done": [(R+"CalmPane.cs", "        if (work.Open > 0)\n", "        if (work.Open - done > 0)\n")],
 "verdict_complies_on_ticks": [(R+"CalmPane.cs", "        if (work.Open > 0)\n", "        if (work.Open - done > 0)\n"),
     (R+"CalmPane.cs", "if (model.State != Gordium.Worker.Verdict.Complies || work.Complies == 0)", "if (model.State != Gordium.Worker.Verdict.Complies && done == 0 || work.Complies == 0)")],
 "dnc_line_minus_done": [(R+"CalmPane.cs", "Counted(work.Open > 0 ? CountLine(work, done) : CheckerFails)", "Counted(work.Open - done > 0 ? CountLine(work, done) : CheckerFails)")],
 "all_done_old_words": [(R+"CalmPane.cs", 'parts.Add($"{Rules(done)} to check by hand · {(done == 1 ? "done" : $"all {done} done")} by you");', 'parts.Add($"{Rules(done)} checked by hand: all done");')],
 "looked_at_beside_done": [(A+"ResultsList.cs", "var tickable = LookedAt.Tickable(p) && mark?.Done is null;", "var tickable = LookedAt.Tickable(p);")],
}
for p, o, n in M[sys.argv[1]]:
    t = open(p, encoding="utf-8", newline="").read().replace("\r\n", "\n")
    assert t.count(o) == 1, (sys.argv[1], o, t.count(o))
    open(p, "w", encoding="utf-8", newline="").write(t.replace(o, n))
print("mutated", sys.argv[1])
