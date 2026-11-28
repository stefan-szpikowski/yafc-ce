using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Builds small <see cref="RangeModel"/>s by hand, and evaluates them by brute force over all chest states.
/// </summary>
internal sealed class RangeModelBuilder {
    private readonly List<RangeRowKind> kinds = [];
    private readonly List<double> amounts = [];
    private readonly List<(double? limit, (int row, double amount)[] entries)> columns = [];
    private readonly List<RangeChest> chests = [];
    private readonly List<double> surplusLimits = [];

    /// <summary>Adds a row that is not a chest, and returns its index.</summary>
    /// <param name="surplusLimit">The largest production minus consumption of an exact row, if the factory cannot avoid a surplus (an
    /// overproduction limit), or NaN.</param>
    public int Row(RangeRowKind kind = RangeRowKind.Equal, double amount = 0, double surplusLimit = double.NaN) {
        kinds.Add(kind);
        amounts.Add(amount);
        surplusLimits.Add(surplusLimit);

        return kinds.Count - 1;
    }

    /// <summary>
    /// Adds a chest with its own row, and returns the index of the row. <paramref name="fullLoad"/> is the amount of the requesting chest,
    /// by default its maximum. <paramref name="surplusLimit"/> is the largest amount that it takes while it is not full, by default its maximum.
    /// </summary>
    public int Chest(double min, double max, RangeRowKind kind = RangeRowKind.Equal, double? fullLoad = null, double? surplusLimit = null) {
        int row = Row(kind, 0);
        chests.Add(new RangeChest(row, min, max, null) { fullLoad = fullLoad ?? max, surplusLimit = surplusLimit ?? max });

        return row;
    }

    /// <summary>Adds a column (a recipe) with the production (positive) and consumption (negative) of one run.</summary>
    public void Column(double? limit, params (int row, double amount)[] entries) => columns.Add((limit, entries));

    public void Column(params (int row, double amount)[] entries) => Column(null, entries);

    public RangeModel Build(double threshold) => new(
        [.. columns.Select((_, i) => "c" + i)],
        [.. columns.Select(c => c.limit)],
        [.. kinds.Select((_, i) => "r" + i)],
        [.. kinds],
        [.. amounts],
        [.. columns.Select(c => c.entries)],
        [.. chests],
        threshold,
        null,
        [.. surplusLimits]);

    /// <summary>Returns the same model with another deadlock threshold.</summary>
    public static RangeModel WithThreshold(RangeModel model, double threshold) => With(model, threshold, model.columnCosts, model.rowCosts);

    /// <summary>Returns the same model with other costs of the columns and of the rows' goods.</summary>
    public static RangeModel WithCosts(RangeModel model, double[] columnCosts, double[] rowCosts = null)
        => With(model, model.threshold, columnCosts, rowCosts ?? model.rowCosts);

    private static RangeModel With(RangeModel model, double threshold, double[] columnCosts, double[] rowCosts) => new(model.columnNames,
        model.columnLimits, model.rowNames, model.rowKinds, model.rowAmounts, model.columnEntries, model.chests, threshold,
        model.rowLinks, model.rowSurplusLimits) {

        columnCosts = columnCosts,
        rowCosts = rowCosts,
    };

    /// <summary>
    /// Returns every state of the model's chests: each chest full or requesting, and each chest with an excess alone at its maximum
    /// while all other chests are full.
    /// </summary>
    /// <param name="withChestsAtMax"><see langword="false"/> to leave out the states with a chest at its maximum.</param>
    public static IEnumerable<ChestState> AllStates(RangeModel model, bool withChestsAtMax = true) {
        int n = model.chests.Length;

        for (int mask = 0; mask < 1 << n; mask++) {
            yield return new([.. Enumerable.Range(0, n).Select(i => (mask & (1 << i)) != 0)]);
        }

        for (int i = 0; i < n && withChestsAtMax; i++) {
            if (model.chests[i].hasExcess) {
                yield return ChestState.AllFull(n).WithAtMax(i);
            }
        }
    }

    /// <summary>
    /// Returns the largest smallest imbalance Φ over all chest states (<see cref="AllStates"/>), or NaN if the solver failed for a state.
    /// </summary>
    /// <param name="withChestsAtMax"><see langword="false"/> to leave out the states with a chest at its maximum.</param>
    public static double BruteForceMaximum(RangeModel model, out ChestState worstState, bool withChestsAtMax = true) {
        using Phase1Lp lp = new(model, homogeneousCopy: false);
        double maximum = double.NegativeInfinity;
        worstState = ChestState.AllFull(model.chests.Length);

        foreach (ChestState state in AllStates(model, withChestsAtMax)) {
            StateSolution solution = lp.Evaluate(model.ChestAmounts(state), model.ChestLimits(state));
            double phi = solution.imbalance;

            if (solution.status == StateClass.Unknown) {
                return double.NaN;
            }

            if (phi > maximum) {
                maximum = phi;
                worstState = state;
            }
        }

        return maximum;
    }

    /// <summary>
    /// Creates a random model: each column produces and consumes a few random rows. With <paramref name="general"/>, the model also has chest
    /// minimums above 0, rows with constant amounts and columns with limits. With <paramref name="fullLoad"/>, most chests
    /// get a full-load speed below 100% (0, 25%, 50% or a random one). With <paramref name="overproductionLimits"/>, some exact chests take a
    /// surplus above their maximum, and some exact rows with an amount above 0 take a surplus above it.
    /// </summary>
    public static RangeModel Random(Random random, double threshold, bool general, bool fullLoad = false, bool overproductionLimits = false) {
        RangeModelBuilder builder = new();
        int n = random.Next(3, 7);
        int intermediates = random.Next(2, 5);
        List<int> rows = [];

        for (int i = 0; i < n; i++) {
            double max = Math.Round(0.5 + (random.NextDouble() * 1.5), 2);
            double min = general && random.Next(3) == 0 ? Math.Round(max * random.NextDouble() * 0.8, 2) : 0;
            RangeRowKind kind = random.Next(6) == 0 ? RangeRowKind.AtLeast : RangeRowKind.Equal;
            double share = !fullLoad ? 1 : random.Next(5) switch {
                0 => 1,
                1 => 0,
                2 => 0.25,
                3 => 0.5,
                _ => Math.Round(random.NextDouble(), 2),
            };
            double? surplusLimit = overproductionLimits && kind == RangeRowKind.Equal && random.Next(2) == 0
                ? Math.Round(max * (1.2 + random.NextDouble()), 2) : null;
            rows.Add(builder.Chest(min, max, kind, fullLoad: share >= 1 ? max : Math.Min(max, min + (share * (max - min))), surplusLimit: surplusLimit));
        }

        for (int i = 0; i < intermediates; i++) {
            RangeRowKind kind = random.Next(8) switch {
                0 => RangeRowKind.AtLeast,
                1 => RangeRowKind.AtMost,
                _ => RangeRowKind.Equal,
            };
            double amount = general && random.Next(3) == 0 ? Math.Round((random.NextDouble() - 0.5) * 2, 2) : 0;
            double surplusLimit = double.NaN;

            if (overproductionLimits && kind == RangeRowKind.Equal && random.Next(2) == 0) {
                amount = Math.Round(0.2 + random.NextDouble(), 2);
                surplusLimit = Math.Round(amount + 0.2 + (random.NextDouble() * 2), 2);
            }

            rows.Add(builder.Row(kind, amount, surplusLimit));
        }

        int columnCount = n + intermediates + random.Next(1, 4);

        for (int c = 0; c < columnCount; c++) {
            // The first n columns produce one chest each, so that most requests can be served.
            Dictionary<int, double> entries = [];

            if (c < n) {
                entries[rows[c]] = Math.Round(0.5 + random.NextDouble(), 2);
            }

            int extra = random.Next(1, 3);

            for (int e = 0; e < extra; e++) {
                int row = rows[n + random.Next(intermediates)];
                double amount = Math.Round((0.2 + (random.NextDouble() * 2.8)) * (random.Next(2) == 0 ? -1 : 1), 2);
                entries[row] = amount;
            }

            double? limit = general && random.Next(4) == 0 ? Math.Round(0.2 + random.NextDouble(), 2) : null;
            builder.Column(limit, [.. entries.Select(x => (x.Key, x.Value))]);
        }

        return builder.Build(threshold);
    }

    public static StageAResult RunStageA(RangeModel model) => DeadlockProver.Run(model, null, CancellationToken.None);
}
