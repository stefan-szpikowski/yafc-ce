using System;

namespace Yafc.Model;

/// <summary>
/// The largest value of a quantity over the chest states that the range analysis sized, and the state that produced it.
/// </summary>
public readonly struct RangeMaximum {
    internal RangeMaximum(double value, ChestState state) {
        this.value = value;
        this.state = state;
    }

    /// <summary>The largest value found.</summary>
    public double value { get; }

    /// <summary>The state of the analysed model's chests that produced <see cref="value"/>.</summary>
    internal ChestState state { get; }
}

/// <summary>
/// An immutable snapshot of the sizing of the range analysis (Stage B): the largest recipes per second of every row, and the largest
/// flows of the tables and links, over the states analysed so far. The values are lower bounds of the true maxima ("worst case found").
/// </summary>
public sealed class RangeSizing {
    private readonly RangeModel model;
    private readonly double[] columnMax;
    private readonly ChestState?[] columnState;
    private readonly double[] productionMax;
    private readonly ChestState?[] productionState;
    private readonly double[] surplusMax;
    private readonly ChestState?[] surplusState;
    private readonly double[] consumptionMax;
    private readonly ChestState?[] consumptionState;
    private readonly double[] linkMax;
    private readonly ChestState?[] linkState;

    internal RangeSizing(RangeModel model, SizingAccumulator data, bool isFinished) {
        this.model = model;
        this.isFinished = isFinished;
        stateCount = data.stateCount;
        columnMax = [.. data.columnMax];
        columnState = [.. data.columnState];
        productionMax = [.. data.productionMax];
        productionState = [.. data.productionState];
        surplusMax = [.. data.surplusMax];
        surplusState = [.. data.surplusState];
        consumptionMax = [.. data.consumptionMax];
        consumptionState = [.. data.consumptionState];
        linkMax = [.. data.linkMax];
        linkState = [.. data.linkState];
    }

    /// <summary><see langword="true"/> if the search finished; otherwise the maxima may still grow.</summary>
    public bool isFinished { get; private set; }

    /// <summary>Returns this snapshot marked as final, when the search stopped early (it failed).</summary>
    internal RangeSizing AsFinished() {
        RangeSizing copy = (RangeSizing)MemberwiseClone(); // The arrays are never modified, so they can be shared.
        copy.isFinished = true;

        return copy;
    }

    /// <summary>The number of chest states that were sized.</summary>
    public int stateCount { get; }

    /// <summary>
    /// The share of the excess (the part of the range above the full-load amount) that every chest gets when all chests request at once, with the
    /// worst cases found as capacities, from 0 to 1; <see langword="null"/> while the search runs, after a deadlock, if every chest
    /// has a full-load speed of 100%, or if it could not be computed.
    /// </summary>
    public double? excessShare { get; private set; }

    /// <summary>Returns this final snapshot with the <see cref="excessShare"/>.</summary>
    internal RangeSizing WithExcessShare(double share) {
        RangeSizing copy = (RangeSizing)MemberwiseClone(); // The arrays are never modified, so they can be shared.
        copy.excessShare = share;

        return copy;
    }

    /// <summary>
    /// Returns the actual full-load speed of a chest: the share of its range that it gets when all chests request at once, with the worst cases
    /// found as capacities, or <see langword="null"/> if <see cref="excessShare"/> is not known or the link is not a chest.
    /// </summary>
    public double? ActualFullLoadSpeed(ProductionLink link) {
        if (excessShare is not double share || Array.Find(model.chests, c => c.link == link) is not RangeChest chest) {
            return null;
        }

        return (chest.fullLoad + (share * (chest.max - chest.fullLoad)) - chest.min) / chest.delta;
    }

    /// <summary>Returns the largest recipes per second of each column, or <see langword="null"/> for a column that no state used.</summary>
    internal double?[] ColumnCapacities() {
        double?[] capacities = new double?[columnMax.Length];

        for (int column = 0; column < capacities.Length; column++) {
            capacities[column] = columnState[column] != null ? columnMax[column] : null;
        }

        return capacities;
    }

    /// <summary>Returns the largest recipes per second of a recipe row, or <see langword="null"/> if the row was not analysed.</summary>
    public RangeMaximum? RecipesPerSecond(RecipeRow row) {
        int column = model.flowLayout?.Column(row) ?? -1;

        return column < 0 ? null : ColumnMaximum(column);
    }

    /// <summary>Returns the largest recipes per second of a column, or <see langword="null"/> if no state was sized.</summary>
    internal RangeMaximum? ColumnMaximum(int column) => Maximum(columnMax, columnState, column);

    /// <summary>
    /// Returns the largest production minus consumption of a goods in the flow of a table, or <see langword="null"/>.
    /// </summary>
    /// <param name="table">The table.</param>
    /// <param name="goods">The goods.</param>
    /// <param name="summary"><see langword="true"/> for the summary of the table, which subtracts the amount of the goods' link (the requested
    /// amount of a desired product), like the sheet does.</param>
    public RangeMaximum? TableProduction(ProductionTable table, IObjectWithQuality<Goods> goods, bool summary) {
        int entry = model.flowLayout?.Entry(table, goods) ?? -1;

        return entry < 0 ? null : summary ? Maximum(surplusMax, surplusState, entry) : Maximum(productionMax, productionState, entry);
    }

    /// <summary>Returns the largest consumption minus production of a goods in the flow of a table, or <see langword="null"/>.</summary>
    public RangeMaximum? TableConsumption(ProductionTable table, IObjectWithQuality<Goods> goods) {
        int entry = model.flowLayout?.Entry(table, goods) ?? -1;

        return entry < 0 ? null : Maximum(consumptionMax, consumptionState, entry);
    }

    /// <summary>Returns the largest production of the goods of a link by the rows that use the link, or <see langword="null"/>.</summary>
    public RangeMaximum? LinkProduction(IProductionLink link) {
        int row = model.RowOf(link);

        return row < 0 ? null : Maximum(linkMax, linkState, row);
    }

    /// <summary>
    /// Creates the scenario of the state that produced a maximum, for the scenario view.
    /// </summary>
    public ChestScenario CreateScenario(RangeMaximum maximum) => RangeAnalysis.CreateScenario(model, maximum.state, []);

    private static RangeMaximum? Maximum(double[] values, ChestState?[] states, int index)
        => states[index] is ChestState state ? new RangeMaximum(values[index], state) : null;
}

/// <summary>
/// Collects the maxima of Stage B on its background thread. <see cref="RangeSizing"/> takes immutable snapshots of it.
/// </summary>
internal sealed class SizingAccumulator {
    private readonly RangeModel model;
    private readonly double[] flows;

    public SizingAccumulator(RangeModel model) {
        this.model = model;
        int entries = model.flowLayout?.entryCount ?? 0;
        columnMax = new double[model.columnCount];
        columnState = new ChestState?[model.columnCount];
        productionMax = new double[entries];
        productionState = new ChestState?[entries];
        surplusMax = new double[entries];
        surplusState = new ChestState?[entries];
        consumptionMax = new double[entries];
        consumptionState = new ChestState?[entries];
        linkMax = new double[model.rowCount];
        linkState = new ChestState?[model.rowCount];
        flows = new double[entries];
    }

    public double[] columnMax { get; }
    public ChestState?[] columnState { get; }
    public double[] productionMax { get; }
    public ChestState?[] productionState { get; }
    public double[] surplusMax { get; }
    public ChestState?[] surplusState { get; }
    public double[] consumptionMax { get; }
    public ChestState?[] consumptionState { get; }
    public double[] linkMax { get; }
    public ChestState?[] linkState { get; }
    public int stateCount { get; private set; }

    /// <summary>
    /// Records the solution of a balanced state. Returns <see langword="true"/> if it raised the maximum of a column.
    /// </summary>
    public bool Record(ChestState state, double[] chestAmounts, double[] recipesPerSecond) {
        stateCount++;
        bool improved = false;

        for (int column = 0; column < recipesPerSecond.Length; column++) {
            improved |= Update(columnMax, columnState, column, recipesPerSecond[column], state);
        }

        if (model.flowLayout is RangeFlowLayout layout) {
            layout.Evaluate(recipesPerSecond, flows);

            for (int entry = 0; entry < flows.Length; entry++) {
                var (chest, amount) = layout.entryLinkAmounts[entry];
                double linkAmount = chest >= 0 ? chestAmounts[chest] : amount;
                _ = Update(productionMax, productionState, entry, flows[entry], state);
                _ = Update(surplusMax, surplusState, entry, flows[entry] - linkAmount, state);
                _ = Update(consumptionMax, consumptionState, entry, -flows[entry], state);
            }
        }

        double[] production = new double[model.rowCount];

        for (int column = 0; column < recipesPerSecond.Length; column++) {
            double value = recipesPerSecond[column];

            if (value == 0) {
                continue;
            }

            foreach (var (row, amount) in model.columnEntries[column]) {
                if (amount > 0) {
                    production[row] += amount * value;
                }
            }
        }

        for (int row = 0; row < production.Length; row++) {
            if (model.rowKinds[row] != RangeRowKind.Free) {
                _ = Update(linkMax, linkState, row, production[row], state);
            }
        }

        return improved;
    }

    private static bool Update(double[] values, ChestState?[] states, int index, double value, ChestState state) {
        if (states[index] != null && value <= values[index]) {
            return false;
        }

        // Count only real improvements, so that numerical noise does not keep the search going.
        bool improved = states[index] == null || value > values[index] + (1e-9 * (1 + Math.Abs(values[index])));
        values[index] = value;
        states[index] = state;

        return improved;
    }
}
