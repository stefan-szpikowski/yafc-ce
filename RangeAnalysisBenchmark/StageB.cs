using System;
using System.Collections.Generic;
using System.Linq;
using Google.OrTools.LinearSolver;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// How Stage B checks each state for a deadlock (an imbalance above <see cref="StageA.threshold"/>).
/// </summary>
internal enum CheckMode {
    /// <summary>Trust the normal Yafc LP.</summary>
    None,
    /// <summary>Solve the phase-1 LP for every state (round 2).</summary>
    StrictLp,
    /// <summary>Check the imbalance of the normal LP's solution directly; only if the normal LP fails or its imbalance is above the
    /// threshold, solve the phase-1 LP, and size the states below the threshold with <see cref="SlackLp"/>.</summary>
    Residual,
    /// <summary>Like <see cref="Residual"/>, but the failed states are classified and sized by one LP with a penalty on the imbalance.</summary>
    ResidualPenalty,
    /// <summary>Only the LP with a penalty on the imbalance, for every state.</summary>
    Penalty,
}

/// <summary>
/// How Stage B sizes a state with a small imbalance (0 &lt; Φ ≤ threshold).
/// </summary>
internal enum SubThresholdSizing {
    /// <summary>The cheapest plan with the imbalance at most Φ (PR 3).</summary>
    Phi,
    /// <summary>The cheapest plan with the imbalance at most the threshold; the chests may get less than their amount.</summary>
    Threshold,
    /// <summary>The cheapest plan with the imbalance at most the threshold, in which no chest gets less than its amount (a chest may get more,
    /// within the threshold); if there is none, <see cref="Phi"/>. (Measured first with every chest exactly at its amount: 62% fell back.)</summary>
    ThresholdNoChestShortage,
}

/// <summary>
/// Stage B of RFC §6.2: an anytime search for the largest recipes per second of every column over the chest states, using the normal Yafc
/// problem (minimum cost, Yafc's solver parameters) as the source of truth. Only corner states are recorded (each chest at Min or Max).
/// </summary>
internal sealed class StageB : IDisposable {
    private readonly BenchModel model;
    private readonly StateLp lp;
    private readonly int[] searched;
    private readonly bool[] baseState;
    private readonly Dictionary<string, double[]?> evaluated = [];
    private readonly Phase1Lp? strict;
    private readonly SlackLp? slack;
    private readonly SlackLp? penalty;
    private readonly CheckMode mode;

    /// <summary>The penalty per unit of imbalance, as a multiple of the largest recipe cost.</summary>
    public static double penaltyFactor { get; set; } = 1e4;

    /// <summary>For each classified state, the imbalance the classification used (Φ, or the imbalance of a solution).</summary>
    public Dictionary<string, double> checkedImbalance { get; } = [];
    public TimeSpan strictTime => strict?.solveTime ?? TimeSpan.Zero;
    public TimeSpan slackTime => (slack?.solveTime ?? TimeSpan.Zero) + (penalty?.solveTime ?? TimeSpan.Zero);
    public int strictSolves => strict?.solveCount ?? 0;
    public int slackSolves => (slack?.solveCount ?? 0) + (penalty?.solveCount ?? 0);

    /// <summary>The time spent in <see cref="Evaluate"/>, all LPs and checks included.</summary>
    public TimeSpan evaluationTime { get; private set; }
    /// <summary>All LP solves: the normal LP, the phase-1 LP and the LP with slack.</summary>
    public int totalSolves => lp.solveCount + strictSolves + slackSolves;
    /// <summary><see cref="CheckMode.Residual"/>: states the normal LP solved, but with an imbalance above the threshold.</summary>
    public int residualFallbacks { get; private set; }
    /// <summary><see cref="CheckMode.Residual"/>: states with an imbalance below the threshold that were sized with the LP with slack.</summary>
    public int subThresholdSized { get; private set; }

    /// <summary>The largest recipes per second found for each column.</summary>
    public double[] max { get; }
    /// <summary>The smallest recipes per second found for each column.</summary>
    public double[] min { get; }
    /// <summary>The state that produced <see cref="max"/>.</summary>
    public bool[]?[] maxState { get; }
    /// <summary>The imbalance (per second, in the units of the links) of the solution that produced <see cref="max"/>.</summary>
    public double[] maxImbalance { get; }
    /// <summary>The smallest and largest flow found for each goods.</summary>
    public (double min, double max)[] flowRange { get; }
    /// <summary>The smallest and largest total production (without consumption) found for each goods.</summary>
    public (double min, double max)[] productionRange { get; }
    public int infeasibleStates { get; private set; }
    public int abnormalStates { get; private set; }
    /// <summary>States that the normal Yafc LP solved, but that have no balanced factory with strict tolerances (Φ &gt; ε).</summary>
    public int relaxedButDeadlocked { get; private set; }
    /// <summary>States that the normal Yafc LP called infeasible, but that are feasible with strict tolerances.</summary>
    public int infeasibleButFeasible { get; private set; }
    /// <summary>ABNORMAL states that are feasible with strict tolerances.</summary>
    public int abnormalButFeasible { get; private set; }
    public int perturbationSolves { get; private set; }
    /// <summary>The number of evaluated states that deadlock (strict Φ above <see cref="StageA.threshold"/>). Stage B reports them like Stage A.</summary>
    public int deadlockCount { get; private set; }
    /// <summary>The first deadlocked state: when it was found (time since the start, number of LP solves), the state and its Φ.</summary>
    public (TimeSpan time, int solves, bool[] state, double phi)? firstDeadlock { get; private set; }
    private readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
    public int cornerCount => evaluated.Count;
    public int solveCount => lp.solveCount;
    public TimeSpan solveTime => lp.solveTime;

    /// <param name="searched">The chests the search may change. The others keep their state from <paramref name="baseState"/>.</param>
    /// <param name="mode">How the states are checked for deadlocks (see <see cref="CheckMode"/>).</param>
    public StageB(BenchModel model, int[] searched, bool[] baseState, CheckMode mode) {
        this.model = model;
        this.searched = searched;
        this.baseState = baseState;
        this.mode = mode;
        lp = new StateLp(model, withCosts: true, yafcParameters: true);
        strict = mode is CheckMode.StrictLp or CheckMode.Residual ? new Phase1Lp(model) : null;
        slack = mode == CheckMode.Residual ? new SlackLp(model) : null;
        penalty = mode is CheckMode.ResidualPenalty or CheckMode.Penalty
            ? new SlackLp(model, penaltyFactor * model.columnCosts.Max(Math.Abs)) : null;
        max = Enumerable.Repeat(double.NegativeInfinity, model.columnCount).ToArray();
        min = Enumerable.Repeat(double.PositiveInfinity, model.columnCount).ToArray();
        maxState = new bool[]?[model.columnCount];
        maxImbalance = new double[model.columnCount];
        flowRange = Enumerable.Repeat((double.PositiveInfinity, double.NegativeInfinity), model.goodsNames.Length).ToArray();
        productionRange = Enumerable.Repeat((double.PositiveInfinity, double.NegativeInfinity), model.goodsNames.Length).ToArray();
    }

    private double strictPhi;

    /// <summary>
    /// Round 9: for a state, the largest amount of each chest row, or <see langword="null"/> for exact amounts. With it, a requesting chest takes
    /// any amount from its state's amount up to Max (production that the factory cannot avoid), and a full chest exactly Min.
    /// </summary>
    public Func<bool[], double[]>? chestUpperBounds { get; init; }

    /// <summary>The largest chest amounts of the state being evaluated (see <see cref="chestUpperBounds"/>).</summary>
    private double[]? upper;

    /// <summary>
    /// Round 9: with <see cref="chestUpperBounds"/>, first solve with the exact chest amounts, and use the ranges only when that solution is not
    /// balanced (the factory must put more into a chest). Otherwise the cheapest plan may overproduce into a chest just because it is cheaper.
    /// </summary>
    public bool exactFirst { get; init; }

    /// <summary>Round 9: states and points for which the exact amounts were not balanced, so the ranges were used.</summary>
    public int exactFirstFallbacks { get; private set; }

    private double[]? SolveExactFirst(double[] amounts, out Solver.ResultStatus status) {
        if (exactFirst && upper != null) {
            lp.SetChestAmounts(amounts, null);
            double[]? exact = lp.Solve(out status);

            if (exact != null && Residual(exact, amounts) <= StageA.threshold) {
                return exact;
            }

            exactFirstFallbacks++;

            if (minimiseSurplus) {
                return SolveWithSmallestSurplus(amounts, out status);
            }

            if (surplusPenalty is double factor) {
                if (penalisedLp == null) {
                    // cost + P · (production into the equality chest rows): the surplus costs P per unit, the amount itself is a constant.
                    double penalty = factor * (1 + model.columnCosts.Max(Math.Abs));
                    HashSet<int> chestRows = [.. model.chests.Where(c => c.kind == RowKind.Equal).Select(c => c.row)];
                    double[] costs = [.. model.columnCosts];

                    for (int column = 0; column < costs.Length; column++) {
                        foreach (var (row, amount) in model.columnEntries[column]) {
                            if (chestRows.Contains(row)) {
                                costs[column] += penalty * amount;
                            }
                        }
                    }

                    penalisedLp = new StateLp(model, withCosts: true, yafcParameters: true, costs);
                }

                penalisedLp.SetChestAmounts(amounts, upper);
                return penalisedLp.Solve(out status);
            }
        }

        lp.SetChestAmounts(amounts, upper);
        return lp.Solve(out status);
    }

    /// <summary>
    /// Round 10: with <see cref="exactFirst"/>, the states and points that need the ranges are sized by the cheapest plan among those with the
    /// smallest imbalance (Φ of the ranged phase-1 LP) and then the smallest total surplus into the chests.
    /// </summary>
    public bool minimiseSurplus { get; init; }

    /// <summary>Round 10: states and points sized with the smallest surplus, and those where that failed and the cheapest ranged plan was used.</summary>
    public int surplusMinimised { get; private set; }
    public int surplusFallbacks { get; private set; }
    public TimeSpan surplusTime { get; private set; }

    private SurplusLp? surplusLp;
    private StateLp? penalisedLp;

    /// <summary>
    /// Round 10: with <see cref="exactFirst"/>, the states and points that need the ranges are solved by one LP whose cost adds this factor ×
    /// (1 + the largest cost) per unit of production into the chest rows, so the surplus is avoided unless it is needed.
    /// </summary>
    public double? surplusPenalty { get; init; }

    private double[]? SolveWithSmallestSurplus(double[] amounts, out Solver.ResultStatus status) {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();

        try {
            strict!.SetChestAmounts(amounts, upper);
            double phi = strict.Solve(out _);

            if (!(phi <= StageA.threshold)) {
                status = Solver.ResultStatus.INFEASIBLE; // A deadlock (or a failed LP): Evaluate checks it again.
                return null;
            }

            surplusLp ??= new SurplusLp(model);
            surplusLp.SetChestAmounts(amounts, upper!);
            double imbalance = (Math.Max(phi, 0) * (1 + 1e-6)) + 1e-12;
            double smallest = surplusLp.MinimumSurplus(imbalance);

            if (!double.IsNaN(smallest) && surplusLp.Cheapest(imbalance, (smallest * (1 + 1e-6)) + 1e-9) is double[] result
                && Residual(result, amounts) <= StageA.threshold) {

                surplusMinimised++;
                status = Solver.ResultStatus.OPTIMAL;
                return result;
            }

            surplusFallbacks++;
            lp.SetChestAmounts(amounts, upper);
            return lp.Solve(out status);
        }
        finally {
            surplusTime += System.Diagnostics.Stopwatch.GetElapsedTime(start);
        }
    }

    /// <summary>Round 9: states whose solution put more than the state's amount into a chest (above the solver tolerance).</summary>
    public int overproducingStates { get; private set; }

    private bool IsDeadlocked(double[] amounts, bool[] state) {
        strict!.SetChestAmounts(amounts, upper);
        strictPhi = strict.Solve(out _);
        return Classify(state, strictPhi);
    }

    private bool Classify(bool[] state, double imbalance) {
        checkedImbalance[Key(state)] = imbalance;
        bool deadlocked = imbalance > StageA.threshold;

        if (deadlocked) {
            deadlockCount++;

            if (deadlockCount == 1) {
                firstDeadlock = (clock.Elapsed, totalSolves, (bool[])state.Clone(), imbalance);
            }
        }

        return deadlocked;
    }

    /// <summary>
    /// Classifies and sizes a state with the LP with a penalty on the imbalance. The imbalance is measured on the returned solution, so the
    /// solver's tolerances cannot hide it. Returns <see langword="null"/> for a deadlock or if the LP failed.
    /// </summary>
    private double[]? SolveWithPenalty(double[] amounts, bool[] state, out bool? deadlocked) {
        penalty!.SetChestAmounts(amounts, upper);
        double[]? result = penalty.SolvePenalty(out _);
        deadlocked = null;

        if (result == null) {
            return null;
        }

        double imbalance = Residual(result, amounts);
        deadlocked = Classify(state, imbalance);

        if (deadlocked == true) {
            return null;
        }

        subThresholdSized += imbalance > 1e-9 ? 1 : 0;
        return result;
    }

    /// <summary>
    /// The total violation of the constrained rows by <paramref name="recipesPerSecond"/>, weighted like Φ with <see cref="BenchModel.rowScale"/>
    /// (in the units of the links when the rows are not weighted; no LP).
    /// </summary>
    public double Residual(double[] recipesPerSecond, double[] amounts) {
        double[] rowValue = new double[model.rowCount];

        for (int column = 0; column < recipesPerSecond.Length; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                rowValue[row] += amount * recipesPerSecond[column];
            }
        }

        double[] low = (double[])model.rowMin.Clone(), high = (double[])model.rowMax.Clone();

        for (int i = 0; i < amounts.Length; i++) {
            (low[model.chests[i].row], high[model.chests[i].row]) = BenchModel.ChestBounds(model.chests[i], amounts[i], upper?[i]);
        }

        double total = 0;
        double[] scale = model.rowScale;

        for (int row = 0; row < model.rowCount; row++) {
            if (model.rowKinds[row] != RowKind.Free) {
                total += (Math.Max(0, low[row] - rowValue[row]) + Math.Max(0, rowValue[row] - high[row])) * scale[row];
            }
        }

        return total;
    }

    /// <summary>
    /// Solves a point that is not recorded (a perturbation of the Jacobian search) the same way <see cref="Evaluate"/> sizes a state: with the
    /// normal LP, and in the modes that size states below the threshold, with the same fallback when the normal solution is not good enough.
    /// Before round 4b, the perturbations always used only the normal LP, so the search stopped at corners below the threshold.
    /// </summary>
    private double[]? SolvePoint(double[] amounts) {
        double[]? result = SolveExactFirst(amounts, out _);

        if (mode is CheckMode.None or CheckMode.StrictLp || !perturbWithFallback) {
            return result;
        }

        if (result != null && Residual(result, amounts) <= StageA.threshold) {
            return result;
        }

        if (mode == CheckMode.Residual) {
            strict!.SetChestAmounts(amounts, upper);
            double phi = strict.Solve(out _);

            if (!(phi <= StageA.threshold)) {
                return null;
            }

            return SizeBelowThreshold(amounts, phi);
        }

        penalty!.SetChestAmounts(amounts, upper);
        result = penalty.SolvePenalty(out _);
        return result != null && Residual(result, amounts) <= StageA.threshold ? result : null;
    }

    /// <summary>How a state with 0 &lt; Φ ≤ threshold is sized.</summary>
    public static SubThresholdSizing subThresholdSizing { get; set; }

    /// <summary>Statistics of <see cref="SubThresholdSizing.ThresholdNoChestShortage"/>: states sized without a chest shortage, and states that fell back to Φ.</summary>
    public int exactChestSized { get; private set; }
    public int exactChestFallbacks { get; private set; }
    /// <summary>The part of <see cref="exactChestSized"/> that needed the strict tolerances.</summary>
    public int exactChestStrict { get; private set; }

    private SlackLp? exactChests;
    private SlackLp? strictExactChests;

    /// <summary>The share of the threshold that the exact-chest LP may use, so that its solution passes the residual check.</summary>
    public static double thresholdShare { get; set; } = 0.999;

    private double[]? SizeBelowThreshold(double[] amounts, double phi) {
        if (subThresholdSizing == SubThresholdSizing.ThresholdNoChestShortage) {
            // Like the limited LP of PR 3: first with the relaxed tolerance, then with strict tolerances, each checked by its residual.
            exactChests ??= new SlackLp(model, noChestShortage: true);
            strictExactChests ??= new SlackLp(model, noChestShortage: true, yafcParameters: false);

            foreach (SlackLp lp in new[] { exactChests, strictExactChests }) {
                lp.SetChestAmounts(amounts, upper);

                if (lp.Solve(Math.Max(thresholdShare * StageA.threshold, (phi * (1 + 1e-6)) + 1e-12), out _) is double[] exact
                    && Residual(exact, amounts) <= StageA.threshold) {

                    exactChestSized++;
                    exactChestStrict += lp == strictExactChests ? 1 : 0;
                    return exact;
                }
            }

            exactChestFallbacks++;
        }

        slack!.SetChestAmounts(amounts, upper);
        return slack.Solve(subThresholdSizing == SubThresholdSizing.Threshold ? StageA.threshold : (phi * (1 + 1e-6)) + 1e-12, out _);
    }

    /// <summary>If <see langword="true"/>, the Jacobian perturbations use the same fallback as the states (see <see cref="SolvePoint"/>).</summary>
    public static bool perturbWithFallback { get; set; } = true;

    private static string Key(bool[] state) => new([.. state.Select(x => x ? '1' : '0')]);

    /// <summary>
    /// The largest number of chests that may request (be at Max) at the same time, or <see langword="null"/> for no limit. States with more
    /// requesting chests are not evaluated (<see cref="Evaluate"/> returns <see langword="null"/> and records nothing).
    /// </summary>
    public int? maxRequesting { get; set; }

    /// <summary>
    /// The chests that <see cref="maxRequesting"/> counts, or <see langword="null"/> for all chests (round 8: only the excess chests of the
    /// guarantee model).
    /// </summary>
    public ISet<int>? limitedChests { get; set; }

    private int RequestingCount(bool[] state) => limitedChests == null ? state.Count(x => x) : limitedChests.Count(i => state[i]);

    /// <summary>States that <see cref="Evaluate"/> skipped because of <see cref="maxRequesting"/>.</summary>
    public int skippedStates { get; private set; }

    /// <summary>
    /// Solves the chest amounts <paramref name="amounts"/> (not necessarily a corner) like the Jacobian perturbations, without recording the
    /// result. Returns the recipes per second, or <see langword="null"/>.
    /// </summary>
    public double[]? SolveAmounts(double[] amounts) => SolvePoint(amounts);

    /// <summary>
    /// Returns the recipes per second in the corner state <paramref name="state"/>, or <see langword="null"/> if it has no solution, and records
    /// the result. Each state is solved once.
    /// </summary>
    public double[]? Evaluate(bool[] state) {
        if (maxRequesting is int limit && RequestingCount(state) > limit) {
            skippedStates++;
            return null;
        }

        string key = Key(state);

        if (evaluated.TryGetValue(key, out double[]? cached)) {
            return cached;
        }

        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        double[] amounts = model.Amounts(state);
        upper = chestUpperBounds?.Invoke(state);
        double[]? result = null;
        var status = Solver.ResultStatus.NOT_SOLVED;
        bool? deadlocked = null;

        if (mode != CheckMode.Penalty) {
            result = SolveExactFirst(amounts, out status);
        }

        if (mode == CheckMode.Penalty) {
            result = SolveWithPenalty(amounts, state, out deadlocked);

            if (result == null && deadlocked == true) {
                status = Solver.ResultStatus.INFEASIBLE;
            }
            else if (result == null) {
                status = Solver.ResultStatus.ABNORMAL;
            }
        }
        else if (mode == CheckMode.ResidualPenalty) {
            double residual = result != null ? Residual(result, amounts) : double.PositiveInfinity;

            if (residual <= StageA.threshold) {
                deadlocked = false;
                checkedImbalance[key] = residual;
            }
            else {
                residualFallbacks += result != null ? 1 : 0;
                result = SolveWithPenalty(amounts, state, out deadlocked);
            }
        }
        else if (mode == CheckMode.StrictLp) {
            deadlocked = IsDeadlocked(amounts, state);
        }
        else if (mode == CheckMode.Residual) {
            // A solution of the normal LP whose own imbalance is at most the threshold needs no other check.
            double residual = result != null ? Residual(result, amounts) : double.PositiveInfinity;

            if (residual <= StageA.threshold) {
                deadlocked = false;
                checkedImbalance[key] = residual;
            }
            else {
                residualFallbacks += result != null ? 1 : 0;
                deadlocked = IsDeadlocked(amounts, state);

                if (deadlocked == false) {
                    // Below the threshold: size the state with the smallest possible imbalance (or with any imbalance up to the threshold).
                    result = SizeBelowThreshold(amounts, strictPhi);
                    subThresholdSized += result != null ? 1 : 0;
                }
            }
        }

        if (result != null && deadlocked == true) {
            relaxedButDeadlocked++;
            result = null;
        }

        if (result == null && status is (Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE)) {
            status = deadlocked == true ? Solver.ResultStatus.INFEASIBLE : Solver.ResultStatus.ABNORMAL;
        }

        evaluated[key] = result;
        evaluationTime += System.Diagnostics.Stopwatch.GetElapsedTime(start);

        if (result == null) {
            if (status == Solver.ResultStatus.ABNORMAL) {
                abnormalStates++;
                abnormalButFeasible += deadlocked == false ? 1 : 0;
            }
            else {
                infeasibleStates++;
                infeasibleButFeasible += deadlocked == false ? 1 : 0;
            }

            return null;
        }

        Record(result, state, Residual(result, amounts));

        if (upper != null && Overproduces(result, amounts)) {
            overproducingStates++;
        }

        return result;
    }

    private bool Overproduces(double[] recipesPerSecond, double[] amounts) {
        double[] rowValue = new double[model.rowCount];

        for (int column = 0; column < recipesPerSecond.Length; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                rowValue[row] += amount * recipesPerSecond[column];
            }
        }

        for (int i = 0; i < amounts.Length; i++) {
            if (model.chests[i].kind == RowKind.Equal && rowValue[model.chests[i].row] > amounts[i] + 1e-6 + (1e-6 * amounts[i])) {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Records the solution <paramref name="result"/> of the state <paramref name="state"/> in the maxima, minima and flow ranges.
    /// </summary>
    private void Record(double[] result, bool[] state, double imbalance) {
        for (int i = 0; i < result.Length; i++) {
            if (result[i] > max[i]) {
                max[i] = result[i];
                maxState[i] = (bool[])state.Clone();
                maxImbalance[i] = imbalance;
            }

            min[i] = Math.Min(min[i], result[i]);
        }

        double[] flow = Flow(result);
        double[] production = new double[model.goodsNames.Length];

        for (int column = 0; column < result.Length; column++) {
            foreach (var (goods, amount) in model.columnFlows[column]) {
                if (amount > 0) {
                    production[goods] += amount * result[column];
                }
            }
        }

        for (int i = 0; i < flow.Length; i++) {
            flowRange[i] = (Math.Min(flowRange[i].min, flow[i]), Math.Max(flowRange[i].max, flow[i]));
            productionRange[i] = (Math.Min(productionRange[i].min, production[i]), Math.Max(productionRange[i].max, production[i]));
        }
    }

    /// <summary>
    /// The flow of every goods for the recipes per second <paramref name="recipesPerSecond"/> (linear map, no solve).
    /// </summary>
    public double[] Flow(double[] recipesPerSecond) {
        double[] flow = new double[model.goodsNames.Length];

        for (int column = 0; column < recipesPerSecond.Length; column++) {
            foreach (var (goods, amount) in model.columnFlows[column]) {
                flow[goods] += amount * recipesPerSecond[column];
            }
        }

        return flow;
    }

    private bool[] State(Func<int, bool> searchedState) {
        bool[] state = (bool[])baseState.Clone();

        for (int i = 0; i < searched.Length; i++) {
            state[searched[i]] = searchedState(i);
        }

        return state;
    }

    /// <summary>
    /// RFC §6.2 step 2: all at Max, all at Min, each chest alone at Max, each chest alone at Min.
    /// </summary>
    public void RunSeeds() {
        _ = Evaluate(State(_ => true));
        _ = Evaluate(State(_ => false));

        for (int i = 0; i < searched.Length; i++) {
            _ = Evaluate(State(j => j == i));
            _ = Evaluate(State(j => j != i));
        }
    }

    /// <summary>
    /// The complete check of the simple states: every state that differs from "all at Max" or from "all at Min" in at most
    /// <paramref name="changes"/> chests. It contains <see cref="RunSeeds"/>.
    /// </summary>
    public void RunSimpleStates(int changes) {
        foreach (bool full in new[] { true, false }) {
            EvaluateFlips(full, changes, 0, []);
        }
    }

    /// <summary>
    /// Evaluates every state that differs from <paramref name="start"/> in at most <paramref name="changes"/> searched chests.
    /// </summary>
    public void RunSimpleStatesFrom(bool[] start, int changes) => EvaluateFlipsFrom(start, changes, 0, []);

    private void EvaluateFlipsFrom(bool[] start, int changesLeft, int first, List<int> flipped) {
        bool[] state = (bool[])start.Clone();

        foreach (int i in flipped) {
            state[searched[i]] = !state[searched[i]];
        }

        _ = Evaluate(state);

        if (changesLeft == 0) {
            return;
        }

        for (int i = first; i < searched.Length; i++) {
            flipped.Add(i);
            EvaluateFlipsFrom(start, changesLeft - 1, i + 1, flipped);
            flipped.RemoveAt(flipped.Count - 1);
        }
    }

    private void EvaluateFlips(bool full, int changesLeft, int first, List<int> flipped) {
        _ = Evaluate(State(i => flipped.Contains(i) ? !full : full));

        if (changesLeft == 0) {
            return;
        }

        for (int i = first; i < searched.Length; i++) {
            flipped.Add(i);
            EvaluateFlips(full, changesLeft - 1, i + 1, flipped);
            flipped.RemoveAt(flipped.Count - 1);
        }
    }

    /// <summary>
    /// Evaluates every corner of the searched chests. Only for small numbers of chests.
    /// </summary>
    public void RunBruteForce() {
        for (long mask = 0; mask < 1L << searched.Length; mask++) {
            _ = Evaluate(State(i => (mask & (1L << i)) != 0));
        }
    }

    /// <summary>
    /// Evaluates <paramref name="count"/> random corners of the searched chests.
    /// </summary>
    public void RunRandom(int count, Random random) {
        for (int k = 0; k < count; k++) {
            _ = Evaluate(State(_ => random.Next(2) == 1));
        }
    }

    /// <summary>
    /// Evaluates <paramref name="count"/> random corners with exactly <paramref name="requesting"/> requesting chests among the searched ones.
    /// </summary>
    public void RunRandomRequesting(int count, int requesting, Random random) {
        for (int k = 0; k < count; k++) {
            HashSet<int> chosen = [.. Enumerable.Range(0, searched.Length).OrderBy(_ => random.Next()).Take(requesting)];
            _ = Evaluate(State(chosen.Contains));
        }
    }

    /// <summary>
    /// RFC §6.2 step 3: at the best corner of a column, estimate ∂r/∂y for every searched chest by moving its amount a little into the box
    /// (one solve per chest), and for each column jump to the corner where every chest moves in the direction that increases that column.
    /// Columns whose maximum improves are linearised again at their new best corner, until nothing improves or <paramref name="maxSolves"/>
    /// is reached.
    /// </summary>
    public void RunJacobianSearch(int maxSolves) {
        Queue<bool[]> queue = [];
        HashSet<string> linearised = [];

        foreach (var state in maxState) {
            if (state != null) {
                queue.Enqueue(state);
            }
        }

        while (queue.Count > 0 && lp.solveCount < maxSolves) {
            bool[] corner = queue.Dequeue();

            if (!linearised.Add(Key(corner)) || Evaluate(corner) is not double[] baseSolution) {
                continue;
            }

            double[] amounts = model.Amounts(corner);
            upper = chestUpperBounds?.Invoke(corner);
            double[][] derivative = new double[searched.Length][];

            for (int i = 0; i < searched.Length; i++) {
                Chest chest = model.chests[searched[i]];
                double step = 0.01 * (chest.max - chest.min) * (corner[searched[i]] ? -1 : 1);
                double[] perturbed = (double[])amounts.Clone();
                perturbed[searched[i]] += step;
                perturbationSolves++;

                if (SolvePoint(perturbed) is double[] solution) {
                    derivative[i] = [.. solution.Select((x, m) => (x - baseSolution[m]) / step)];
                }
            }

            HashSet<string> candidates = [];

            for (int column = 0; column < model.columnCount; column++) {
                bool[] target = (bool[])corner.Clone();
                double tolerance = 1e-9 * (1 + Math.Abs(baseSolution[column]));
                double[] gain = new double[target.Length];

                for (int i = 0; i < searched.Length; i++) {
                    if (derivative[i] is double[] d) {
                        Chest chest = model.chests[searched[i]];
                        double change = d[column] * (chest.max - chest.min);
                        gain[searched[i]] = change;

                        if (change > tolerance) {
                            target[searched[i]] = true;
                        }
                        else if (change < -tolerance) {
                            target[searched[i]] = false;
                        }
                    }
                }

                if (maxRequesting is int limit && RequestingCount(target) > limit) {
                    // The linearisation over {Σz ≤ k}: keep the k requesting chests with the largest gain. The other chests (outside the
                    // searched set, or without a derivative) rank by gain 0 like the chests whose gain is within the tolerance.
                    int[] limited = [.. Enumerable.Range(0, target.Length).Where(i => target[i] && (limitedChests?.Contains(i) ?? true))];
                    int[] keep = [.. limited.OrderByDescending(i => gain[i]).ThenBy(i => i).Take(limit)];

                    foreach (int i in limited) {
                        target[i] = false;
                    }

                    foreach (int i in keep) {
                        target[i] = true;
                    }
                }

                if (!candidates.Add(Key(target)) || evaluated.ContainsKey(Key(target))) {
                    continue;
                }

                double[] before = (double[])max.Clone();

                if (Evaluate(target) is double[] result) {
                    for (int m = 0; m < result.Length; m++) {
                        if (result[m] > before[m] + 1e-9 * (1 + Math.Abs(before[m]))) {
                            queue.Enqueue(target);
                            break;
                        }
                    }
                }

                if (lp.solveCount >= maxSolves) {
                    break;
                }
            }
        }
    }

    public void Dispose() {
        lp.Dispose();
        exactChests?.Dispose();
        surplusLp?.Dispose();
        penalisedLp?.Dispose();
        strictExactChests?.Dispose();
        strict?.Dispose();
        slack?.Dispose();
        penalty?.Dispose();
    }
}
