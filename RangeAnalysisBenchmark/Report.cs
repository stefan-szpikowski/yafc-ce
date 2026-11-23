using System;
using System.IO;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// Writes the benchmark report to the console and to a file.
/// </summary>
internal sealed class Report(string path) : IDisposable {
    private readonly StreamWriter file = new(path) { AutoFlush = true };

    public void Section(string title) {
        Line("");
        Line("## " + title);
    }

    public void Line(string text) {
        Console.WriteLine(text);
        file.WriteLine(text);
    }

    public void Dispose() => file.Dispose();
}
