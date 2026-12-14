# Throwaway revert proof for PR #478 (never merged): applies one named mutation to the add-in's source.
import sys
R = "apps/revit_addin/src/Gordium.Revit.Reading/"
A = "apps/revit_addin/src/Gordium.Revit.Addin/"
M = {
 "tick_makes_pass": (R+"PaneTree.cs", "m with { Done = checks?.Has(r) == true }", "m with { Done = checks?.Has(r) == true, Status = checks?.Has(r) == true ? RowStatus.Pass : m.Status }"),
 "buttons_no_done": (R+"PaneTree.cs", "Done = done?.Count(work.ByHand.Contains) ?? 0,", "Done = 0,"),
 "verdict_ignores_unticked": (R+"CalmPane.cs", "        if (work.Open - done > 0)", "        if (work.Open - work.ByHand.Count > 0)"),
 "settles_always": (R+"HandChecks.cs", "var done = DoneRules(views.Work, checks);", "var done = DoneRules(views.Work, checks); if (source is not null) return true;"),
 "settles_use_detail": (R+"HandChecks.cs", "&& d.ValueKind is not (JsonValueKind.False or JsonValueKind.Null))\n                return false;", "&& d.ValueKind is not (JsonValueKind.False or JsonValueKind.Null))\n                { }"),
 "settles_unknown_word": (R+"HandChecks.cs", "if (!Gordium.Worker.Verdicts.IsKnown(item.StatusWord))\n                return false;", "if (!Gordium.Worker.Verdicts.IsKnown(item.StatusWord))\n                { }"),
 "settles_empty_law": (R+"HandChecks.cs", "if (counted.Count == 0 || counted.Values.Any(n => n == 0))", "if (counted.Count == 0)"),
 "settles_unlisted_law": (R+"HandChecks.cs", "if (counted.Keys.Any(k => !listed.Contains(k)))", "if (listed.Count < 0)"),
 "settles_zoning_no_law_key": (R+"HandChecks.cs", "item.Group != \"law\" ? \"zoning\"", "item.Group == \"__none\" ? \"zoning\""),
 "key_without_place": (R+"HandChecks.cs", "        Add(row.Id);\n        Add(row.Name);\n", ""),
 "key_without_figures": (R+"HandChecks.cs", "        Add(row.Figures);\n", ""),
 "offered_not_notchecked": (R+"HandChecks.cs", "RowStatus.ByHand or RowStatus.NotChecked, Why: null", "RowStatus.ByHand, Why: null"),
 "dnc_line_all_done": (R+"CalmPane.cs", "Counted(work.Open - done > 0 ? CountLine(work, done) : CheckerFails)", "Counted(CountLine(work, done))"),
 "double_click_button_only": (A+"ResultsView.cs", "if (Within<C.Primitives.ButtonBase>(e.OriginalSource) is not null || Within<C.ListBoxItem>", "if (Within<C.Button>(e.OriginalSource) is not null || Within<C.ListBoxItem>"),
 "save_whole_set": (A+"HandChecksMark.cs", "var words = Read(doc).WithKey(key, done).Words();", "var words = HandChecks.None.WithKey(key, done).Words();"),
 "key_without_elements": (R+"HandChecks.cs", "        Add(\"elements\");\n        foreach (var e in row.Elements.OrderBy(e => e, StringComparer.Ordinal))\n            Add(e);\n", ""),
 "save_failure_kept": (A+"ResultsPane.cs", "        if (why is not null)\n        {\n            refused(Kept(doc, key));\n", "        if (why is not null)\n        {\n"),
 "tab_onto_disabled": (A+"ResultsView.cs", "&& c.Focusable && c.IsEnabled)];", "&& c.Focusable)];"),
 "undone_keeps_tick": (R+"HandChecks.cs", "return Has(row) == done ? With(row, !done) : this;", "return this;"),
 "restore_skipped_when_content_moved": (A+"ResultsView.cs", "if (_content is not { } now || now.When != shown.When || now.Project != shown.Project || now.Key != shown.Key)", "if (_content is not { } now || !ReferenceEquals(now, shown))"),
 "refused_ignores_project": (R+"HandChecks.cs", "return Has(row) == k ? this : With(row, k);", "return Undone(row, done);"),
 "no_latest_click_guard": (A+"ResultsView.cs", "if (_tickClicks.GetValueOrDefault(key) != click)", "if (click < 0)"),
}
p, o, n = M[sys.argv[1]]
t = open(p, encoding="utf-8", newline="").read().replace("\r\n", "\n")
assert t.count(o) == 1, (sys.argv[1], t.count(o))
open(p, "w", encoding="utf-8", newline="").write(t.replace(o, n))
print("mutated", sys.argv[1])
