using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// Round 8: the guarantee model. Each chest has a guarantee g (0 ≤ g ≤ Max) and the maximum M = Max; the sheet is sized for the states in which
/// every chest is full (0) or at g, and at most one chest is at M. The convex hull of these states is {0 ≤ y ≤ M, Σ (y − g)⁺ / (M − g) ≤ 1}.
/// </summary>
/// <remarks>
/// The model is built without a new state representation: each chest keeps its row with the range [0, g], and an "excess chest" on a new row
/// with the range [0, M − g] feeds it through a transfer column (cost 0, no buildings). The search limits the excess chests to one at a time.
/// A state with an excess chest but its own chest full is inside the hull, so evaluating it is valid (only not needed).
/// </remarks>
internal static class Guarantee {
    public static void Run(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### Round 8: guarantee g and maximum M per chest (each chest at 0 or g, at most one at M)");
        report.Line(settings.chestRanges
            ? (settings.exactFirst ? "Exact amounts first. " : "") + (settings.minimiseSurplus ? "Smallest surplus. " : "")
                + (settings.surplusPenalty is double f ? $"Surplus penalty {f} × (1 + largest cost). " : "") + "Round 9 variant: a requesting chest takes any amount from its state's amount up to Max; a full chest exactly Min."
            : "Exact chest amounts.");

        double[] weights = [.. model.rowTypes.Select(t => t switch {
            LinkType.Fluid => 1d / 100,
            _ => 1d,
        })];
        BenchModel weighted = model.Restrict(model.pageName, [.. Enumerable.Range(0, model.columnCount)], new HashSet<int>(Enumerable.Range(0, model.rowCount)),
            rowWeights: weights);
        StageA.threshold = 1d / 3600;
        int n = weighted.chests.Length;
        report.Line($"Chests: {n}; nominal buildings of the sheet (all at Max): {Simultaneous.Buildings(weighted, weighted.nominalRecipesPerSecond):F1}. "
            + "Threshold 1/h, fluids 100/h.");
        report.Line("Columns: states evaluated by the search; Σ of the worst-case buildings; Σ buildings of the nominal state (all chests at g); "
            + "the linear interpolation α·Σ(α=1) + (1−α)·Σ(α=0) (the hull for α is the Minkowski combination α·box + (1−α)·simplex, so the "
            + "capacity that this sum describes is enough; the maxima of Yafc's cheapest plans may differ a little); λ: the largest uniform share of Max for all chests together with the worst cases as "
            + "capacities (the guarantee is g/M); the smallest share of the chest at M over 10 random chests when all others are at g.");

        List<(string name, double[] guarantee, double? alpha)> variants = [];

        foreach (double alpha in settings.alphas ?? [0, 0.1, 0.15, 0.25, 0.5, 1]) {
            variants.Add(($"α = {alpha.ToString(CultureInfo.InvariantCulture)}", [.. weighted.chests.Select(c => alpha * c.max)], alpha));
        }

        if (settings.guaranteeFile != null) {
            Dictionary<string, double> old = [];

            foreach (string line in File.ReadAllLines(settings.guaranteeFile)) {
                string[] parts = line.Split('\t');

                if (parts.Length == 2) {
                    old[parts[0]] = double.Parse(parts[1], CultureInfo.InvariantCulture);
                }
            }

            int missing = weighted.chests.Count(c => !old.ContainsKey(c.name));
            int clamped = weighted.chests.Count(c => old.TryGetValue(c.name, out double g) && g > c.max);
            double[] guarantee = [.. weighted.chests.Select(c => Math.Min(c.max, old.GetValueOrDefault(c.name)))];
            double[] ratios = [.. weighted.chests.Select((c, i) => guarantee[i] / c.max).Order()];
            report.Line($"g from {Path.GetFileName(settings.guaranteeFile)}: {missing} chests missing (g = 0), {clamped} above Max (g = Max); "
                + $"g/M min {ratios[0]:F3}, median {ratios[n / 2]:F3}, max {ratios[^1]:F3}.");
            variants.Add(("g of the old sheet", guarantee, null));
        }

        report.Line("");
        report.Line("| g | states | time | Σ worst case | Σ nominal (all at g) | interpolation | λ all (g/M) | min share at M |");
        report.Line("|---|---|---|---|---|---|---|---|");
        Dictionary<double, double> sums = [];
        List<(string name, double? alpha, string rest)> rows = [];

        foreach (var (name, guarantee, alpha) in variants) {
            BenchModel augmented = Augment(weighted, guarantee, settings.chestRanges, out bool[] nominalState, out HashSet<int> excess,
                out int[] excessOf, out int[] baseOf);
            int[] all = [.. Enumerable.Range(0, augmented.chests.Length)];
            Glop.extraParameters = "use_dual_simplex:true";
            using StageB search = new(augmented, all, new bool[all.Length], CheckMode.Residual) {
                maxRequesting = 1,
                limitedChests = excess,
                exactFirst = settings.exactFirst,
                minimiseSurplus = settings.minimiseSurplus,
                surplusPenalty = settings.surplusPenalty,
                chestUpperBounds = settings.chestRanges ? state => UpperBounds(augmented, weighted, state, excessOf, baseOf) : null,
            };
            Stopwatch time = Stopwatch.StartNew();
            search.RunSimpleStatesFrom(nominalState, 2);
            search.RunSimpleStatesFrom(new bool[all.Length], 2);
            search.RunJacobianSearch(settings.maxSolves);
            time.Stop();

            double worst = Simultaneous.Buildings(augmented, search.max);
            double[]? nominal = search.Evaluate(nominalState);
            string nominalText = nominal == null ? "failed" : $"{Simultaneous.Buildings(augmented, nominal):F1}";

            // The guarantee with the worst cases as capacities, on the original sheet.
            double[] capacity = [.. search.max.Take(weighted.columnCount).Select(Simultaneous.Cap)];
            double lambdaAll = Simultaneous.Lambda(weighted, capacity, [.. Enumerable.Range(0, n)]);
            double guaranteedShare = Enumerable.Range(0, n).Min(i => guarantee[i] / weighted.chests[i].max);

            // One chest at M and all others at g: the largest share of its range that the chest at M gets (the promise is 1).
            Random random = new(settings.seed);
            double minShare = double.PositiveInfinity;

            foreach (int i in Enumerable.Range(0, n).OrderBy(_ => random.Next()).Take(10)) {
                minShare = Math.Min(minShare, ShareAtMax(weighted, capacity, guarantee, i));
            }

            if (alpha is double a) {
                sums[a] = worst;
            }

            Glop.extraParameters = "";
            rows.Add((name, alpha, $"| {search.cornerCount} (+{search.perturbationSolves} perturbations), skipped {search.skippedStates}, "
                + $"deadlocks {search.deadlockCount}, overproducing {search.overproducingStates}, exact failed {search.exactFirstFallbacks}, "
                + $"smallest surplus {search.surplusMinimised} ({search.surplusTime.TotalSeconds:F1} s), its fallbacks {search.surplusFallbacks} | {time.Elapsed.TotalSeconds:F1} s | {worst:F1} | {nominalText} | {{0}} "
                + $"| {lambdaAll:F3} ({guaranteedShare:F3}) | {minShare:F3} |"));
        }

        foreach (var (name, alpha, rest) in rows) {
            string interpolation = alpha is double a && sums.TryGetValue(0, out double low) && sums.TryGetValue(1, out double high)
                ? $"{(a * high) + ((1 - a) * low):F1}" : "-";
            report.Line($"| {name} " + string.Format(CultureInfo.InvariantCulture, rest, interpolation));
        }

        report.Line("");
        StageA.threshold = settings.thresholdPerHour / 3600;
    }

    /// <summary>
    /// Writes the chests of the sheet (name and Max) to the report, one per line with a tab, for <c>--guarantee-file</c>.
    /// </summary>
    public static void ListChests(BenchModel model, Report report) {
        foreach (Chest chest in model.chests) {
            report.Line($"{chest.name}\t{chest.max.ToString("R", CultureInfo.InvariantCulture)}");
        }
    }

    /// <summary>
    /// The model with the excess chests: chest i keeps its row with the range [0, g_i]; its excess chest has a new row with the range
    /// [0, M_i − g_i], and a transfer column moves the excess chest's amount to the chest's row. Chests with a zero range are left out.
    /// </summary>
    /// <param name="nominalState">The state with every chest at g and no excess chest.</param>
    /// <param name="excess">The indices of the excess chests.</param>
    /// <param name="alwaysBase">Keep the chest also when g = 0 (round 9: requesting and full differ by the largest amount).</param>
    /// <param name="excessOf">For each chest of the new model, the original chest of an excess chest, or -1.</param>
    /// <param name="baseOf">For each chest of the new model, the original chest of a chest that keeps the chest row, or -1.</param>
    private static BenchModel Augment(BenchModel model, double[] guarantee, bool alwaysBase, out bool[] nominalState, out HashSet<int> excess,
        out int[] excessOf, out int[] baseOf) {
        List<Chest> chests = [];
        List<bool> nominal = [];
        List<int> excessList = [];
        List<int> baseList = [];
        excess = [];
        List<string> rowNames = [.. model.rowNames];
        List<double> rowMin = [.. model.rowMin];
        List<double> rowMax = [.. model.rowMax];
        List<RowKind> rowKinds = [.. model.rowKinds];
        List<LinkType> rowTypes = [.. model.rowTypes];
        List<double> rowWeights = [.. model.rowScale];
        List<string> columnNames = [.. model.columnNames];
        List<double> columnCosts = [.. model.columnCosts];
        List<double?> fixedRecipes = [.. model.fixedRecipesPerSecond];
        List<double> recipeTime = [.. model.recipeTime];
        List<(int row, double amount)[]> columnEntries = [.. model.columnEntries];
        List<(int goods, double amount)[]> columnFlows = [.. model.columnFlows];
        List<double> nominalRecipes = [.. model.nominalRecipesPerSecond];

        for (int i = 0; i < model.chests.Length; i++) {
            Chest chest = model.chests[i];
            (rowMin[chest.row], rowMax[chest.row]) = BenchModel.Bounds(chest.kind, 0);

            if (guarantee[i] > 0 || alwaysBase) {
                chests.Add(chest with { min = 0, max = guarantee[i] });
                nominal.Add(true);
                excessList.Add(-1);
                baseList.Add(i);
            }

            double range = chest.max - guarantee[i];

            if (range > 1e-12 * chest.max) {
                int row = rowNames.Count;
                rowNames.Add("excess " + chest.name);
                rowMin.Add(0);
                rowMax.Add(0);
                rowKinds.Add(RowKind.Equal);
                rowTypes.Add(LinkType.Item);
                rowWeights.Add(1);
                columnNames.Add("transfer " + chest.name);
                columnCosts.Add(0);
                fixedRecipes.Add(null);
                recipeTime.Add(0);
                columnEntries.Add([(row, 1), (chest.row, -1)]);
                columnFlows.Add([]);
                nominalRecipes.Add(0);
                _ = excess.Add(chests.Count);
                chests.Add(new Chest(row, "excess " + chest.name, 0, range, RowKind.Equal));
                nominal.Add(false);
                excessList.Add(i);
                baseList.Add(-1);
            }
        }

        nominalState = [.. nominal];
        excessOf = [.. excessList];
        baseOf = [.. baseList];

        return new BenchModel {
            pageName = model.pageName,
            columnNames = [.. columnNames],
            columnCosts = [.. columnCosts],
            fixedRecipesPerSecond = [.. fixedRecipes],
            recipeTime = [.. recipeTime],
            rowNames = [.. rowNames],
            rowMin = [.. rowMin],
            rowMax = [.. rowMax],
            rowKinds = [.. rowKinds],
            rowTypes = [.. rowTypes],
            columnEntries = [.. columnEntries],
            chests = [.. chests],
            excludedChests = [],
            goodsNames = model.goodsNames,
            linkedGoods = model.linkedGoods,
            columnFlows = [.. columnFlows],
            nominalRecipesPerSecond = [.. nominalRecipes],
            nominalUnlinkedFlow = [],
            nestedLinksWithAmount = 0,
            rowWeights = [.. rowWeights],
        };
    }

    /// <summary>
    /// Round 9: the largest amount of each chest row in a state. A chest row of a requesting chest takes up to Max minus the excess chest's
    /// amount (its excess goes through the transfer column), so the chest gets at most Max in total; a full chest and an excess chest take
    /// exactly their amount.
    /// </summary>
    private static double[] UpperBounds(BenchModel augmented, BenchModel original, bool[] state, int[] excessOf, int[] baseOf) {
        double[] upper = new double[state.Length];
        double[] excessAmount = new double[original.chests.Length];

        for (int j = 0; j < state.Length; j++) {
            if (excessOf[j] >= 0 && state[j]) {
                excessAmount[excessOf[j]] = augmented.chests[j].max;
            }
        }

        for (int j = 0; j < state.Length; j++) {
            Chest chest = augmented.chests[j];
            upper[j] = baseOf[j] >= 0 && state[j] ? original.chests[baseOf[j]].max - excessAmount[baseOf[j]] : chest.Amount(state[j]);
        }

        return upper;
    }

    /// <summary>
    /// With the capacities, all chests except <paramref name="chest"/> at g: the largest share of its Max that <paramref name="chest"/> gets.
    /// </summary>
    private static double ShareAtMax(BenchModel model, double[] capacity, double[] guarantee, int chest) {
        // Lambda moves the chests of the set from their Min; here Min = g for the others (fixed) and Min = 0 for the chest itself.
        Chest[] chests = [.. model.chests.Select((c, i) => i == chest ? c : c with { min = guarantee[i], max = guarantee[i] + 1 })];
        BenchModel shifted = new() {
            pageName = model.pageName,
            columnNames = model.columnNames,
            columnCosts = model.columnCosts,
            fixedRecipesPerSecond = model.fixedRecipesPerSecond,
            recipeTime = model.recipeTime,
            rowNames = model.rowNames,
            rowMin = model.rowMin,
            rowMax = model.rowMax,
            rowKinds = model.rowKinds,
            rowTypes = model.rowTypes,
            columnEntries = model.columnEntries,
            chests = chests,
            excludedChests = [],
            goodsNames = model.goodsNames,
            linkedGoods = model.linkedGoods,
            columnFlows = model.columnFlows,
            nominalRecipesPerSecond = model.nominalRecipesPerSecond,
            nominalUnlinkedFlow = [],
            nestedLinksWithAmount = 0,
            rowWeights = model.rowScale,
        };

        return Simultaneous.Lambda(shifted, capacity, [chest]);
    }
}
