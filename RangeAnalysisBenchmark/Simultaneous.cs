using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Google.OrTools.LinearSolver;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// Round 7: sizing for at most k chests requesting at the same time. Stage B searches only the corners with at most k chests at Max; the
/// nominal state is "every chest at Min + k/N of its range". The capacity LP checks the promise of the convex hull argument: with the found
/// maxima as capacities, every set S of requesting chests can be served at a uniform rate λ ≥ k/|S| of its range.
/// </summary>
internal static class Simultaneous {
    public static void Run(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### Round 7: at most k chests requesting at the same time");

        // The defaults of the program: items 1/h, fluids 100/h, energy 1 MJ/h, as relative weights (round 5).
        double[] weights = [.. model.rowTypes.Select(t => t switch {
            LinkType.Fluid => 1d / 100,
            _ => 1d,
        })];
        BenchModel weighted = model.Restrict(model.pageName, [.. Enumerable.Range(0, model.columnCount)], new HashSet<int>(Enumerable.Range(0, model.rowCount)),
            rowWeights: weights);
        StageA.threshold = 1d / 3600;
        double nominalBuildings = Buildings(weighted, weighted.nominalRecipesPerSecond);
        report.Line($"Chests: {weighted.chests.Length}; nominal buildings of the sheet (all at Max): {nominalBuildings:F1}. Threshold 1/h, fluids 100/h.");
        report.Line("Columns: states evaluated by the search; Σ of the worst-case buildings; Σ buildings of the state \"every chest at k/N of its range\"; "
            + "columns where that state needs more than the worst case; columns where 500 random states with k requesting chests beat the search; "
            + "λ: the largest uniform share of the range for all chests together with the worst cases as capacities (the promise is k/N); "
            + "the smallest λ·|S|/k over 20 random sets S of 2k requesting chests (the promise is ≥ 1).");
        RunSheet(weighted, settings, report);

        if (Round6.MakeDeadlockFree(weighted, settings, report) is BenchModel variant) {
            report.Line($"#### {variant.pageName}");
            RunSheet(variant, settings, report);
        }

        StageA.threshold = settings.thresholdPerHour / 3600;
    }

    private static void RunSheet(BenchModel weighted, BenchmarkSettings settings, Report report) {
        int chests = weighted.chests.Length;
        int[] all = [.. Enumerable.Range(0, chests)];
        report.Line("");
        report.Line("| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |");
        report.Line("|---|---|---|---|---|---|---|---|---|");

        foreach (int k in settings.simultaneous ?? [chests]) {
            int limit = Math.Min(k, chests);
            Glop.extraParameters = "use_dual_simplex:true";
            using StageB search = new(weighted, all, new bool[chests], CheckMode.Residual) { maxRequesting = limit };
            Stopwatch time = Stopwatch.StartNew();
            search.RunSimpleStates(2);
            search.RunJacobianSearch(settings.maxSolves);
            time.Stop();

            // The nominal state of the proposal: every chest at Min + k/N of its range.
            double share = (double)limit / chests;
            double[] scaled = [.. weighted.chests.Select(c => c.min + (share * (c.max - c.min)))];
            double[]? nominal = search.SolveAmounts(scaled);

            // Independent check of the search: random corners with exactly k requesting chests.
            using StageB random = new(weighted, all, new bool[chests], CheckMode.Residual) { maxRequesting = limit };
            random.RunRandomRequesting(settings.randomCorners, limit, new Random(settings.seed));
            Glop.extraParameters = "";
            int beaten = Enumerable.Range(0, weighted.columnCount).Count(m => random.max[m] > Cap(search.max[m]));

            double worstBuildings = Buildings(weighted, search.max);
            string nominalText = nominal == null ? "failed" : $"{Buildings(weighted, nominal):F1}";
            int[] above = nominal == null ? [] : [.. Enumerable.Range(0, weighted.columnCount).Where(m => nominal[m] > Cap(search.max[m]))];

            // The promise: with the maxima as capacities, all chests together at λ ≥ k/N, and random sets S of 2k chests at λ ≥ k/|S|.
            double[] capacity = [.. search.max.Select(Cap)];
            double lambdaAll = Lambda(weighted, capacity, all);
            Random sets = new(settings.seed);
            double worstRatio = double.PositiveInfinity;
            int size = Math.Min(chests, 2 * limit);

            for (int i = 0; i < 20 && size > limit; i++) {
                int[] set = [.. all.OrderBy(_ => sets.Next()).Take(size)];
                worstRatio = Math.Min(worstRatio, Lambda(weighted, capacity, set) * size / limit);
            }

            report.Line($"| {limit} | {search.cornerCount} (+{search.perturbationSolves} perturbations), deadlocks {search.deadlockCount} "
                + $"| {time.Elapsed.TotalSeconds:F1} s | {worstBuildings:F1} | {nominalText} | {above.Length} | {beaten} "
                + $"| {lambdaAll:F3} ({share:F3}) | {(double.IsInfinity(worstRatio) ? "-" : worstRatio.ToString("F3", CultureInfo.InvariantCulture))} (|S| = {size}) |");

            foreach (int m in above.OrderByDescending(m => (nominal![m] - search.max[m]) * weighted.recipeTime[m]).Take(5)) {
                report.Line($"  nominal above worst case: {weighted.columnNames[m]} {nominal![m] * weighted.recipeTime[m]:G4} > "
                    + $"{search.max[m] * weighted.recipeTime[m]:G4} buildings");
            }

            if (settings.simultaneousDetails) {
                // Where the worst case comes from: the columns above the nominal sheet (all at Max) and the largest columns.
                double[] full = weighted.nominalRecipesPerSecond;
                int[] aboveFull = [.. Enumerable.Range(0, weighted.columnCount).Where(m => !double.IsNaN(full[m]) && search.max[m] > Cap(full[m]))];
                double extra = aboveFull.Sum(m => (search.max[m] - full[m]) * weighted.recipeTime[m]);
                int unusedNominal = aboveFull.Count(m => full[m] < 1e-9);
                report.Line($"  k = {limit}: {aboveFull.Length} columns above the nominal sheet (all at Max), {unusedNominal} of them unused there; "
                    + $"their excess {extra:F1} buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):");

                foreach (int m in aboveFull.OrderByDescending(m => (search.max[m] - full[m]) * weighted.recipeTime[m]).Take(12)) {
                    double t = weighted.recipeTime[m];
                    report.Line($"    {weighted.columnNames[m]}: {search.max[m] * t:G4} / {full[m] * t:G4} / {(nominal?[m] ?? double.NaN) * t:G4}");
                }
            }
        }

        report.Line("");
    }

    /// <summary>A maximum as a capacity, with a small margin for the solver tolerances; 0 for a column that no state used.</summary>
    internal static double Cap(double maximum) => double.IsNegativeInfinity(maximum) ? 0 : (maximum * (1 + 1e-6)) + 1e-9;

    internal static double Buildings(BenchModel model, double[] recipesPerSecond)
        => Enumerable.Range(0, model.columnCount).Where(m => !double.IsNaN(recipesPerSecond[m]) && !double.IsInfinity(recipesPerSecond[m]))
            .Sum(m => Math.Max(0, recipesPerSecond[m]) * model.recipeTime[m]);

    /// <summary>
    /// The largest λ such that the chests in <paramref name="set"/> at Min + λ·(Max − Min) and the others at Min are balanced (weighted
    /// imbalance at most the threshold) with every column within <paramref name="capacity"/>. Minimum cost does not matter here.
    /// </summary>
    internal static double Lambda(BenchModel model, double[] capacity, int[] set) {
        using Solver solver = Glop.Create(yafcParameters: false);
        Variable lambda = solver.MakeNumVar(0, 100, "lambda");
        Variable[] vars = new Variable[model.columnCount];

        for (int m = 0; m < vars.Length; m++) {
            vars[m] = solver.MakeNumVar(0, Math.Min(capacity[m], model.fixedRecipesPerSecond[m] ?? double.PositiveInfinity), model.columnNames[m]);
        }

        Constraint[] rows = new Constraint[model.rowCount];
        Constraint budget = solver.MakeConstraint(0, StageA.threshold, "imbalance");

        for (int row = 0; row < rows.Length; row++) {
            rows[row] = solver.MakeConstraint(model.rowMin[row], model.rowMax[row], model.rowNames[row]);

            if (model.rowKinds[row] != RowKind.Free) {
                Variable positive = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + row);
                Variable negative = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + row);
                rows[row].SetCoefficient(positive, 1);
                rows[row].SetCoefficient(negative, -1);
                budget.SetCoefficient(positive, model.rowScale[row]);
                budget.SetCoefficient(negative, model.rowScale[row]);
            }
        }

        HashSet<int> requesting = [.. set];

        for (int i = 0; i < model.chests.Length; i++) {
            Chest chest = model.chests[i];
            var (min, max) = BenchModel.Bounds(chest.kind, chest.min);
            rows[chest.row].SetBounds(min, max);

            if (requesting.Contains(i)) {
                // Row value − λ·Δ within the bounds of Min.
                rows[chest.row].SetCoefficient(lambda, -(chest.max - chest.min));
            }
        }

        for (int column = 0; column < vars.Length; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                rows[row].SetCoefficient(vars[column], amount);
            }
        }

        solver.Objective().SetCoefficient(lambda, 1);
        solver.Objective().SetMaximization();
        var status = solver.Solve();

        return status == Solver.ResultStatus.OPTIMAL ? lambda.SolutionValue() : double.NaN;
    }
}
