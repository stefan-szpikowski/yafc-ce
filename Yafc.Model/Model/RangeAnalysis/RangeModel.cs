using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

/// <summary>
/// How a row of the range analysis constrains the production minus the consumption of its goods.
/// </summary>
internal enum RangeRowKind {
    /// <summary>The row does not constrain the solution (the link has no producer or no consumer).</summary>
    Free,
    /// <summary><see cref="LinkAlgorithm.Match"/>: production minus consumption equals the amount.</summary>
    Equal,
    /// <summary><see cref="LinkAlgorithm.AllowOverProduction"/>: production minus consumption is at least the amount.</summary>
    AtLeast,
    /// <summary><see cref="LinkAlgorithm.AllowOverConsumption"/>: production minus consumption is at most the amount.</summary>
    AtMost,
}

/// <summary>
/// A desired product of the root table whose amount depends on its output chest: <see cref="min"/> when the chest is full,
/// <see cref="fullLoad"/> when it is requesting, and <see cref="max"/> when it is alone at its maximum, with all other chests full.
/// </summary>
/// <param name="row">The row of the desired product's link.</param>
/// <param name="link">The desired product, or <see langword="null"/> in models that are not built from a sheet (tests).</param>
internal sealed record RangeChest(int row, double min, double max, ProductionLink? link) {
    /// <summary>
    /// The full-load amount: the amount of a requesting chest, from <see cref="min"/> to <see cref="max"/> (by default <see cref="max"/>, a
    /// full-load speed of 100%).
    /// </summary>
    public double fullLoad { get; init; } = max;

    public double delta => max - min;

    /// <summary>The full-load speed: the share of the range that a requesting chest gets, from 0 to 1.</summary>
    public double fullLoadShare => (fullLoad - min) / delta;

    /// <summary>
    /// <see langword="true"/> if the chest can be put at its maximum above its full-load amount; otherwise "at its maximum" is the same as
    /// "requesting".
    /// </summary>
    public bool hasExcess => fullLoad < max;

    /// <summary>
    /// The largest amount that the chest takes while it is not full, if the factory cannot avoid a surplus: its overproduction limit, or else
    /// <see cref="max"/>. At least <see cref="max"/>.
    /// </summary>
    public double surplusLimit { get; init; } = max;

    /// <summary>
    /// <see langword="true"/> if a requesting chest takes more than its full-load amount when the factory cannot avoid it: below a full-load speed of
    /// 100%, or with an overproduction limit.
    /// </summary>
    public bool takesSurplus => surplusLimit > fullLoad;
}

/// <summary>
/// One link that a solution of the range analysis cannot balance.
/// </summary>
/// <param name="row">The row of the link.</param>
/// <param name="amount">The imbalance in the link's units per second: positive for production that nothing can consume (surplus), negative for
/// consumption that nothing can supply (shortage).</param>
/// <param name="throughput">The production plus the consumption of the row in the solution, in the link's units per second: the scale of the
/// rounding errors of the row.</param>
internal readonly record struct RangeRowImbalance(int row, double amount, double throughput);

/// <summary>
/// The linear program of one sheet, as the range analysis sees it: the rows of the links with their constant amounts, the columns of
/// the recipes with their limits, and the chests, whose rows change between the states. Everything is copied, so the analysis can run on a
/// background thread without touching the sheet.
/// </summary>
/// <remarks>
/// A state deadlocks when its smallest total imbalance Φ (the sum over the rows, each in its own units) is above <see cref="threshold"/>.
/// The threshold only separates real imbalances from the rounding errors of the solvers: <see cref="Create"/> sets it to
/// <see cref="NoiseShare"/> of <see cref="amountScale"/>, so it scales with the amounts of the sheet, like the imbalances and the rounding errors.
/// </remarks>
internal sealed class RangeModel {
    /// <summary>
    /// The threshold of a sheet as a share of its <see cref="amountScale"/>. On the sample sheets, at 0.001 to 1000 times their amounts, the
    /// rounding errors of the solvers stayed below 6e-11 of the amounts, and the smallest real imbalance was 3.5e-9 of them.
    /// </summary>
    public const double NoiseShare = 1e-9;
    /// <summary>
    /// The sum of the amounts in the linear programs of the analysis (see <see cref="solverFactor"/>). GLOP's tolerances are absolute: with
    /// tiny amounts it reported a real imbalance as 0, with this scale it did not.
    /// </summary>
    public const double SolverAmountSum = 100;

    /// <param name="columnNames">The name of each column, for the solver's logs.</param>
    /// <param name="columnLimits">For each column, <see langword="null"/>, or the largest number of recipe runs per second (a row with fixed
    /// buildings).</param>
    /// <param name="rowNames">The name of each row, for the solver's logs.</param>
    /// <param name="rowKinds">How each row constrains the solution.</param>
    /// <param name="rowAmounts">The amount of each row that is not a chest.</param>
    /// <param name="columnEntries">For each column, the non-zero coefficients (row, production minus consumption of one recipe run).</param>
    /// <param name="chests">The chests. Each chest has its own row, and <see cref="RangeChest.delta"/> is above 0.</param>
    /// <param name="threshold">The largest total imbalance that is not a deadlock, per second.</param>
    /// <param name="rowLinks">The link of each row, for the messages and the scenario view; <see langword="null"/> in tests.</param>
    /// <param name="rowSurplusLimits">For each row, NaN, or the largest production minus consumption of an exact row that is not a chest, if the
    /// factory cannot avoid a surplus (an overproduction limit); <see langword="null"/> for none.</param>
    public RangeModel(string[] columnNames, double?[] columnLimits, string[] rowNames, RangeRowKind[] rowKinds, double[] rowAmounts,
        (int row, double amount)[][] columnEntries, RangeChest[] chests, double threshold, IProductionLink?[]? rowLinks = null,
        double[]? rowSurplusLimits = null) {

        this.columnNames = columnNames;
        this.columnLimits = columnLimits;
        this.rowNames = rowNames;
        this.rowKinds = rowKinds;
        this.rowAmounts = rowAmounts;
        this.columnEntries = columnEntries;
        this.chests = chests;
        this.threshold = threshold;
        this.rowLinks = rowLinks ?? new IProductionLink?[rowNames.Length];
        amountScale = AmountScale(rowKinds, rowAmounts, chests);
        chestOfRow = new int[rowNames.Length];
        Array.Fill(chestOfRow, -1);
        isHomogeneous = true;

        for (int i = 0; i < chests.Length; i++) {
            if (rowKinds[chests[i].row] == RangeRowKind.Free || chests[i].delta <= 0 || chestOfRow[chests[i].row] >= 0) {
                throw new ArgumentException("Each chest needs its own constrained row and a positive range.", nameof(chests));
            }

            if (!(chests[i].fullLoad >= chests[i].min && chests[i].fullLoad <= chests[i].max)) {
                throw new ArgumentException("The full-load amount of a chest must be within its range.", nameof(chests));
            }

            if (!(chests[i].surplusLimit >= chests[i].max)) {
                throw new ArgumentException("The surplus limit of a chest must be at least its maximum.", nameof(chests));
            }

            chestOfRow[chests[i].row] = i;
            // The homogeneous copy solves the states with one chest at its maximum with exact amounts, which is not that state of the model if
            // the chest may take more.
            isHomogeneous &= chests[i].min == 0 && chests[i].surplusLimit == chests[i].max;
        }

        this.rowSurplusLimits = new double[rowNames.Length];
        Array.Fill(this.rowSurplusLimits, double.NaN);
        List<int> surplusRows = [];

        for (int row = 0; row < rowNames.Length; row++) {
            if (rowSurplusLimits?[row] is double limit && !double.IsNaN(limit)) {
                if (rowKinds[row] != RangeRowKind.Equal || chestOfRow[row] >= 0 || !(limit > rowAmounts[row])) {
                    throw new ArgumentException("A surplus limit needs an exact row that is not a chest, above its amount.", nameof(rowSurplusLimits));
                }

                this.rowSurplusLimits[row] = limit;
                surplusRows.Add(row);
            }

            isHomogeneous &= rowKinds[row] == RangeRowKind.Free || chestOfRow[row] >= 0 || (rowAmounts[row] == 0 && double.IsNaN(this.rowSurplusLimits[row]));
        }

        this.surplusRows = [.. surplusRows];
        stateRows = [.. chests.Select(c => c.row), .. surplusRows];

        foreach (double? limit in columnLimits) {
            isHomogeneous &= limit == null;
        }

        rowOfLink = [];

        for (int row = 0; row < this.rowLinks.Length; row++) {
            if (this.rowLinks[row] is IProductionLink link) {
                rowOfLink[link] = row;
            }
        }

        columnCosts = new double[columnNames.Length];
        rowCosts = new double[rowNames.Length];
        Array.Fill(rowCosts, 1);
        List<SolverModel.Coefficient> coefficients = [];

        for (int column = 0; column < columnEntries.Length; column++) {
            foreach (var (row, amount) in columnEntries[column]) {
                coefficients.Add(new SolverModel.Coefficient(row, column, (float)amount));
            }
        }

        solverCoefficients = [.. coefficients];
        // Both read columnCosts, which is set after the constructor.
        surplusValues = new Lazy<double[]>(ComputeSurplusValues);
        surplusColumnCosts = new Lazy<double[]>(ComputeSurplusColumnCosts);
    }

    /// <summary>
    /// The discount δ of a voluntary surplus: a requesting chest with an overproduction limit takes more than it asks for when making the surplus
    /// costs less than 1 − δ of the usual cost of its goods in this sheet. The margin keeps the factory from building for a small saving, and
    /// from taking a surplus at a tie.
    /// </summary>
    public const double SurplusDiscount = 0.2;

    /// <summary>The cost of each column per recipe run per second: the objective of the normal solve, which Stage B uses.</summary>
    public double[] columnCosts { get; init; }

    /// <summary>The recipe row of each column, or <see langword="null"/> in a model built by hand (tests).</summary>
    public ISolverRow?[]? columnRows { get; init; }

    private readonly Lazy<double[]> surplusValues;
    private readonly Lazy<double[]> surplusColumnCosts;

    /// <summary>
    /// For each chest, the value of one unit of a voluntary surplus, or NaN if the chest takes a surplus only when the factory cannot avoid it.
    /// A chest with an overproduction limit that is not full stores what it gets above its amount, so the surplus spares the factory that much
    /// production later, while the chest is full instead of requesting. One unit is therefore worth what one unit of the chest's usual amount costs
    /// in the base scenario: the cost of the plan with the chest requesting, minus the cost with the chest full, divided by the difference of the
    /// amounts (with the chest at its maximum instead if its full-load amount is its minimum). The value is that, less <see cref="SurplusDiscount"/>.
    /// A chest gets no value if the difference is not positive or if a plan of the base scenario is not balanced. Computed once, when first needed
    /// (thread-safe).
    /// </summary>
    public double[] chestSurplusValues => surplusValues.Value;

    /// <summary>
    /// The objective of the states with a voluntary surplus (<see cref="SurplusLimits"/>): <see cref="columnCosts"/> minus the value
    /// (<see cref="chestSurplusValues"/>) of what each column puts into the chests. Where a chest takes an exact amount, this only adds a constant.
    /// </summary>
    public double[] valuedColumnCosts => surplusColumnCosts.Value;

    private double[] ComputeSurplusValues() {
        double[] values = new double[chests.Length];
        Array.Fill(values, double.NaN);

        if (!chests.Any(c => c.surplusLimit > c.max)) {
            return values;
        }

        using CostLp lp = new(this);
        double[] baseAmounts = ChestAmounts(ChestState.AllRequesting(chests.Length));

        if (PlanCost(lp, baseAmounts) is not double baseCost) {
            return values;
        }

        for (int i = 0; i < chests.Length; i++) {
            RangeChest chest = chests[i];

            if (!(chest.surplusLimit > chest.max) || rowKinds[chest.row] != RangeRowKind.Equal) {
                continue;
            }

            double usual = chest.fullLoad > chest.min ? chest.fullLoad : chest.max;
            double[] amounts = (double[])baseAmounts.Clone();
            amounts[i] = usual;
            double? usualCost = usual == chest.fullLoad ? baseCost : PlanCost(lp, amounts);
            amounts[i] = chest.min;

            if (usualCost is double high && PlanCost(lp, amounts) is double low) {
                double value = (1 - SurplusDiscount) * (high - low) / (usual - chest.min);

                if (value > 0) {
                    values[i] = value;
                }
            }
        }

        return values;
    }

    /// <summary>Returns the cost of the cheapest plan with exact amounts, or <see langword="null"/> if it is not balanced.</summary>
    private double? PlanCost(CostLp lp, double[] chestAmounts) {
        if (lp.Solve(chestAmounts) is not double[] plan || Imbalance(plan, chestAmounts, null, false) > threshold) {
            return null;
        }

        double cost = 0;

        for (int column = 0; column < columnCount; column++) {
            cost += columnCosts[column] * plan[column];
        }

        return cost;
    }

    private double[] ComputeSurplusColumnCosts() {
        double[] costs = [.. columnCosts];
        double[] values = chestSurplusValues;

        for (int column = 0; column < columnCount; column++) {
            foreach (var (row, amount) in columnEntries[column]) {
                if (chestOfRow[row] is int chest and >= 0 && double.IsFinite(values[chest])) {
                    costs[column] -= values[chest] * amount;
                }
            }
        }

        return costs;
    }

    /// <summary>
    /// The cost of one unit of each row's goods. Among the descriptions of a deadlock with the smallest imbalance, the banner shows the cheapest
    /// one.
    /// </summary>
    public double[] rowCosts { get; init; }

    /// <summary>
    /// The entries of the constraint matrix, one for each row and column, in the order of <see cref="SolverModel.coefficients"/>, also on the
    /// free rows, so that Stage B can build the normal linear program exactly (the nominal state is solved like the normal solve).
    /// By default, the <see cref="columnEntries"/>.
    /// </summary>
    public SolverModel.Coefficient[] solverCoefficients { get; init; }

    /// <summary>How the flows that the sheet shows depend on the columns, or <see langword="null"/> in models that are not built from a sheet.</summary>
    public RangeFlowLayout? flowLayout { get; init; }

    public string[] columnNames { get; }
    public double?[] columnLimits { get; }
    public string[] rowNames { get; }
    public RangeRowKind[] rowKinds { get; }
    public double[] rowAmounts { get; }
    public (int row, double amount)[][] columnEntries { get; }
    public RangeChest[] chests { get; }
    public double threshold { get; }
    /// <summary>The sum of the absolute amounts of the rows, with the chests at their maximum, per second: the scale of the sheet's numbers.</summary>
    public double amountScale { get; }
    /// <summary>
    /// The linear programs of the analysis (except the normal one) solve for this factor times the rates, so that their amounts add up to
    /// <see cref="SolverAmountSum"/>.
    /// </summary>
    public double solverFactor => amountScale > 0 ? SolverAmountSum / amountScale : 1;
    /// <summary>The link of each row. The analysis only reads its goods, which never change.</summary>
    public IProductionLink?[] rowLinks { get; }

    /// <summary>For each row, the index of its chest, or -1.</summary>
    public int[] chestOfRow { get; }

    /// <summary>
    /// For each row, NaN, or the largest production minus consumption of an exact row that is not a chest, if the factory cannot avoid a surplus
    /// (the overproduction limit of a desired product with a fixed amount). Like the surplus of a chest, it is allowed only in the states solved
    /// with the limits (<see cref="ChestLimits"/>), and never in the homogeneous copy.
    /// </summary>
    public double[] rowSurplusLimits { get; }

    /// <summary>The rows that are not chests, with a surplus limit (<see cref="rowSurplusLimits"/>).</summary>
    public int[] surplusRows { get; }

    /// <summary>
    /// The rows whose bounds depend on the state: the rows of the chests, in the order of <see cref="chests"/>, then the <see cref="surplusRows"/>.
    /// </summary>
    public int[] stateRows { get; }

    private readonly Dictionary<IProductionLink, int> rowOfLink;

    /// <summary>Returns the row of a link, or -1.</summary>
    public int RowOf(IProductionLink link) => rowOfLink.TryGetValue(link, out int row) ? row : -1;

    /// <summary>
    /// <see langword="true"/> if every row that is not a chest has the amount 0, no column has a limit, and every chest has the minimum 0.
    /// Then the imbalance of every state is at most the sum of the imbalances of the states in which one chest requests.
    /// </summary>
    public bool isHomogeneous { get; }

    public int columnCount => columnNames.Length;
    public int rowCount => rowNames.Length;

    /// <summary>
    /// Returns the bounds of production minus consumption of a row of the given kind and amount.
    /// </summary>
    public static (double min, double max) Bounds(RangeRowKind kind, double amount) => kind switch {
        RangeRowKind.Equal => (amount, amount),
        RangeRowKind.AtLeast => (amount, double.PositiveInfinity),
        RangeRowKind.AtMost => (double.NegativeInfinity, amount),
        _ => (double.NegativeInfinity, double.PositiveInfinity),
    };

    /// <summary>
    /// Returns the chest amounts of a state.
    /// </summary>
    public double[] ChestAmounts(ChestState state) {
        double[] amounts = new double[chests.Length];

        for (int i = 0; i < chests.Length; i++) {
            amounts[i] = i == state.atMax ? chests[i].max : state.IsRequesting(i) ? chests[i].fullLoad : chests[i].min;
        }

        return amounts;
    }

    /// <summary>
    /// Returns the amounts of the chests in a state that the summaries of the tables subtract from the flows (like
    /// <see cref="ProductionTable.SummaryAmount"/>): the <see cref="ChestAmounts"/>, but the maximum of a requesting chest that allows
    /// overproduction, so that only an overproduction above its maximum is an extra product.
    /// </summary>
    public double[] SummaryAmounts(ChestState state) {
        double[] amounts = ChestAmounts(state);

        for (int i = 0; i < chests.Length; i++) {
            if (state.IsRequesting(i) && rowKinds[chests[i].row] == RangeRowKind.AtLeast) {
                amounts[i] = chests[i].max;
            }
        }

        return amounts;
    }

    /// <summary>
    /// Returns the state without its chest at the maximum if that chest has no excess (then its maximum is its full-load amount), so that states
    /// with the same amounts are equal.
    /// </summary>
    public ChestState Normalise(ChestState state) => state.atMax >= 0 && !chests[state.atMax].hasExcess ? state.WithAtMax(-1) : state;

    /// <summary>
    /// Returns the largest amount that each chest takes in a state, or <see langword="null"/> if every chest and every row takes exactly its
    /// amount. A requesting chest that is not full accepts more than it asks for, up to its <see cref="RangeChest.surplusLimit"/>: a surplus that
    /// the factory cannot avoid is not a deadlock. A full chest takes exactly its minimum. Without overproduction limits, a chest whose full-load
    /// amount is its maximum takes exactly its amount, so at a full-load speed of 100% nothing changes. If the model has
    /// <see cref="surplusRows"/>, the result is never <see langword="null"/>, because those rows take their surplus with the limits too.
    /// </summary>
    public double[]? ChestLimits(ChestState state) {
        double[]? limits = null;

        for (int i = 0; i < chests.Length; i++) {
            if (state.IsRequesting(i) && chests[i].takesSurplus && rowKinds[chests[i].row] == RangeRowKind.Equal) {
                limits ??= ChestAmounts(state);
                limits[i] = chests[i].surplusLimit;
            }
        }

        if (limits == null && surplusRows.Length > 0) {
            limits = ChestAmounts(state);
        }

        return limits;
    }

    /// <summary>
    /// Returns the largest amount that each chest takes in a state as a voluntary surplus, or <see langword="null"/> if no chest takes one: a
    /// requesting chest with a value (<see cref="chestSurplusValues"/>) takes up to its overproduction limit, every other chest exactly its amount.
    /// The base scenario (all chests requesting their full-load amounts) has no voluntary surplus, so the nominal plan is the plan with the exact
    /// amounts. The states with these limits are solved with <see cref="valuedColumnCosts"/>, and the <see cref="surplusRows"/> keep their
    /// amounts (pass <c>surplusRows: false</c> to <see cref="RowBounds"/>).
    /// </summary>
    public double[]? SurplusLimits(ChestState state) {
        if (state.atMax < 0 && state.requestingCount == state.count) {
            return null;
        }

        double[]? limits = null;

        for (int i = 0; i < chests.Length; i++) {
            if (state.IsRequesting(i) && double.IsFinite(chestSurplusValues[i])) {
                limits ??= ChestAmounts(state);
                limits[i] = chests[i].surplusLimit;
            }
        }

        return limits;
    }

    /// <summary>
    /// Returns the bounds of production minus consumption of a row in a state of the real model, or of its homogeneous copy.
    /// </summary>
    /// <param name="chestLimits">The largest amounts of the chests (<see cref="ChestLimits"/> or <see cref="SurplusLimits"/>), or
    /// <see langword="null"/> for exact amounts.</param>
    /// <param name="surplusRows">With <paramref name="chestLimits"/>, whether the <see cref="surplusRows"/> take a surplus up to their limits too
    /// (<see langword="false"/> with <see cref="SurplusLimits"/>).</param>
    public (double min, double max) RowBounds(int row, double[] chestAmounts, double[]? chestLimits, bool homogeneousCopy, bool surplusRows = true) {
        var (min, max) = Bounds(rowKinds[row], RowAmount(row, chestAmounts, homogeneousCopy));
        int chest = chestOfRow[row];

        if (chestLimits != null && rowKinds[row] == RangeRowKind.Equal) {
            // The homogeneous copy has the amount 0 on the rows that are not chests, so it has no surplus limits there.
            double limit = chest >= 0 ? chestLimits[chest] : homogeneousCopy || !surplusRows ? double.NaN : rowSurplusLimits[row];

            if (limit > max) {
                max = limit;
            }
        }

        return (min, max);
    }

    /// <summary>
    /// Returns the amount of each row in a state of the real model, or of its homogeneous copy (the rows that are not chests have the
    /// amount 0).
    /// </summary>
    public double RowAmount(int row, double[] chestAmounts, bool homogeneousCopy) {
        int chest = chestOfRow[row];

        if (chest >= 0) {
            return chestAmounts[chest];
        }

        return homogeneousCopy ? 0 : rowAmounts[row];
    }

    /// <summary>
    /// Returns the upper bound of a column in the real model or in its homogeneous copy (where the columns with a limit are removed).
    /// </summary>
    public double ColumnUpperBound(int column, bool homogeneousCopy) => columnLimits[column] switch {
        null => double.PositiveInfinity,
        double limit => homogeneousCopy ? 0 : limit,
    };

    /// <summary>
    /// Returns the sum of the absolute amounts of the constrained rows, with the chests at their maximum.
    /// </summary>
    private static double AmountScale(RangeRowKind[] rowKinds, double[] rowAmounts, RangeChest[] chests) {
        double sum = 0;

        foreach (RangeChest chest in chests) {
            sum += chest.max;
        }

        for (int row = 0; row < rowKinds.Length; row++) {
            if (rowKinds[row] != RangeRowKind.Free && Array.FindIndex(chests, c => c.row == row) < 0) {
                sum += Math.Abs(rowAmounts[row]);
            }
        }

        return sum;
    }

    /// <summary>
    /// Computes the total imbalance of an explicit solution directly, without relying on the tolerances of the solver.
    /// </summary>
    /// <param name="recipesPerSecond">The solution. It must be within the bounds of the columns.</param>
    /// <param name="chestAmounts">The chest amounts of the state.</param>
    /// <param name="chestLimits">The largest amounts of the chests (<see cref="ChestLimits"/> or <see cref="SurplusLimits"/>), or
    /// <see langword="null"/> for exact amounts.</param>
    /// <param name="homogeneousCopy">Measure against the homogeneous copy instead of the real model.</param>
    /// <param name="imbalances">If not <see langword="null"/>, receives the rows that are not balanced.</param>
    /// <param name="surplusRows">See <see cref="RowBounds"/>.</param>
    public double Imbalance(double[] recipesPerSecond, double[] chestAmounts, double[]? chestLimits, bool homogeneousCopy,
        List<RangeRowImbalance>? imbalances = null, bool surplusRows = true) {

        double[] rowSums = new double[rowCount];
        double[]? throughputs = imbalances == null ? null : new double[rowCount];

        for (int column = 0; column < columnCount; column++) {
            double value = recipesPerSecond[column];

            if (value == 0) {
                continue;
            }

            foreach (var (row, amount) in columnEntries[column]) {
                rowSums[row] += amount * value;

                if (throughputs != null) {
                    throughputs[row] += Math.Abs(amount * value);
                }
            }
        }

        double total = 0;

        for (int row = 0; row < rowCount; row++) {
            if (rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            var (min, max) = RowBounds(row, chestAmounts, chestLimits, homogeneousCopy, surplusRows);
            double violation = rowSums[row] > max ? rowSums[row] - max : rowSums[row] < min ? rowSums[row] - min : 0;

            if (violation != 0) {
                total += Math.Abs(violation);
                imbalances?.Add(new RangeRowImbalance(row, violation, throughputs![row])); // null-forgiving: set with the imbalances.
            }
        }

        return total;
    }

    /// <summary>
    /// Returns <see langword="null"/> if <paramref name="other"/> describes the same problem, so that an analysis of one is valid for the other;
    /// otherwise a short description of the first difference, for the log.
    /// </summary>
    public string? Difference(RangeModel other) {
        if (columnCount != other.columnCount || rowCount != other.rowCount || chests.Length != other.chests.Length) {
            return "size";
        }

        if (!threshold.Equals(other.threshold)) {
            return "threshold";
        }

        for (int column = 0; column < columnCount; column++) {
            if (!columnLimits[column].Equals(other.columnLimits[column])) {
                return "limit of " + columnNames[column];
            }

            if (!columnEntries[column].SequenceEqual(other.columnEntries[column])) {
                return "coefficients of " + columnNames[column];
            }
        }

        for (int row = 0; row < rowCount; row++) {
            if (rowKinds[row] != other.rowKinds[row] || (chestOfRow[row] < 0 && !rowAmounts[row].Equals(other.rowAmounts[row]))
                || !rowSurplusLimits[row].Equals(other.rowSurplusLimits[row])) {

                return "row " + rowNames[row];
            }

            if (!ProductionTable.SameLink(rowLinks[row], other.rowLinks[row])) {
                return "link of " + rowNames[row];
            }
        }

        if (!chests.SequenceEqual(other.chests)) {
            return "chests";
        }

        if (!columnCosts.SequenceEqual(other.columnCosts)) {
            return "costs";
        }

        if (!rowCosts.SequenceEqual(other.rowCosts)) {
            return "costs of the goods";
        }

        if (!solverCoefficients.SequenceEqual(other.solverCoefficients)) {
            return "order of the coefficients";
        }

        return flowLayout == null ? other.flowLayout == null ? null : "flows"
            : other.flowLayout == null ? "flows" : flowLayout.Difference(other.flowLayout);
    }

    /// <summary>
    /// Creates the range analysis model of a sheet from the linear program of its normal solve.
    /// </summary>
    /// <param name="model">The linear program, built in the range analysis mode (with its <see cref="SolverModel.chests"/>).</param>
    /// <param name="root">The root table of the sheet, for the flows that the sizing reports; <see langword="null"/> to skip them.</param>
    public static RangeModel Create(SolverModel model, ProductionTable? root = null) {
        int columns = model.recipes.Count;
        int rows = model.links.Count;
        RangeRowKind[] kinds = new RangeRowKind[rows];
        double[] amounts = new double[rows];

        for (int row = 0; row < rows; row++) {
            (kinds[row], amounts[row]) = (double.IsInfinity(model.rowMin[row]), double.IsInfinity(model.rowMax[row])) switch {
                (true, true) => (RangeRowKind.Free, 0),
                (false, true) => (RangeRowKind.AtLeast, model.rowMin[row]),
                (true, false) => (RangeRowKind.AtMost, model.rowMax[row]),
                _ => (RangeRowKind.Equal, model.rowMin[row]),
            };
        }

        List<RangeChest> chests = [];
        bool[] isChest = new bool[rows];

        foreach (var chest in model.chests) {
            if (kinds[chest.row] == RangeRowKind.Free) {
                continue; // Nothing produces the desired product, so its link does not constrain anything.
            }

            if (chest.max > chest.min) {
                isChest[chest.row] = true;
                chests.Add(new RangeChest(chest.row, chest.min, chest.max, chest.link) {
                    fullLoad = Math.Clamp(chest.fullLoad, chest.min, chest.max),
                    surplusLimit = kinds[chest.row] == RangeRowKind.Equal && chest.overproductionLimit > chest.max ? chest.overproductionLimit.Value
                        : chest.max,
                });
            }
            else {
                amounts[chest.row] = chest.max; // A fixed target: a constant row, also while a scenario shows another amount.
            }
        }

        // The overproduction limits of the desired products with a fixed amount: fixed targets and the desired products of nested tables.
        double[] surplusLimits = new double[rows];
        Array.Fill(surplusLimits, double.NaN);

        for (int row = 0; row < rows; row++) {
            if (!isChest[row] && kinds[row] == RangeRowKind.Equal && model.rowOverproductionLimit[row] > amounts[row]) {
                surplusLimits[row] = model.rowOverproductionLimit[row];
            }
        }

        List<(int row, double amount)>[] entries = new List<(int row, double amount)>[columns];

        for (int i = 0; i < columns; i++) {
            entries[i] = [];
        }

        foreach (var (row, column, amount) in model.coefficients) {
            if (amount != 0 && kinds[row] != RangeRowKind.Free) {
                entries[column].Add((row, amount));
            }
        }

        (int row, double amount)[][] columnEntries = new (int row, double amount)[columns][];

        for (int i = 0; i < columns; i++) {
            columnEntries[i] = [.. entries[i]];
        }

        double?[] limits = new double?[columns];

        for (int i = 0; i < columns; i++) {
            limits[i] = model.fixedRecipesPerSecond[i];
        }

        double[] rowCosts = new double[rows];

        for (int row = 0; row < rows; row++) {
            float cost = MathF.Abs(model.links[row].goods.target.Cost());
            rowCosts[row] = float.IsFinite(cost) ? cost : 1;
        }

        RangeChest[] chestArray = [.. chests];
        double threshold = NoiseShare * AmountScale(kinds, amounts, chestArray);

        return new RangeModel([.. model.columnNames], limits, [.. model.rowNames], kinds, amounts, columnEntries, chestArray, threshold,
            [.. model.links], surplusLimits) {

            columnCosts = [.. model.columnCosts],
            columnRows = [.. model.recipes],
            rowCosts = rowCosts,
            solverCoefficients = [.. model.coefficients],
            flowLayout = root == null ? null : RangeFlowLayout.Create(root, model, chestArray),
        };
    }
}
