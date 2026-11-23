using System;
using System.Collections.Generic;
using System.Linq;
using Google.OrTools.LinearSolver;

namespace Yafc.RangeAnalysisBenchmark;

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

    /// <summary>The largest recipes per second found for each column.</summary>
    public double[] max { get; }
    /// <summary>The smallest recipes per second found for each column.</summary>
    public double[] min { get; }
    /// <summary>The state that produced <see cref="max"/>.</summary>
    public bool[]?[] maxState { get; }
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
    /// <param name="strictCheck">Check every corner with the phase-1 LP, and treat the deadlocked ones as infeasible even if the relaxed Yafc
    /// LP solved them (Stage A reports them; RFC §5.4 excludes them from sizing).</param>
    public StageB(BenchModel model, int[] searched, bool[] baseState, bool strictCheck) {
        this.model = model;
        this.searched = searched;
        this.baseState = baseState;
        lp = new StateLp(model, withCosts: true, yafcParameters: true);
        strict = strictCheck ? new Phase1Lp(model) : null;
        max = Enumerable.Repeat(double.NegativeInfinity, model.columnCount).ToArray();
        min = Enumerable.Repeat(double.PositiveInfinity, model.columnCount).ToArray();
        maxState = new bool[]?[model.columnCount];
        flowRange = Enumerable.Repeat((double.PositiveInfinity, double.NegativeInfinity), model.goodsNames.Length).ToArray();
        productionRange = Enumerable.Repeat((double.PositiveInfinity, double.NegativeInfinity), model.goodsNames.Length).ToArray();
    }

    private static string Key(bool[] state) => new([.. state.Select(x => x ? '1' : '0')]);

    /// <summary>
    /// Returns the recipes per second in the corner state <paramref name="state"/>, or <see langword="null"/> if it has no solution, and records
    /// the result. Each state is solved once.
    /// </summary>
    public double[]? Evaluate(bool[] state) {
        string key = Key(state);

        if (evaluated.TryGetValue(key, out double[]? cached)) {
            return cached;
        }

        double[] amounts = model.Amounts(state);
        lp.SetChestAmounts(amounts);
        double[]? result = lp.Solve(out var status);
        bool? deadlocked = null;

        if (strict != null) {
            strict.SetChestAmounts(amounts);
            double phi = strict.Solve(out _);
            deadlocked = phi > StageA.threshold;

            if (deadlocked == true) {
                deadlockCount++;

                if (deadlockCount == 1) {
                    firstDeadlock = (clock.Elapsed, lp.solveCount, (bool[])state.Clone(), phi);
                }
            }
        }

        if (result != null && deadlocked == true) {
            relaxedButDeadlocked++;
            result = null;
        }

        evaluated[key] = result;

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

        for (int i = 0; i < result.Length; i++) {
            if (result[i] > max[i]) {
                max[i] = result[i];
                maxState[i] = (bool[])state.Clone();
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

        return result;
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
            double[][] derivative = new double[searched.Length][];

            for (int i = 0; i < searched.Length; i++) {
                Chest chest = model.chests[searched[i]];
                double step = 0.01 * (chest.max - chest.min) * (corner[searched[i]] ? -1 : 1);
                double[] perturbed = (double[])amounts.Clone();
                perturbed[searched[i]] += step;
                lp.SetChestAmounts(perturbed);
                perturbationSolves++;

                if (lp.Solve(out _) is double[] solution) {
                    derivative[i] = [.. solution.Select((x, m) => (x - baseSolution[m]) / step)];
                }
            }

            HashSet<string> candidates = [];

            for (int column = 0; column < model.columnCount; column++) {
                bool[] target = (bool[])corner.Clone();
                double tolerance = 1e-9 * (1 + Math.Abs(baseSolution[column]));

                for (int i = 0; i < searched.Length; i++) {
                    if (derivative[i] is double[] d) {
                        Chest chest = model.chests[searched[i]];
                        double change = d[column] * (chest.max - chest.min);

                        if (change > tolerance) {
                            target[searched[i]] = true;
                        }
                        else if (change < -tolerance) {
                            target[searched[i]] = false;
                        }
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
        strict?.Dispose();
    }
}
