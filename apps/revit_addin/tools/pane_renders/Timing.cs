using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using Gordium.Revit.Reading;
using Gordium.Worker;

namespace Gordium.Revit.PaneRenders;

using Gordium.Revit.Addin;

/// <summary>
/// How long showing an answer takes, from the checker's real answers (the pane's draw, 2026-12-14): the steps of
/// Revit's "show" (CheckProject.Answer's rows and words, then the pane's own Show, laid out and drawn), with the
/// answer's own names for the labels in place of Revit's, each the median of five runs after one to warm up, per
/// answer. What the show reads from Revit itself (each element's label, the project's marks) is in the check's log
/// line (show_answer_s, show_marks), measured in Revit.
/// <c>Gordium.Revit.PaneRenders &lt;out&gt; --timing</c>: a table on the console and in pane_timing.tsv.
/// </summary>
internal static class Timing
{
    internal static int Run(string output, string answers)
    {
        var table = new StringBuilder("answer\tresults\trows_ms\twords_ms\tpane_show_ms\tpane_drawn_ms\ttotal_ms\n");
        foreach (var name in new[] { "ithaca_106_house_check_answer.json", "children_odyssey_check_answer.json",
                                     "four_unit_apartment_check_answer.json", "twelve_unit_apartment_check_answer.json" })
        {
            var path = Path.Combine(answers, name);
            if (!File.Exists(path))
            {
                Console.WriteLine($"timing: {name} not there, left out");
                continue;
            }
            var answer = Program.Load(path);
            var labels = Program.Labels(answer);
            var runs = new List<double[]>();
            for (var n = 0; n < 6; n++)
            {
                var times = Once(answer, labels);
                if (n > 0)                                                    // the first warms up (the JIT is not the pane's)
                    runs.Add(times);
            }
            double Median(int i) => runs.Select(r => r[i]).Order().ElementAt(runs.Count / 2);
            var line = $"{Path.GetFileNameWithoutExtension(name)}\t{answer.Items.Count}\t{Median(0):F0}\t{Median(1):F0}\t{Median(2):F0}\t{Median(3):F0}\t{Median(4):F0}";
            table.AppendLine(line);
            Console.WriteLine("timing: " + line);
        }
        File.WriteAllText(Path.Combine(output, "pane_timing.tsv"), table.ToString(), new UTF8Encoding(false));
        Console.Write(table);
        return 0;
    }

    /// <summary>One show of <paramref name="answer"/>, as CheckProject.Answered shows it: its rows, its words (the pane's
    /// and the text file's, every row), then a new pane given it and drawn. Milliseconds of each, and in all.</summary>
    private static double[] Once(CheckResult answer, IReadOnlyDictionary<string, string> labels)
    {
        var clock = Stopwatch.StartNew();
        var model = ResultRows.Build(answer, "New Construction", [], null);
        var rows = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        string? Label(string uid) => labels.TryGetValue(uid, out var l) ? l : null;
        _ = ResultText.Format(answer, "New Construction", [], null, Label) with { Counts = model.CountsSaid };
        _ = (ResultText.Format(answer, "New Construction", [], null, Label, maxOtherRows: int.MaxValue) with { Counts = model.CountsSaid }).ToString();
        var words = clock.Elapsed.TotalMilliseconds;
        var view = new ResultsView(_ => { }, _ => { }, () => { }, () => { }, _ => { }, () => { }, PanelTheme.Light);
        var window = new Window
        {
            Content = view, Width = 340, Height = 900, WindowStyle = WindowStyle.None, ShowInTaskbar = false,
            Left = -20000, Top = -20000, ShowActivated = false, SizeToContent = SizeToContent.Manual,
        };
        window.Show();
        Program.Settle(view);
        clock.Restart();
        view.EndProgress();
        view.Show(new PanelContent("Timing", DateTime.Now, model, [], 0, labels, "", ""));
        var show = clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        Program.Settle(view);                                              // laid out and drawn, as Revit's pane draws it
        var drawn = clock.Elapsed.TotalMilliseconds;
        window.Close();
        return [rows, words, show, drawn, rows + words + show + drawn];
    }
}
