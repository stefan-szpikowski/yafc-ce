using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Yafc.Model;
using Yafc.Parser;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// Temporary benchmark of the range analysis (RFC stages A and B) on the pages of a real project. Not intended for upstream.
/// Usage: RangeAnalysisBenchmark --data &lt;factorio data&gt; --mods &lt;mods folder&gt; --project &lt;file.yafc&gt; --out &lt;report.md&gt;
///   [--page &lt;name substring&gt;] [--milp-seconds 120] [--max-solves 20000] [--subset-size 10] [--subsets 3] [--random 500] [--seed 1]
///   [--threshold-per-hour 1] [--scaled-rows 0] [--only decomposition]
/// </summary>
public static class Program {
    public static async Task<int> Main(string[] args) {
        Dictionary<string, string> options = [];

        for (int i = 0; i + 1 < args.Length; i += 2) {
            options[args[i].TrimStart('-')] = args[i + 1];
        }

        if (!options.ContainsKey("data") || !options.ContainsKey("project") || !options.ContainsKey("out")) {
            Console.Error.WriteLine("Usage: RangeAnalysisBenchmark --data <factorio data> --mods <mods> --project <file.yafc> --out <report.md> [--page <name>]");
            return 2;
        }

        // YafcLib changes the current directory, so resolve the paths first.
        string data = Path.GetFullPath(options["data"]);
        string mods = options.TryGetValue("mods", out string? m) ? Path.GetFullPath(m) : "";
        string project = Path.GetFullPath(options["project"]);
        string output = Path.GetFullPath(options["out"]);
        BenchmarkSettings settings = new() {
            pageFilter = options.GetValueOrDefault("page"),
            milpTime = TimeSpan.FromSeconds(Number(options, "milp-seconds", 120)),
            maxSolves = (int)Number(options, "max-solves", 20000),
            subsetSize = (int)Number(options, "subset-size", 10),
            subsets = (int)Number(options, "subsets", 3),
            randomCorners = (int)Number(options, "random", 500),
            seed = (int)Number(options, "seed", 1),
            thresholdPerHour = Number(options, "threshold-per-hour", 1),
            scaleRows = Number(options, "scaled-rows", 0) != 0,
            only = options.GetValueOrDefault("only"),
            configurations = options.TryGetValue("configs", out string? configs)
                ? [.. configs.Split(',').Select(c => int.Parse(c, CultureInfo.InvariantCulture))] : null,
            simultaneous = options.TryGetValue("k", out string? limits)
                ? [.. limits.Split(',').Select(c => int.Parse(c, CultureInfo.InvariantCulture))] : null,
            simultaneousDetails = Number(options, "details", 0) != 0,
            alphas = options.TryGetValue("alpha", out string? alphas)
                ? [.. alphas.Split(',').Select(c => double.Parse(c, CultureInfo.InvariantCulture))] : null,
            chestRanges = Number(options, "ranges", 0) != 0,
            exactFirst = Number(options, "ranges", 0) >= 2,
            minimiseSurplus = Number(options, "ranges", 0) == 3,
            alwaysRequesting = options.GetValueOrDefault("always-requesting"),
            surplusPenalty = options.TryGetValue("surplus-penalty", out string? factor) ? double.Parse(factor, CultureInfo.InvariantCulture) : null,
            guaranteeFile = options.TryGetValue("guarantee-file", out string? file) ? Path.GetFullPath(file) : null,
        };

        StageA.threshold = settings.thresholdPerHour / 3600;
        YafcLib.RegisterDefaultAnalysis();
        using Report report = new(output);
        report.Line("# Range analysis benchmark");
        report.Line($"Date: {DateTime.Now:yyyy-MM-dd HH:mm}, project: {Path.GetFileName(project)}, data: {data}, mods: {mods}");
        report.Line($"Settings: {settings}");

        ErrorCollector errors = new();
        DateTime loadStart = DateTime.Now;
        Project loaded = FactorioDataSource.Parse(data, mods, project, false, false, new QuietProgress(), errors, "en", false, false);
        report.Line($"Loaded in {(DateTime.Now - loadStart).TotalSeconds:F1} s, errors: {errors.severity}.");

        foreach (var (error, severity) in errors.GetArrErrors()) {
            report.Line($"  load {severity}: {error}");
        }

        // Like MainScreen.SetProject (the model thread switcher stays the synchronous default).
        Project.current = loaded;
        DataUtils.SetupForProject(loaded);

        SolverChecks.Run(report);

        foreach (var page in loaded.pages) {
            if (page.content is not ProductionTable table) {
                continue;
            }

            if (settings.pageFilter != null && !page.name.Contains(settings.pageFilter, StringComparison.OrdinalIgnoreCase)) {
                continue;
            }

            report.Section($"Page \"{page.name}\"");
            string? solveError = await page.ExternalSolve();
            report.Line($"Normal Yafc solve: {solveError ?? "OK"}");
            SolverModel solverModel = table.BuildSolverModel();
            BenchModel model = BenchModel.Create(page, table, solverModel, settings.scaleRows);

            if (model.chests.Length == 0) {
                report.Line("No desired products that can be chests; skipped.");
                continue;
            }

            Analysis.Run(model, settings, report);
        }

        return 0;
    }

    private static double Number(Dictionary<string, string> options, string name, double defaultValue)
        => options.TryGetValue(name, out string? value) ? double.Parse(value, CultureInfo.InvariantCulture) : defaultValue;

    private sealed class QuietProgress : IProgress<(string, string)> {
        private string last = "";

        public void Report((string, string) value) {
            if (value.Item1 != last) {
                last = value.Item1;
                Console.Error.WriteLine("  " + value.Item1);
            }
        }
    }
}

internal sealed record BenchmarkSettings {
    public string? pageFilter { get; init; }
    public TimeSpan milpTime { get; init; }
    public int maxSolves { get; init; }
    public int subsetSize { get; init; }
    public int subsets { get; init; }
    public int randomCorners { get; init; }
    public int seed { get; init; }
    /// <summary>The deadlock threshold: the smallest unbalanced flow, per hour, that counts as a deadlock.</summary>
    public double thresholdPerHour { get; init; }
    public bool scaleRows { get; init; }
    /// <summary>If "decomposition", only report the sheet and its independent groups. "thresholds" runs round 5, "thresholds-b" only its Stage B, "round6" the review checks of <see cref="Round6"/>.</summary>
    public string? only { get; init; }
    /// <summary>Round 5: the indices of the threshold configurations to run (all if <see langword="null"/>).</summary>
    public int[]? configurations { get; init; }
    /// <summary>Round 7 (<c>--only simultaneous</c>): the limits k of chests requesting at the same time (all chests if <see langword="null"/>).</summary>
    public int[]? simultaneous { get; init; }
    /// <summary>Round 7: report the columns that make the worst case larger than the nominal sheet.</summary>
    public bool simultaneousDetails { get; init; }
    /// <summary>Round 8 (<c>--only guarantee</c>): the shares α, with the guarantee g = α·Max of every chest.</summary>
    public double[]? alphas { get; init; }
    /// <summary>Round 8: a file with "chest name, tab, guarantee" lines (made by <c>--only chests</c> on another sheet), as one more variant.</summary>
    public string? guaranteeFile { get; init; }
    /// <summary>Round 9 (<c>--ranges 1</c>): a requesting chest takes any amount from its state's amount up to Max.</summary>
    public bool chestRanges { get; init; }
    /// <summary>Round 9 (<c>--ranges 2</c>): the ranges are used only when the exact amounts are not balanced.</summary>
    public bool exactFirst { get; init; }
    /// <summary>Round 10 (<c>--ranges 3</c>): like 2, and the states that need the ranges get the smallest surplus.</summary>
    public bool minimiseSurplus { get; init; }
    /// <summary>Round 10 (<c>--always-requesting name</c>): the chests whose name starts with this never get full in the MILP.</summary>
    public string? alwaysRequesting { get; init; }
    /// <summary>Round 10 (<c>--ranges 2 --surplus-penalty f</c>): the states that need the ranges are solved with a penalty on the surplus.</summary>
    public double? surplusPenalty { get; init; }
}
