using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

/// <summary>
/// The largest value of a quantity over the chest states that the range analysis sized, and the state that produced it.
/// </summary>
public readonly struct RangeMaximum {
    internal RangeMaximum(double value, ChestState state, double? design) {
        this.value = value;
        this.state = state;
        this.design = design;
    }

    /// <summary>The largest value found.</summary>
    public double value { get; }

    /// <summary>The state of the analysed model's chests that produced <see cref="value"/>.</summary>
    internal ChestState state { get; }

    /// <summary>
    /// The design value, or <see langword="null"/> if the base scenario was not sized yet. At least the value of the base scenario and
    /// at most <see cref="value"/>.
    /// </summary>
    public double? design { get; }
}

/// <summary>
/// An immutable snapshot of the sizing of the range analysis (Stage B): the largest recipes per second of every row, and the largest
/// flows of the tables and links, over the states analysed so far. The values are lower bounds of the true maxima ("worst case found"). Each
/// maximum also carries its design value.
/// </summary>
public sealed class RangeSizing {
    private readonly RangeModel model;
    private readonly SizingMaxima all;
    private readonly SizingMaxima design;

    internal RangeSizing(RangeModel model, SizingAccumulator data, bool isFinished) {
        this.model = model;
        this.isFinished = isFinished;
        stateCount = data.stateCount;
        all = data.all.Copy();
        design = data.design; // Never modified: the accumulator replaces it.
        designComplete = data.designComplete;
        designFromShares = data.designFromShares;
        hasDesignValues = model.chests.Length > 1 || model.chests.Any(c => c.hasExcess);
    }

    /// <summary><see langword="true"/> if the search finished; otherwise the maxima may still grow.</summary>
    public bool isFinished { get; private set; }

    /// <summary>
    /// <see langword="true"/> if the design values can differ from the nominal values: there are several chests, or a chest has a
    /// full-load speed below 100%.
    /// </summary>
    public bool hasDesignValues { get; }

    /// <summary>
    /// <see langword="true"/> if the design values are exact: the base scenario, each chest alone at its maximum, and the shares of the chests
    /// were computed. If the search finished and this is <see langword="false"/>, some of the scenarios with a chest alone at its maximum
    /// deadlock.
    /// </summary>
    public bool designComplete { get; }

    /// <summary>
    /// <see langword="false"/> if the plan with all chests at their maximum could not be balanced, so the design values use the plans of the
    /// chests alone at their maximum without removing what they need only because the other chests are full.
    /// </summary>
    public bool designFromShares { get; }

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
        double?[] capacities = new double?[all.columnMax.Length];

        for (int column = 0; column < capacities.Length; column++) {
            capacities[column] = all.columnState[column] != null ? all.columnMax[column] : null;
        }

        return capacities;
    }

    /// <summary>Returns the largest recipes per second of a recipe row, or <see langword="null"/> if the row was not analysed.</summary>
    public RangeMaximum? RecipesPerSecond(RecipeRow row) {
        int column = model.flowLayout?.Column(row) ?? -1;

        return column < 0 ? null : ColumnMaximum(column);
    }

    /// <summary>Returns the largest recipes per second of a column, or <see langword="null"/> if no state was sized.</summary>
    internal RangeMaximum? ColumnMaximum(int column) => Maximum(m => (m.columnMax, m.columnState), column);

    /// <summary>
    /// Returns the largest production minus consumption of a goods in the flow of a table, or <see langword="null"/>.
    /// </summary>
    /// <param name="table">The table.</param>
    /// <param name="goods">The goods.</param>
    /// <param name="summary"><see langword="true"/> for the summary of the table, which subtracts the amount of the goods' link (the requested
    /// amount of a desired product), like the sheet does.</param>
    public RangeMaximum? TableProduction(ProductionTable table, IObjectWithQuality<Goods> goods, bool summary) {
        int entry = model.flowLayout?.Entry(table, goods) ?? -1;

        return entry < 0 ? null : summary ? Maximum(m => (m.surplusMax, m.surplusState), entry) : Maximum(m => (m.productionMax, m.productionState), entry);
    }

    /// <summary>Returns the largest consumption minus production of a goods in the flow of a table, or <see langword="null"/>.</summary>
    public RangeMaximum? TableConsumption(ProductionTable table, IObjectWithQuality<Goods> goods) {
        int entry = model.flowLayout?.Entry(table, goods) ?? -1;

        return entry < 0 ? null : Maximum(m => (m.consumptionMax, m.consumptionState), entry);
    }

    /// <summary>Returns the largest production of the goods of a link by the rows that use the link, or <see langword="null"/>.</summary>
    public RangeMaximum? LinkProduction(IProductionLink link) {
        int row = model.RowOf(link);

        return row < 0 ? null : Maximum(m => (m.linkMax, m.linkState), row);
    }

    /// <summary>
    /// Creates the scenario of the state that produced a maximum, for the scenario view.
    /// </summary>
    public ChestScenario CreateScenario(RangeMaximum maximum) => RangeAnalysis.CreateScenario(model, maximum.state, []);

    /// <summary>Returns the maximum of one quantity, with its design value, from the arrays that <paramref name="select"/> picks.</summary>
    private RangeMaximum? Maximum(Func<SizingMaxima, (double[] values, ChestState?[] states)> select, int index) {
        var (values, states) = select(all);
        var (designValues, designStates) = select(design);

        if (states[index] is not ChestState state) {
            return null;
        }

        return new RangeMaximum(values[index], state, designStates[index] != null ? designValues[index] : null);
    }
}

/// <summary>
/// The largest recipes per second of every column, and the largest flows of the tables and links, over a set of sized states, with the states
/// that produced them.
/// </summary>
internal sealed class SizingMaxima {
    public SizingMaxima(int columns, int entries, int rows) {
        columnMax = new double[columns];
        columnState = new ChestState?[columns];
        productionMax = new double[entries];
        productionState = new ChestState?[entries];
        surplusMax = new double[entries];
        surplusState = new ChestState?[entries];
        consumptionMax = new double[entries];
        consumptionState = new ChestState?[entries];
        linkMax = new double[rows];
        linkState = new ChestState?[rows];
    }

    public double[] columnMax { get; private init; }
    public ChestState?[] columnState { get; private init; }
    public double[] productionMax { get; private init; }
    public ChestState?[] productionState { get; private init; }
    public double[] surplusMax { get; private init; }
    public ChestState?[] surplusState { get; private init; }
    public double[] consumptionMax { get; private init; }
    public ChestState?[] consumptionState { get; private init; }
    public double[] linkMax { get; private init; }
    public ChestState?[] linkState { get; private init; }

    /// <summary>Returns a copy that does not change when this one does.</summary>
    public SizingMaxima Copy() => new(0, 0, 0) {
        columnMax = [.. columnMax],
        columnState = [.. columnState],
        productionMax = [.. productionMax],
        productionState = [.. productionState],
        surplusMax = [.. surplusMax],
        surplusState = [.. surplusState],
        consumptionMax = [.. consumptionMax],
        consumptionState = [.. consumptionState],
        linkMax = [.. linkMax],
        linkState = [.. linkState],
    };

    /// <summary>
    /// Records the values of one state. Returns <see langword="true"/> if it raised the maximum of a column.
    /// </summary>
    /// <param name="flows">The flow of each entry of the flow layout.</param>
    /// <param name="linkAmounts">The amount of the link of each entry in this state.</param>
    /// <param name="production">The production of each row.</param>
    public bool Record(ChestState state, double[] recipesPerSecond, double[] flows, double[] linkAmounts, double[] production, RangeModel model) {
        bool improved = false;

        for (int column = 0; column < recipesPerSecond.Length; column++) {
            improved |= Update(columnMax, columnState, column, recipesPerSecond[column], state);
        }

        for (int entry = 0; entry < flows.Length; entry++) {
            _ = Update(productionMax, productionState, entry, flows[entry], state);
            _ = Update(surplusMax, surplusState, entry, flows[entry] - linkAmounts[entry], state);
            _ = Update(consumptionMax, consumptionState, entry, -flows[entry], state);
        }

        for (int row = 0; row < production.Length; row++) {
            if (model.rowKinds[row] != RangeRowKind.Free) {
                _ = Update(linkMax, linkState, row, production[row], state);
            }
        }

        return improved;
    }

    /// <summary>
    /// Returns, for each quantity that both have, the smaller of the two values, with the state of <paramref name="first"/>.
    /// </summary>
    public static SizingMaxima Min(SizingMaxima first, SizingMaxima second) {
        SizingMaxima result = first.Copy();

        foreach (var ((values, states), (otherValues, otherStates)) in result.Arrays().Zip(second.Arrays())) {
            for (int index = 0; index < values.Length; index++) {
                if (otherStates[index] == null) {
                    states[index] = null;
                }
                else if (states[index] != null) {
                    values[index] = Math.Min(values[index], otherValues[index]);
                }
            }
        }

        return result;
    }

    /// <summary>Raises each value to the value of <paramref name="other"/> where that is larger, with its state.</summary>
    public void Raise(SizingMaxima other) {
        foreach (var ((values, states), (otherValues, otherStates)) in Arrays().Zip(other.Arrays())) {
            for (int index = 0; index < values.Length; index++) {
                if (otherStates[index] is ChestState state) {
                    _ = Update(values, states, index, otherValues[index], state);
                }
            }
        }
    }

    private IEnumerable<(double[] values, ChestState?[] states)> Arrays() {
        yield return (columnMax, columnState);
        yield return (productionMax, productionState);
        yield return (surplusMax, surplusState);
        yield return (consumptionMax, consumptionState);
        yield return (linkMax, linkState);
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

/// <summary>
/// Collects the maxima of Stage B on its background thread, over all sized states, and the design values. <see cref="RangeSizing"/>
/// takes immutable snapshots of it.
/// </summary>
/// <remarks>
/// The design value of a quantity is max(base, maxᵢ min(cleanᵢ, aloneᵢ)): base is its value in the base scenario, aloneᵢ in the scenario with
/// chest i alone at its maximum, and cleanᵢ in the plan with all chests at their maximum without the shares of the other chests, that is, the
/// plan of chest i alone without what it needs only because the other chests are full. The share of chest j is Δⱼ times the derivative of the
/// plan with all chests at their maximum with respect to the amount of j.
/// </remarks>
internal sealed class SizingAccumulator {
    private readonly RangeModel model;
    private readonly double[] flows;
    private readonly double[] linkAmounts;
    private readonly ChestState baseState;
    private readonly ChestState[] aloneStates;
    private readonly Dictionary<ChestState, int> aloneIndex = [];
    private readonly SizingMaxima?[] aloneValues;
    private SizingMaxima? baseValues;
    private SizingMaxima?[]? cleanValues;
    private bool sharesComputed;

    public SizingAccumulator(RangeModel model) {
        this.model = model;
        int n = model.chests.Length;
        int entries = model.flowLayout?.entryCount ?? 0;
        all = Empty();
        design = Empty();
        flows = new double[entries];
        linkAmounts = new double[entries];
        baseState = model.Normalise(ChestState.AllRequesting(n));
        aloneStates = new ChestState[n];
        aloneValues = new SizingMaxima?[n];

        for (int i = 0; i < n; i++) {
            aloneStates[i] = model.Normalise(ChestState.AllFull(n).WithAtMax(i));
            aloneIndex[aloneStates[i]] = i;
        }
    }

    /// <summary>The maxima over all sized states.</summary>
    public SizingMaxima all { get; }

    /// <summary>The design values known so far. Replaced, never modified, when they change.</summary>
    public SizingMaxima design { get; private set; }

    /// <summary>
    /// <see langword="true"/> if the base scenario, each chest alone at its maximum, and the shares of the chests (successfully or not) were
    /// computed.
    /// </summary>
    public bool designComplete => baseValues != null && sharesComputed && Array.TrueForAll(aloneValues, values => values != null);

    /// <summary>
    /// <see langword="false"/> if the shares of the chests could not be computed (the plan with all chests at their maximum is not balanced).
    /// </summary>
    public bool designFromShares => !sharesComputed || cleanValues != null;

    /// <summary>The states that produced the maxima of the columns, over all sized states.</summary>
    public ChestState?[] columnState => all.columnState;

    public int stateCount { get; private set; }

    /// <summary>The states with one chest alone at its maximum (the scenarios of the design values), in the order of the chests.</summary>
    public IReadOnlyList<ChestState> designStates => aloneStates;

    /// <summary>
    /// Records the solution of a balanced state. Returns <see langword="true"/> if it raised the maximum of a column over all states.
    /// </summary>
    public bool Record(ChestState state, double[] chestAmounts, double[] recipesPerSecond) {
        stateCount++;
        double[] production = Evaluate(chestAmounts, recipesPerSecond);
        bool improved = all.Record(state, recipesPerSecond, flows, linkAmounts, production, model);
        bool isBase = state.Equals(baseState);

        if (isBase || aloneIndex.ContainsKey(state)) {
            SizingMaxima values = Empty();
            _ = values.Record(state, recipesPerSecond, flows, linkAmounts, production, model);

            if (isBase) {
                baseValues = values;
            }

            if (aloneIndex.TryGetValue(state, out int chest)) {
                aloneValues[chest] = values;
            }

            UpdateDesign();
        }

        return improved;
    }

    /// <summary>
    /// Records the shares of the chests in the plan with all chests at their maximum, or that they could not be computed.
    /// </summary>
    /// <param name="plan">The recipes per second of the plan with all chests at their maximum, or <see langword="null"/>.</param>
    /// <param name="shares">For each chest, its share of each column, or <see langword="null"/>.</param>
    public void RecordShares(double[]? plan, double[][]? shares) {
        sharesComputed = true;

        if (plan != null && shares != null) {
            double[] others = new double[plan.Length];
            cleanValues = new SizingMaxima?[aloneStates.Length];

            for (int i = 0; i < aloneStates.Length; i++) {
                for (int column = 0; column < plan.Length; column++) {
                    double sum = 0;

                    for (int j = 0; j < shares.Length; j++) {
                        if (j != i) {
                            sum += shares[j][column];
                        }
                    }

                    others[column] = plan[column] - sum;
                }

                double[] chestAmounts = model.ChestAmounts(aloneStates[i]);
                double[] production = Evaluate(chestAmounts, others);
                SizingMaxima values = Empty();
                _ = values.Record(aloneStates[i], others, flows, linkAmounts, production, model);
                cleanValues[i] = values;
            }
        }

        UpdateDesign();
    }

    /// <summary>
    /// Recomputes the design values from what is known: the base scenario, raised by each chest alone at its maximum once the shares are known.
    /// </summary>
    private void UpdateDesign() {
        if (baseValues == null) {
            return;
        }

        SizingMaxima result = baseValues.Copy();

        for (int i = 0; i < aloneValues.Length && sharesComputed; i++) {
            if (aloneValues[i] is SizingMaxima alone) {
                result.Raise(cleanValues?[i] is SizingMaxima clean ? SizingMaxima.Min(clean, alone) : alone);
            }
        }

        design = result;
    }

    private SizingMaxima Empty() => new(model.columnCount, model.flowLayout?.entryCount ?? 0, model.rowCount);

    /// <summary>
    /// Computes the flows and the link amounts of the flow layout into <see cref="flows"/> and <see cref="linkAmounts"/>, and returns the
    /// production of each row.
    /// </summary>
    private double[] Evaluate(double[] chestAmounts, double[] recipesPerSecond) {
        if (model.flowLayout is RangeFlowLayout layout) {
            layout.Evaluate(recipesPerSecond, flows);

            for (int entry = 0; entry < flows.Length; entry++) {
                var (chest, amount) = layout.entryLinkAmounts[entry];
                linkAmounts[entry] = chest >= 0 ? chestAmounts[chest] : amount;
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

        return production;
    }
}
