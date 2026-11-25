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

    /// <summary>Adds a row that is not a chest, and returns its index.</summary>
    public int Row(RangeRowKind kind = RangeRowKind.Equal, double amount = 0) {
        kinds.Add(kind);
        amounts.Add(amount);

        return kinds.Count - 1;
    }

    /// <summary>Adds a chest with its own row, and returns the index of the row.</summary>
    public int Chest(double min, double max, RangeRowKind kind = RangeRowKind.Equal) {
        int row = Row(kind, 0);
        chests.Add(new RangeChest(row, min, max, null));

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
        threshold);

    /// <summary>Returns the same model with another deadlock threshold.</summary>
    public static RangeModel WithThreshold(RangeModel model, double threshold) => With(model, threshold, model.columnCosts, model.rowCosts);

    /// <summary>Returns the same model with other costs of the columns and of the rows' goods.</summary>
    public static RangeModel WithCosts(RangeModel model, double[] columnCosts, double[] rowCosts = null)
        => With(model, model.threshold, columnCosts, rowCosts ?? model.rowCosts);

    private static RangeModel With(RangeModel model, double threshold, double[] columnCosts, double[] rowCosts) => new(model.columnNames,
        model.columnLimits, model.rowNames, model.rowKinds, model.rowAmounts, model.columnEntries, model.chests, threshold,
        model.rowLinks) {

        columnCosts = columnCosts,
        rowCosts = rowCosts,
    };

    /// <summary>
    /// Returns the largest smallest imbalance Φ over all 2^N chest states, or NaN if the solver failed for a state.
    /// </summary>
    public static double BruteForceMaximum(RangeModel model, out ChestState worstState) {
        int n = model.chests.Length;
        using Phase1Lp lp = new(model, homogeneousCopy: false);
        double maximum = double.NegativeInfinity;
        worstState = ChestState.AllFull(n);

        for (int mask = 0; mask < 1 << n; mask++) {
            ChestState state = new([.. Enumerable.Range(0, n).Select(i => (mask & (1 << i)) != 0)]);
            StateSolution solution = lp.Evaluate(model.ChestAmounts(state));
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
    /// minimums above 0, rows with constant amounts and columns with limits.
    /// </summary>
    public static RangeModel Random(Random random, double threshold, bool general) {
        RangeModelBuilder builder = new();
        int n = random.Next(3, 7);
        int intermediates = random.Next(2, 5);
        List<int> rows = [];

        for (int i = 0; i < n; i++) {
            double max = Math.Round(0.5 + (random.NextDouble() * 1.5), 2);
            double min = general && random.Next(3) == 0 ? Math.Round(max * random.NextDouble() * 0.8, 2) : 0;
            RangeRowKind kind = random.Next(6) == 0 ? RangeRowKind.AtLeast : RangeRowKind.Equal;
            rows.Add(builder.Chest(min, max, kind));
        }

        for (int i = 0; i < intermediates; i++) {
            RangeRowKind kind = random.Next(8) switch {
                0 => RangeRowKind.AtLeast,
                1 => RangeRowKind.AtMost,
                _ => RangeRowKind.Equal,
            };
            double amount = general && random.Next(3) == 0 ? Math.Round((random.NextDouble() - 0.5) * 2, 2) : 0;
            rows.Add(builder.Row(kind, amount));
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
