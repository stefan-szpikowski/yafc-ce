using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// Why the worst case of the sheet with deadlocks (Σ 4153 buildings) is so much larger than on the variant without them (Σ 1990): for the
/// states that produce the largest maxima, how they were sized (normal LP within the threshold, or the LP with the imbalance limited to Φ)
/// and what the same state needs with other limits.
/// </summary>
internal static class NearDeadlock {
    public static void Run(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### States behind the largest maxima (sheet with deadlocks)");
        double[] weights = [.. model.rowTypes.Select(t => t == LinkType.Fluid ? 1d / 100 : 1d)];
        BenchModel weighted = model.Restrict(model.pageName, [.. Enumerable.Range(0, model.columnCount)], new HashSet<int>(Enumerable.Range(0, model.rowCount)),
            rowWeights: weights);
        double threshold = StageA.threshold = 1d / 3600;
        int chests = weighted.chests.Length;
        Glop.extraParameters = "use_dual_simplex:true";
        double[] full = weighted.nominalRecipesPerSecond;
        double Buildings(double[] r) => Enumerable.Range(0, weighted.columnCount).Sum(m => Math.Max(0, r[m]) * weighted.recipeTime[m]);

        // Stage B as in PR 3 (imbalance ≤ Φ), then with the other ways to size the states below the threshold.
        StageB.subThresholdSizing = SubThresholdSizing.Phi;
        System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        using StageB search = new(weighted, [.. Enumerable.Range(0, chests)], new bool[chests], CheckMode.Residual);
        search.RunSimpleStates(2);
        search.RunJacobianSearch(settings.maxSolves);
        double[] reference = [.. search.max.Select(x => double.IsInfinity(x) ? 0 : x)];
        report.Line($"Stage B, {SubThresholdSizing.Phi}: Σ worst case {Buildings(reference):F1} buildings, {search.cornerCount} states, "
            + $"sized below the threshold {search.subThresholdSized}, deadlocks {search.deadlockCount}, {clock.Elapsed.TotalSeconds:F1} s.");

        // SubThresholdSizing.Threshold is not run: it lets the chests get less than their amount (1/h in a state of the sample sheet).
        foreach (SubThresholdSizing sizing in new[] { SubThresholdSizing.ThresholdNoChestShortage }) {
            StageB.subThresholdSizing = sizing;
            clock.Restart();
            using StageB other = new(weighted, [.. Enumerable.Range(0, chests)], new bool[chests], CheckMode.Residual);
            other.RunSimpleStates(2);
            other.RunJacobianSearch(settings.maxSolves);
            double[] found = [.. other.max.Select(x => double.IsInfinity(x) ? 0 : x)];
            int lower = Enumerable.Range(0, found.Length).Count(m => found[m] < (reference[m] * (1 - 1e-4)) - 1e-9);
            int higher = Enumerable.Range(0, found.Length).Count(m => found[m] > (reference[m] * (1 + 1e-4)) + 1e-9);
            report.Line($"Stage B, {sizing}: Σ worst case {Buildings(found):F1} buildings, {other.cornerCount} states, sized below the threshold "
                + $"{other.subThresholdSized} (no chest shortage {other.exactChestSized}, of them with strict tolerances {other.exactChestStrict}, fell back to Φ {other.exactChestFallbacks}), deadlocks "
                + $"{other.deadlockCount}, {clock.Elapsed.TotalSeconds:F1} s; columns below / above {SubThresholdSizing.Phi}: {lower} / {higher}.");

            foreach (int m in Enumerable.Range(0, found.Length).Where(m => found[m] < (reference[m] * (1 - 1e-4)) - 1e-9)
                .OrderByDescending(m => (reference[m] - found[m]) * weighted.recipeTime[m]).Take(5)) {
                report.Line($"    {weighted.columnNames[m]}: {reference[m] * weighted.recipeTime[m]:G4} -> {found[m] * weighted.recipeTime[m]:G4} buildings "
                    + $"(nominal {full[m] * weighted.recipeTime[m]:G4})");
            }

            // A lower maximum is only an improvement if the state that gave the PR 3 maximum needs less now; otherwise the search missed it.
            int[] lowerColumns = [.. Enumerable.Range(0, found.Length).Where(m => found[m] < (reference[m] * (1 - 1e-4)) - 1e-9)];

            foreach (int m in lowerColumns) {
                _ = other.Evaluate(search.maxState[m]!);
            }

            double[] merged = [.. other.max.Select(x => double.IsInfinity(x) ? 0 : x)];
            int missed = lowerColumns.Count(m => merged[m] >= (reference[m] * (1 - 1e-4)) - 1e-9);
            int stillLower = Enumerable.Range(0, merged.Length).Count(m => merged[m] < (reference[m] * (1 - 1e-4)) - 1e-9);
            report.Line($"  After evaluating the {lowerColumns.Length} PR 3 witness states of the lower columns: Σ {Buildings(merged):F1}; "
                + $"{missed} columns were only missed by the search, {stillLower} are really lower:");

            foreach (int m in Enumerable.Range(0, merged.Length).Where(m => merged[m] < (reference[m] * (1 - 1e-4)) - 1e-9)
                .OrderByDescending(m => (reference[m] - merged[m]) * weighted.recipeTime[m]).Take(8)) {
                report.Line($"    {weighted.columnNames[m]}: {reference[m] * weighted.recipeTime[m]:G4} -> {merged[m] * weighted.recipeTime[m]:G4} buildings "
                    + $"(nominal {full[m] * weighted.recipeTime[m]:G4}; PR 3 witness imbalance {search.maxImbalance[m] * 3600:G4}/h)");
            }
        }

        StageB.subThresholdSizing = SubThresholdSizing.Phi;

        // How much of the excess comes from states that are sized with a non-zero imbalance (0 < Φ ≤ θ)?
        int[] columns = [.. Enumerable.Range(0, weighted.columnCount).Where(m => search.maxState[m] != null)];
        bool Imbalanced(int m) => search.maxImbalance[m] > 1e-3 * threshold;
        double excessAll = columns.Sum(m => Math.Max(0, search.max[m] - full[m]) * weighted.recipeTime[m]);
        double excessImbalanced = columns.Where(Imbalanced).Sum(m => Math.Max(0, search.max[m] - full[m]) * weighted.recipeTime[m]);
        report.Line($"Σ worst case {Buildings([.. search.max.Select(x => double.IsInfinity(x) ? 0 : x)]):F1}; excess over the nominal sheet "
            + $"{excessAll:F1} buildings, of which {excessImbalanced:F1} in {columns.Count(Imbalanced)} of {columns.Length} columns whose maximum "
            + "comes from a state with an imbalance above 0.001 θ.");

        // The distinct states behind the 8 largest excesses.
        var states = columns.OrderByDescending(m => (search.max[m] - full[m]) * weighted.recipeTime[m]).Take(8)
            .Select(m => search.maxState[m]!).DistinctBy(s => string.Concat(s.Select(x => x ? '1' : '0'))).ToList();
        using StateLp normal = new(weighted, withCosts: true, yafcParameters: true);
        using Phase1Lp phase1 = new(weighted);
        using SlackLp limited = new(weighted);
        using SlackLp exact = new(weighted, noChestShortage: true);
        BenchModel variant = Round6.MakeDeadlockFree(weighted, settings, report) ?? weighted;
        using StateLp voided = new(variant, withCosts: true, yafcParameters: true);
        int robot = Array.FindIndex(weighted.chests, c => c.name.Contains("py-construction-robot-mk01"));

        foreach (bool[] state in states) {
            double[] amounts = weighted.Amounts(state);
            normal.SetChestAmounts(amounts);
            phase1.SetChestAmounts(amounts);
            limited.SetChestAmounts(amounts);
            double[]? plain = normal.Solve(out var plainStatus);
            double phi = phase1.Solve(out _);
            double[]? atPhi = limited.Solve((phi * (1 + 1e-6)) + 1e-12, out _);
            double[]? atThreshold = limited.Solve(threshold, out _);
            double[]? atTwice = limited.Solve(2 * threshold, out _);
            exact.SetChestAmounts(amounts);
            double[]? atThresholdExact = exact.Solve(threshold, out _);

            if (atThreshold != null) {
                double[] rows = new double[weighted.rowCount];

                for (int column = 0; column < atThreshold.Length; column++) {
                    foreach (var (r, amount) in weighted.columnEntries[column]) {
                        rows[r] += amount * atThreshold[column];
                    }
                }

                double shortfall = Enumerable.Range(0, chests).Sum(i => Math.Abs(rows[weighted.chests[i].row] - amounts[i]));
                report.Line($"  ≤ θ plan: chests off their amount by {shortfall * 3600:G4}/h in total; ≤ θ without a chest shortage: "
                    + $"{(atThresholdExact == null ? "no solution" : $"{Buildings(atThresholdExact):F1} buildings")}.");
            }
            voided.SetChestAmounts(amounts);
            double[]? withSurplus = voided.Solve(out _);
            report.Line($"State: {state.Count(x => !x)} full chests (robot chest {(robot >= 0 && !state[robot] ? "full" : "requesting")}); Φ = {phi * 3600:G4}/h; "
                + $"normal LP {plainStatus}, its imbalance {(plain == null ? "-" : $"{search.Residual(plain, amounts) * 3600:G4}/h")}.");
            report.Line($"  Σ buildings: normal LP {(plain == null ? "-" : $"{Buildings(plain):F1}")}; imbalance ≤ Φ {(atPhi == null ? "-" : $"{Buildings(atPhi):F1}")}; "
                + $"≤ θ {(atThreshold == null ? "-" : $"{Buildings(atThreshold):F1}")}; ≤ 2θ {(atTwice == null ? "-" : $"{Buildings(atTwice):F1}")}; "
                + $"robot surplus allowed (normal LP of the variant) {(withSurplus == null ? "-" : $"{Buildings(withSurplus):F1}")}.");

            foreach (int m in columns.Where(m => search.maxState[m] == state || search.maxState[m]!.SequenceEqual(state))
                .OrderByDescending(m => (search.max[m] - full[m]) * weighted.recipeTime[m]).Take(4)) {
                double t = weighted.recipeTime[m];
                string Value(double[]? r) => r == null ? "-" : $"{r[m] * t:G4}";
                report.Line($"    {weighted.columnNames[m]}: nominal {full[m] * t:G4}; worst case {search.max[m] * t:G4} (imbalance {search.maxImbalance[m] * 3600:G4}/h); "
                    + $"normal {Value(plain)}, ≤ Φ {Value(atPhi)}, ≤ θ {Value(atThreshold)}, ≤ 2θ {Value(atTwice)}, surplus allowed {Value(withSurplus)}");
            }

            if (withSurplus != null) {
                // What the the plan with surplus allowed leaves unbalanced.
                double[] row = new double[weighted.rowCount];

                for (int column = 0; column < withSurplus.Length; column++) {
                    foreach (var (r, amount) in weighted.columnEntries[column]) {
                        row[r] += amount * withSurplus[column];
                    }
                }

                double[] low = (double[])weighted.rowMin.Clone(), high = (double[])weighted.rowMax.Clone();

                for (int i = 0; i < chests; i++) {
                    (low[weighted.chests[i].row], high[weighted.chests[i].row]) = BenchModel.Bounds(weighted.chests[i].kind, amounts[i]);
                }

                var violations = Enumerable.Range(0, weighted.rowCount).Where(r => weighted.rowKinds[r] != RowKind.Free)
                    .Select(r => (r, v: Math.Max(0, low[r] - row[r]) - Math.Max(0, row[r] - high[r]))).Where(x => Math.Abs(x.v) > 1e-9)
                    .OrderByDescending(x => Math.Abs(x.v)).Take(4);
                int robotRow = weighted.chests[robot].row;
                string Uses(double[] r) => string.Join(", ", Enumerable.Range(0, weighted.columnCount)
                    .Select(c => (c, a: weighted.columnEntries[c].Where(e => e.row == robotRow).Sum(e => e.amount) * r[c]))
                    .Where(x => Math.Abs(x.a) > 1e-9).OrderByDescending(x => Math.Abs(x.a)).Take(5)
                    .Select(x => $"{weighted.columnNames[x.c]} {x.a * 3600:+0.##;-0.##}/h"));
                report.Line($"    robot row with surplus allowed: {Uses(withSurplus)}; in the balanced plan: {(plain == null ? "-" : Uses(plain))}");
                report.Line($"    the plan with surplus allowed leaves: {string.Join(", ", violations.Select(x => $"{weighted.rowNames[x.r]} {(x.v < 0 ? "surplus" : "shortage")} {Math.Abs(x.v) * 3600:G4}/h"))}");
            }
        }

        Glop.extraParameters = "";
        StageA.threshold = settings.thresholdPerHour / 3600;
    }
}
