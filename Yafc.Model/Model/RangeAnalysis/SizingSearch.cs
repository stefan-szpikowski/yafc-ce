using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Serilog;
using Yafc.Core;

namespace Yafc.Model;

/// <summary>
/// Stage B of the range analysis: an anytime search for the largest recipes per second of every row and the largest flows over the
/// chest states. It reports lower bounds with the states that produced them ("worst case found"), and the deadlocks that it meets.
/// See "Worst-case search (Stage B)" in Docs/OutputChestModeRFC.md.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>The nominal state (all chests requesting their full-load amounts), solved cold like the normal solve, then the states that the player
/// viewed (the shown scenario first), so the first published maxima already cover them.</item>
/// <item>The states of the design values: each chest alone at its maximum (all other chests full), and the clean plan of each chest
/// (the same scenario solved with the intermediate links allowed to overflow).</item>
/// <item>The simple states: every state that differs from "all requesting" or from "all full" in at most two chests that switch between full
/// and requesting.</item>
/// <item>The Jacobian-guided search: at the state that produced the maximum of a column, each chest is moved a little within its range, which
/// gives the derivatives of all columns at once; for each column the search jumps to the state in which every chest moves in the direction that
/// increases that column, and repeats from the states that raised a maximum. The states with a chest at its maximum are all sized in step 2, so
/// the jumps only lead to states in which each chest is full or requesting.</item>
/// </list>
/// Only corner states (each chest full or requesting, or one chest at its maximum) are recorded. The perturbed points of step 4 are evaluated
/// like the states, because evaluating them with the normal LP alone stopped the search in states with a small imbalance.
/// </remarks>
internal sealed class SizingSearch : IDisposable {
    private static readonly ILogger logger = Logging.GetLogger<SizingSearch>();

    /// <summary>The largest number of solves of the normal linear program (the budget of the analysis).</summary>
    internal static int maxSolves { get; set; } = 20000;

    /// <summary>How often the search reports its progress.</summary>
    internal static TimeSpan progressInterval { get; set; } = TimeSpan.FromSeconds(1);

    private readonly RangeModel model;
    private readonly StateEvaluator evaluator;
    private readonly CostLp overflow;
    private readonly SizingAccumulator accumulator;
    private readonly HashSet<ChestState> visited = [];
    private readonly Action<RangeSizing>? progress;
    private readonly Action<StageAResult>? deadlockFound;
    private readonly CancellationToken token;
    private readonly IReadOnlyList<ChestState> firstStates;
    private readonly Stopwatch sinceProgress = Stopwatch.StartNew();
    private bool deadlockReported;

    /// <param name="model">The model to analyse.</param>
    /// <param name="firstStates">The states to size right after the nominal state: the scenario that the sheet shows and the scenarios that the
    /// player viewed before.</param>
    /// <param name="progress">Receives snapshots of the maxima while the search runs, at most once per <see cref="progressInterval"/>.</param>
    /// <param name="deadlockFound">Receives the first deadlock that the search meets, minimised.</param>
    /// <param name="token">Cancels the search by throwing <see cref="OperationCanceledException"/>.</param>
    public SizingSearch(RangeModel model, IReadOnlyList<ChestState>? firstStates, Action<RangeSizing>? progress, Action<StageAResult>? deadlockFound,
        CancellationToken token) {

        this.model = model;
        this.firstStates = firstStates ?? [];
        this.progress = progress;
        this.deadlockFound = deadlockFound;
        this.token = token;
        evaluator = new StateEvaluator(model);
        overflow = new CostLp(model, allowOverflow: true);
        accumulator = new SizingAccumulator(model);
    }

    /// <summary>Runs the whole search and returns the final maxima.</summary>
    public RangeSizing Run() {
        Stopwatch time = Stopwatch.StartNew();
        int n = model.chests.Length;
        _ = Evaluate(ChestState.AllRequesting(n));

        foreach (ChestState state in firstStates) {
            if (state.count == n) {
                _ = Evaluate(state);
            }
        }

        progress?.Invoke(new RangeSizing(model, accumulator, isFinished: false));
        sinceProgress.Restart();

        foreach (ChestState state in accumulator.designStates) {
            _ = Evaluate(state);
        }

        ComputeCleanPlans();

        foreach (ChestState start in new[] { ChestState.AllRequesting(n), ChestState.AllFull(n) }) {
            EvaluateChanges(start, 2, 0);
        }

        RunJacobianSearch();
        var (normal, surplus, limited, fallback, deadlocks, unknown) = evaluator.statistics;
        logger.Information("Sizing: {States} states and their perturbations in {Time} ms; sized by the normal LP {Normal} (with a surplus into a "
            + "chest {Surplus}), by the LP with the imbalance limit {Limited}, by the phase-1 LP {Fallback}; deadlocks {Deadlocks}; unknown {Unknown}",
            visited.Count, time.ElapsedMilliseconds, normal, surplus, limited, fallback, deadlocks, unknown);

        return new RangeSizing(model, accumulator, isFinished: true);
    }

    /// <summary>
    /// Evaluates <paramref name="state"/> and every state that differs from it in at most <paramref name="changesLeft"/> more chests that switch
    /// between full and requesting, from the chest <paramref name="first"/> on.
    /// </summary>
    private void EvaluateChanges(ChestState state, int changesLeft, int first) {
        _ = Evaluate(state);

        if (changesLeft == 0) {
            return;
        }

        for (int chest = first; chest < state.count; chest++) {
            EvaluateChanges(state.With(chest, !state.IsRequesting(chest)), changesLeft - 1, chest + 1);
        }
    }

    /// <summary>
    /// Computes the clean plan of each chest for the design values: the plan of the chest alone at its maximum (all other chests full),
    /// but with the intermediate links allowed to overflow, so an unavoidable surplus is discarded instead of forcing a disposal recipe. That
    /// leaves out what the chest needs only because the other chests are full. A chest whose overflow LP fails gets a null plan.
    /// </summary>
    private void ComputeCleanPlans() {
        double[]?[] clean = new double[]?[model.chests.Length];

        for (int i = 0; i < clean.Length; i++) {
            token.ThrowIfCancellationRequested();
            ChestState state = accumulator.designStates[i];
            // A voluntary surplus is part of the plan, like in the scenario itself.
            double[]? surplusLimits = model.SurplusLimits(state);
            clean[i] = overflow.Solve(model.ChestAmounts(state), surplusLimits, valued: surplusLimits != null, surplusRows: false);
        }

        accumulator.RecordCleanPlans(clean);
    }

    private void RunJacobianSearch() {
        Queue<ChestState> queue = [];
        HashSet<ChestState> queued = [];
        HashSet<ChestState> linearised = [];
        Dictionary<ChestState, double[]> pending = [];

        foreach (ChestState? state in accumulator.columnState) {
            if (state != null && queued.Add(state)) {
                queue.Enqueue(state);
            }
        }

        while (queue.Count > 0 && evaluator.solveCount < maxSolves) {
            ChestState corner = queue.Dequeue();

            if (!linearised.Add(corner)) {
                continue;
            }

            token.ThrowIfCancellationRequested();
            double[] amounts = model.ChestAmounts(corner);
            double[]? limits = model.ChestLimits(corner);
            double[]? surplusLimits = model.SurplusLimits(corner);

            // The solutions of the states that raised a maximum during this phase are kept until they are linearised; the others are solved again.
            if (!pending.Remove(corner, out double[]? baseSolution)) {
                baseSolution = evaluator.Evaluate(amounts, limits, surplusLimits) is { status: StateClass.Balanced, recipesPerSecond: double[] solution }
                    ? solution : null;
            }

            if (baseSolution == null) {
                continue;
            }

            double[]?[] derivatives = Derivatives(corner, amounts, limits, surplusLimits, baseSolution);
            HashSet<ChestState> candidates = [];

            for (int column = 0; column < model.columnCount && evaluator.solveCount < maxSolves; column++) {
                ChestState targetState = Target(corner, derivatives, column, 1e-9 * (1 + Math.Abs(baseSolution[column])));

                if (!candidates.Add(targetState) || visited.Contains(targetState)) {
                    continue;
                }

                if (Evaluate(targetState) is double[] result && queued.Add(targetState)) {
                    queue.Enqueue(targetState);
                    pending[targetState] = result;
                }
            }
        }
    }

    /// <summary>
    /// Returns the state that the linearisation at <paramref name="corner"/> gives for <paramref name="column"/>: a chest requests if its
    /// full-load amount raises the column and is full if it lowers it; otherwise it keeps its state. The chest at its maximum, if any, goes back
    /// to its full-load amount: the states with a chest at its maximum are all sized before the search.
    /// </summary>
    /// <param name="derivatives">For each chest, the derivatives of the columns, or <see langword="null"/>.</param>
    private ChestState Target(ChestState corner, double[]?[] derivatives, int column, double tolerance) {
        bool[] requesting = corner.ToArray();

        for (int i = 0; i < requesting.Length; i++) {
            if (derivatives[i] is double[] derivative) {
                double gain = derivative[column] * (model.chests[i].fullLoad - model.chests[i].min);

                if (gain > tolerance) {
                    requesting[i] = true;
                }
                else if (gain < -tolerance) {
                    requesting[i] = false;
                }
            }
        }

        return new ChestState(requesting);
    }

    /// <summary>
    /// Estimates the derivatives of all columns with respect to each chest amount at a corner, by moving each chest 1% of its range into the range:
    /// a full chest up, a requesting chest and the chest at its maximum down. A chest whose full-load amount is its minimum gets
    /// <see langword="null"/>: for it, requesting and full have the same amount.
    /// </summary>
    /// <param name="limits">The largest amounts of the chests in the corner state; the moved points use them too.</param>
    /// <param name="surplusLimits">The same for a voluntary surplus (<see cref="RangeModel.SurplusLimits"/>).</param>
    private double[]?[] Derivatives(ChestState corner, double[] amounts, double[]? limits, double[]? surplusLimits, double[] baseSolution) {
        double[]?[] derivatives = new double[]?[corner.count];

        for (int i = 0; i < corner.count; i++) {
            RangeChest chest = model.chests[i];

            if (chest.fullLoad > chest.min) {
                double step = 0.01 * chest.delta;
                derivatives[i] = Derivative(amounts, limits, surplusLimits, baseSolution, i, corner.IsRequesting(i) ? -step : step);
            }
        }

        return derivatives;
    }

    /// <summary>
    /// Returns the derivatives of all columns with respect to the amount of <paramref name="chest"/>, from the solution of the amounts moved by
    /// <paramref name="step"/>, or <see langword="null"/> if that point is not balanced.
    /// </summary>
    private double[]? Derivative(double[] amounts, double[]? limits, double[]? surplusLimits, double[] baseSolution, int chest, double step) {
        token.ThrowIfCancellationRequested();
        double[] perturbed = (double[])amounts.Clone();
        perturbed[chest] += step;

        if (surplusLimits != null && surplusLimits[chest] == amounts[chest]) {
            // A chest without a voluntary surplus takes its moved amount exactly.
            surplusLimits = (double[])surplusLimits.Clone();
            surplusLimits[chest] = perturbed[chest];
        }

        if (evaluator.Evaluate(perturbed, limits, surplusLimits) is not { status: StateClass.Balanced, recipesPerSecond: double[] solution }) {
            return null;
        }

        double[] derivative = new double[solution.Length];

        for (int column = 0; column < solution.Length; column++) {
            derivative[column] = (solution[column] - baseSolution[column]) / step;
        }

        return derivative;
    }

    /// <summary>
    /// Evaluates a corner state once and records it. Returns its solution if it raised the maximum of a column, otherwise <see langword="null"/>.
    /// </summary>
    private double[]? Evaluate(ChestState state) {
        state = model.Normalise(state);

        if (!visited.Add(state)) {
            return null;
        }

        token.ThrowIfCancellationRequested();
        double[] amounts = model.ChestAmounts(state);
        StateResult result = evaluator.Evaluate(amounts, model.ChestLimits(state), model.SurplusLimits(state));
        double[]? improved = null;

        if (result is { status: StateClass.Balanced, recipesPerSecond: double[] solution }) {
            improved = accumulator.Record(state, solution) ? solution : null;
        }
        else if (result is { status: StateClass.Deadlock, phase1: StateSolution phase1 } && !deadlockReported && deadlockFound != null) {
            deadlockReported = true;
            deadlockFound(DeadlockProver.Minimise(model, evaluator.phase1Lp, state, phase1, token));
        }

        if (progress != null && sinceProgress.Elapsed >= progressInterval) {
            sinceProgress.Restart();
            progress(new RangeSizing(model, accumulator, isFinished: false));
        }

        return improved;
    }

    public void Dispose() {
        evaluator.Dispose();
        overflow.Dispose();
    }
}
