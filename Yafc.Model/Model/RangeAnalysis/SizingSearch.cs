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
/// <item>The nominal state (all chests requesting), solved cold like the normal solve, then the states that the player viewed (the shown
/// scenario first), so the first published maxima already cover them.</item>
/// <item>The simple states: every state that differs from "all requesting" or from "all full" in at most two chests.</item>
/// <item>The Jacobian-guided search: at the state that produced the maximum of a column, each chest is moved a little into its range, which
/// gives the derivatives of all columns at once; for each column the search jumps to the state in which every chest moves in the direction that
/// increases that column, and repeats from the states that raised a maximum.</item>
/// </list>
/// Only corner states (each chest full or requesting) are recorded. The perturbed points of step 3 are evaluated like the states, because
/// evaluating them with the normal LP alone stopped the search in states with a small imbalance.
/// </remarks>
internal sealed class SizingSearch : IDisposable {
    private static readonly ILogger logger = Logging.GetLogger<SizingSearch>();

    /// <summary>The largest number of solves of the normal linear program (the budget of the analysis).</summary>
    internal static int maxSolves { get; set; } = 20000;

    /// <summary>How often the search reports its progress.</summary>
    internal static TimeSpan progressInterval { get; set; } = TimeSpan.FromSeconds(1);

    private readonly RangeModel model;
    private readonly StateEvaluator evaluator;
    private readonly SizingAccumulator accumulator;
    private readonly HashSet<string> visited = [];
    private readonly Action<RangeSizing>? progress;
    private readonly Action<StageAResult>? deadlockFound;
    private readonly CancellationToken token;
    private readonly IReadOnlyList<bool[]> firstStates;
    private readonly Stopwatch sinceProgress = Stopwatch.StartNew();
    private bool deadlockReported;

    /// <param name="model">The model to analyse.</param>
    /// <param name="firstStates">The states to size right after the nominal state: the scenario that the sheet shows and the scenarios that the
    /// player viewed before.</param>
    /// <param name="progress">Receives snapshots of the maxima while the search runs, at most once per <see cref="progressInterval"/>.</param>
    /// <param name="deadlockFound">Receives the first deadlock that the search meets, minimised.</param>
    /// <param name="token">Cancels the search by throwing <see cref="OperationCanceledException"/>.</param>
    public SizingSearch(RangeModel model, IReadOnlyList<bool[]>? firstStates, Action<RangeSizing>? progress, Action<StageAResult>? deadlockFound,
        CancellationToken token) {

        this.model = model;
        this.firstStates = firstStates ?? [];
        this.progress = progress;
        this.deadlockFound = deadlockFound;
        this.token = token;
        evaluator = new StateEvaluator(model);
        accumulator = new SizingAccumulator(model);
    }

    /// <summary>Runs the whole search and returns the final maxima.</summary>
    public RangeSizing Run() {
        Stopwatch time = Stopwatch.StartNew();
        int n = model.chests.Length;
        bool[] allRequesting = new bool[n];
        Array.Fill(allRequesting, true);
        _ = Evaluate(allRequesting);

        foreach (bool[] state in firstStates) {
            if (state.Length == n) {
                _ = Evaluate(state);
            }
        }

        progress?.Invoke(new RangeSizing(model, accumulator, isFinished: false));
        sinceProgress.Restart();

        foreach (bool requesting in new[] { true, false }) {
            EvaluateChanges(requesting, 2, 0, []);
        }

        RunJacobianSearch();
        var (normal, limited, strict, fallback, deadlocks, unknown) = evaluator.statistics;
        logger.Information("Sizing: {States} states and their perturbations in {Time} ms; sized by the normal LP {Normal}, by the LP with the "
            + "imbalance limit {Limited} (strict {Strict}), by the phase-1 LP {Fallback}; deadlocks {Deadlocks}; unknown {Unknown}",
            visited.Count, time.ElapsedMilliseconds, normal, limited, strict, fallback, deadlocks, unknown);

        return new RangeSizing(model, accumulator, isFinished: true);
    }

    /// <summary>
    /// Evaluates every state that differs from the state with all chests <paramref name="requesting"/> in at most
    /// <paramref name="changesLeft"/> more chests, starting with the chest <paramref name="first"/>.
    /// </summary>
    private void EvaluateChanges(bool requesting, int changesLeft, int first, List<int> changed) {
        bool[] state = new bool[model.chests.Length];
        Array.Fill(state, requesting);

        foreach (int i in changed) {
            state[i] = !requesting;
        }

        _ = Evaluate(state);

        if (changesLeft == 0) {
            return;
        }

        for (int i = first; i < state.Length; i++) {
            changed.Add(i);
            EvaluateChanges(requesting, changesLeft - 1, i + 1, changed);
            changed.RemoveAt(changed.Count - 1);
        }
    }

    private void RunJacobianSearch() {
        Queue<bool[]> queue = [];
        HashSet<string> queued = [];
        HashSet<string> linearised = [];
        Dictionary<string, double[]> pending = [];

        foreach (bool[]? state in accumulator.columnState) {
            if (state != null && queued.Add(Key(state))) {
                queue.Enqueue(state);
            }
        }

        while (queue.Count > 0 && evaluator.solveCount < maxSolves) {
            bool[] corner = queue.Dequeue();
            string cornerKey = Key(corner);

            if (!linearised.Add(cornerKey)) {
                continue;
            }

            token.ThrowIfCancellationRequested();
            double[] amounts = model.ChestAmounts(corner);

            // The solutions of the states that raised a maximum during this phase are kept until they are linearised; the others are solved again.
            if (!pending.Remove(cornerKey, out double[]? baseSolution)) {
                baseSolution = evaluator.Evaluate(amounts) is { status: StateClass.Balanced, recipesPerSecond: double[] solution } ? solution : null;
            }

            if (baseSolution == null) {
                continue;
            }

            double[]?[] derivatives = Derivatives(corner, amounts, baseSolution);
            HashSet<string> candidates = [];

            for (int column = 0; column < model.columnCount && evaluator.solveCount < maxSolves; column++) {
                bool[] target = (bool[])corner.Clone();
                double tolerance = 1e-9 * (1 + Math.Abs(baseSolution[column]));

                for (int i = 0; i < target.Length; i++) {
                    if (derivatives[i] is double[] derivative) {
                        double change = derivative[column] * model.chests[i].delta;

                        if (change > tolerance) {
                            target[i] = true;
                        }
                        else if (change < -tolerance) {
                            target[i] = false;
                        }
                    }
                }

                string targetKey = Key(target);

                if (!candidates.Add(targetKey) || visited.Contains(targetKey)) {
                    continue;
                }

                if (Evaluate(target) is double[] result && queued.Add(targetKey)) {
                    queue.Enqueue(target);
                    pending[targetKey] = result;
                }
            }
        }
    }

    /// <summary>
    /// Estimates the derivatives of all columns with respect to each chest amount at a corner, by moving each chest 1% of its range into the box.
    /// </summary>
    private double[]?[] Derivatives(bool[] corner, double[] amounts, double[] baseSolution) {
        double[]?[] derivatives = new double[]?[corner.Length];

        for (int i = 0; i < corner.Length; i++) {
            token.ThrowIfCancellationRequested();
            double step = 0.01 * model.chests[i].delta * (corner[i] ? -1 : 1);
            double[] perturbed = (double[])amounts.Clone();
            perturbed[i] += step;

            if (evaluator.Evaluate(perturbed) is { status: StateClass.Balanced, recipesPerSecond: double[] solution }) {
                double[] derivative = new double[solution.Length];

                for (int column = 0; column < solution.Length; column++) {
                    derivative[column] = (solution[column] - baseSolution[column]) / step;
                }

                derivatives[i] = derivative;
            }
        }

        return derivatives;
    }

    /// <summary>
    /// Evaluates a corner state once and records it. Returns its solution if it raised the maximum of a column, otherwise <see langword="null"/>.
    /// </summary>
    private double[]? Evaluate(bool[] state) {
        if (!visited.Add(Key(state))) {
            return null;
        }

        token.ThrowIfCancellationRequested();
        double[] amounts = model.ChestAmounts(state);
        StateResult result = evaluator.Evaluate(amounts);
        double[]? improved = null;

        if (result is { status: StateClass.Balanced, recipesPerSecond: double[] solution }) {
            improved = accumulator.Record(state, amounts, solution) ? solution : null;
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

    private static string Key(bool[] state) {
        char[] key = new char[state.Length];

        for (int i = 0; i < state.Length; i++) {
            key[i] = state[i] ? '1' : '0';
        }

        return new string(key);
    }

    public void Dispose() => evaluator.Dispose();
}
