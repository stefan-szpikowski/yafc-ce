using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Serilog;
using Yafc.Core;

namespace Yafc.Model;

/// <summary>
/// The state of the range analysis of a sheet.
/// </summary>
public enum RangeAnalysisStatus {
    /// <summary>The analysis has not started (it waits for the sheet to stop changing).</summary>
    Waiting,
    /// <summary>The analysis is running.</summary>
    Analysing,
    /// <summary>A combination of full chests that the sheet cannot balance was found.</summary>
    DeadlockFound,
    /// <summary>No combination of full chests deadlocks, and this is proven.</summary>
    NoDeadlockProven,
    /// <summary>No deadlock was found, but the single chests do not prove that there is none.</summary>
    NoDeadlockNotProven,
    /// <summary>The analysis failed; see <see cref="RangeAnalysisResult.error"/>.</summary>
    Failed,
}

/// <summary>
/// One link that the sheet cannot balance in a deadlocked state.
/// </summary>
/// <param name="link">The link.</param>
/// <param name="amount">The imbalance in the link's units per second: positive for production that nothing can consume (surplus), negative for
/// consumption that nothing can supply (shortage).</param>
public sealed record RangeImbalance(IProductionLink link, float amount);

/// <summary>
/// An immutable result of the range analysis of a sheet, for the UI.
/// </summary>
public sealed class RangeAnalysisResult {
    internal static RangeAnalysisResult waiting { get; } = new(RangeAnalysisStatus.Waiting);

    internal RangeAnalysisResult(RangeAnalysisStatus status) => this.status = status;

    public RangeAnalysisStatus status { get; }
    /// <summary><see langword="true"/> if the analysis has not finished yet.</summary>
    public bool isRunning => status is RangeAnalysisStatus.Waiting or RangeAnalysisStatus.Analysing;
    /// <summary>For <see cref="RangeAnalysisStatus.DeadlockFound"/>: the deadlocked state, with its full chests and its unbalanced links.</summary>
    public ChestScenario? witness { get; init; }
    /// <summary>For <see cref="RangeAnalysisStatus.Failed"/>: the error message.</summary>
    public string? error { get; init; }
    /// <summary>
    /// The sizing (Stage B) so far, or <see langword="null"/> before its first results. It continues after the deadlock search has
    /// finished, until <see cref="RangeSizing.isFinished"/>.
    /// </summary>
    public RangeSizing? sizing { get; init; }

    /// <summary>Returns this result with another <see cref="sizing"/>.</summary>
    internal RangeAnalysisResult With(RangeSizing? newSizing) => new(status, step) {
        witness = witness,
        boundFactor = boundFactor,
        proofSolverUnavailable = proofSolverUnavailable,
        error = error,
        sizing = newSizing,
    };
}

/// <summary>
/// A state of the chests that the sheet shows instead of the nominal state, in which all chests request: some chests are full, and their
/// desired products have their minimum amount. It is never saved or recorded in the undo history.
/// </summary>
public sealed class ChestScenario {
    private readonly HashSet<ProductionLink> full;
    private readonly (ProductionLink link, float min, float max)[] chests;

    /// <param name="fullChests">The desired products whose chests are full.</param>
    /// <param name="chests">All chests of the analysed sheet, with the amounts at the time, to notice when the player edits them.</param>
    /// <param name="imbalances">For a deadlock: the links that the sheet cannot balance in this state.</param>
    /// <param name="solveImbalances">The imbalances that the normal solve of this scenario allows (see <see cref="solveImbalances"/>), or
    /// <see langword="null"/> for exactly the <paramref name="imbalances"/>.</param>
    internal ChestScenario(IEnumerable<ProductionLink> fullChests, IEnumerable<(ProductionLink link, float min, float max)> chests,
        IReadOnlyList<RangeImbalance> imbalances, IReadOnlyList<RangeImbalance>? solveImbalances = null) {

        this.chests = [.. chests];
        full = [.. fullChests];
        this.fullChests = [.. this.chests.Select(c => c.link).Where(full.Contains)];
        this.imbalances = imbalances;
        this.solveImbalances = solveImbalances ?? imbalances;
    }

    /// <summary>The desired products whose chests are full, in the order of the sheet.</summary>
    public IReadOnlyList<ProductionLink> fullChests { get; }

    /// <summary>
    /// For a deadlock: the links that the sheet cannot balance in this state, the largest imbalance first. The normal solve may accept such a
    /// small imbalance within its tolerance, so the scenario view marks these links itself.
    /// </summary>
    public IReadOnlyList<RangeImbalance> imbalances { get; }

    /// <summary>
    /// For a deadlock: the imbalances that the normal solve of this scenario allows: the <see cref="imbalances"/>, each larger by a small margin.
    /// The analysis found the smallest imbalance, so a solve that allows exactly it has only solutions on the edge of its bounds, and its
    /// rounding errors can leave it without any. The noise that the analysis does not report is within the tolerance of the solve.
    /// </summary>
    internal IReadOnlyList<RangeImbalance> solveImbalances { get; }

    /// <summary>Returns <see langword="true"/> if the chest of this desired product is full in this scenario.</summary>
    public bool IsFull(ProductionLink link) => full.Contains(link);

    /// <summary>Returns <see langword="true"/> if <paramref name="other"/> has the same full chests.</summary>
    public bool SameState(ChestScenario? other) => other != null && full.SetEquals(other.full);

    /// <summary>
    /// Returns <see langword="true"/> if the player changed the amount of a chest or removed it since this scenario was created.
    /// </summary>
    internal bool IsStale() => chests.Any(c => c.link.rangeMin != c.min || c.link.amount != c.max || !c.link.owner.links.Contains(c.link));

    /// <summary>
    /// Returns this scenario as a state of <paramref name="model"/>: for each chest, <see langword="true"/> if it requests.
    /// </summary>
    internal bool[] StateFor(RangeModel model) => [.. model.chests.Select(c => c.link == null || !full.Contains(c.link))];

    /// <summary>
    /// Returns this scenario without unbalanced links: the analysis found that the player balanced it.
    /// </summary>
    internal ChestScenario Balanced() => imbalances.Count == 0 ? this : new ChestScenario(fullChests, chests, []);
}

/// <summary>
/// Runs the range analysis of one sheet in the background, and keeps its latest result. A new model cancels the running analysis,
/// unless it describes the same problem.
/// See Docs/OutputChestModeRFC.md.
/// </summary>
public sealed class RangeAnalysis {
    private static readonly ILogger logger = Logging.GetLogger<RangeAnalysis>();

    /// <summary>How long the sheet must stay unchanged before the analysis starts.</summary>
    internal static TimeSpan debounce { get; set; } = TimeSpan.FromMilliseconds(300);
    /// <summary>The time budget of the full proof (the deadlock MILP).</summary>
    internal static TimeSpan proofTimeLimit { get; set; } = TimeSpan.FromSeconds(60);
    /// <summary>
    /// For tests: called on the thread of Stage A when its full proof starts, with the token that stops Stage A when Stage B finds a deadlock.
    /// </summary>
    internal static Action<CancellationToken>? proofStarting { get; set; }
    /// <summary>The smallest weighted imbalance of a link that the result reports, as a fraction of the tolerance.</summary>
    private const double ReportedImbalance = 1e-3;
    /// <summary>
    /// The margin of an imbalance that the normal solve of a deadlocked scenario allows, as a fraction of the scale of its link: the production
    /// plus the consumption, plus the imbalance (see <see cref="SolveImbalances"/>). The model stores the coefficients as float (about 6e-8
    /// relative precision).
    /// </summary>
    private const double SolveMarginOfThroughput = 1e-5;

    private CancellationTokenSource? cancellation;
    private int generation;

    /// <summary>The latest result. It is replaced (never modified) on the model thread.</summary>
    public RangeAnalysisResult result { get; private set; } = RangeAnalysisResult.waiting;

    /// <summary>
    /// The latest finished result, also while a new analysis runs after an edit (then it may be out of date), or <see langword="null"/>.
    /// </summary>
    public RangeAnalysisResult? finishedResult { get; private set; }

    /// <summary>
    /// The latest sizing: of the running analysis, or, until it has one, of the previous analysis (then it may be out of date). It is
    /// <see langword="null"/> before the first one.
    /// </summary>
    public RangeSizing? latestSizing => result.sizing ?? previousSizing;

    /// <summary>
    /// The latest sizing that any analysis of this sheet published. A finished deadlock search of a restarted analysis can come before its first
    /// sizing; without this, the sheet would lose its worst cases (and change its layout) until then.
    /// </summary>
    private RangeSizing? previousSizing;

    /// <summary>The running analysis, for tests.</summary>
    internal Task task { get; private set; } = Task.CompletedTask;

    /// <summary>The model of the current analysis, or <see langword="null"/> if it was stopped.</summary>
    internal RangeModel? model { get; private set; }

    /// <summary>
    /// Starts the analysis of <paramref name="newModel"/>, unless the current analysis is of the same problem. Called on the model thread
    /// after the sheet was built for the normal solve.
    /// </summary>
    internal void Update(RangeModel newModel, ProductionTable table, ProjectPage page) {
        if (model != null) {
            string? difference = model.Difference(newModel);

            if (difference == null) {
                return;
            }

            logger.Information("The range analysis starts again, because the problem changed: {Difference}", difference);
        }

        Cancel();
        model = newModel;
        cancellation = new CancellationTokenSource();
        int currentGeneration = ++generation;
        // Check the scenarios that the player knows first, so the banner keeps showing them while they still deadlock.
        List<bool[]> recheck = [.. table.scenarioHistory.Select(s => s.StateFor(newModel))];
        result = new RangeAnalysisResult(RangeAnalysisStatus.Waiting);
        task = RunAsync(newModel, recheck, table, page, currentGeneration, cancellation.Token);
    }

    /// <summary>
    /// Cancels the running analysis and forgets the results.
    /// </summary>
    internal void Stop() {
        Cancel();
        result = RangeAnalysisResult.waiting;
        finishedResult = null;
        previousSizing = null;
    }

    private void Cancel() {
        if (cancellation is CancellationTokenSource source) {
            source.Cancel();
            // The background work may still read the token until it stops, so the source is disposed after it.
            _ = task.ContinueWith(_ => source.Dispose(), TaskScheduler.Default);
        }

        cancellation = null;
        model = null;
        generation++;
    }

    /// <summary>
    /// Runs Stage A (the deadlock search) and Stage B (the sizing) in parallel, and publishes their results on the model thread. A
    /// deadlock that Stage B meets is reported if Stage A finds none, and it stops the full proof of Stage A, which may take long.
    /// </summary>
    private async Task RunAsync(RangeModel model, List<bool[]> recheck, ProductionTable table, ProjectPage page, int currentGeneration,
        CancellationToken token) {

        IModelThreadSwitcher switcher = page.owner.modelThreadSwitcher;
        // Shared with the background threads, under the lock.
        Lock gate = new();
        RangeAnalysisResult? sizingDeadlock = null;
        bool stageAInProof = false;
        bool stageAFinished = false;
        using CancellationTokenSource stopStageA = CancellationTokenSource.CreateLinkedTokenSource(token);
        // Only used on the model thread.
        RangeAnalysisResult? deadlockResult = null;
        RangeSizing? sizing = null;
        Task<RangeSizing>? stageB = null;
        bool stageBObserved = false;

        try {
            await Task.Delay(debounce, token);
            await Publish(new RangeAnalysisResult(RangeAnalysisStatus.Analysing));
            stageB = Task.Run(() => {
                using SizingSearch search = new(model, recheck, s => _ = PublishSizing(s), OnSizingDeadlock, token);

                return search.Run();
            }, token);

            RangeAnalysisResult stageA;

            try {
                stageA = await Task.Run(() => CreateResult(model, DeadlockProver.Run(model, proofTimeLimit, recheck, OnStageAStep, stopStageA.Token)),
                    stopStageA.Token);
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) {
                stageA = sizingDeadlock!; // null-forgiving: Stage A is only stopped after Stage B found a deadlock.
            }
            catch (Exception ex) when (ex is not OperationCanceledException) {
                logger.Error(ex, "The deadlock search of the range analysis failed");
                stageA = new RangeAnalysisResult(RangeAnalysisStatus.Failed) { error = ex.Message };
            }

            lock (gate) {
                stageAFinished = true;

                if (stageA.status is not (RangeAnalysisStatus.DeadlockFound or RangeAnalysisStatus.Failed) && sizingDeadlock != null) {
                    stageA = sizingDeadlock;
                }
            }

            await FinishDeadlockSearch(stageA);
            RangeSizing finalSizing;
            stageBObserved = true;

            try {
                finalSizing = await stageB;
            }
            catch (Exception ex) when (ex is not OperationCanceledException) {
                logger.Error(ex, "The sizing of the range analysis failed");
                await switcher.SwitchToForeground();
                finalSizing = (sizing ?? new RangeSizing(model, new SizingAccumulator(model), false)).AsFinished();
            }

            await PublishSizing(finalSizing);
        }
        catch (OperationCanceledException) {
            return;
        }
        finally {
            // A cancellation stops Stage B too, but this method does not wait for it otherwise. Wait for it, so that its failure is not lost, and
            // so that it does not use stopStageA after it is disposed.
            if (stageB != null && !stageBObserved) {
                try {
                    _ = await stageB;
                }
                catch (Exception ex) when (ex is not OperationCanceledException) {
                    logger.Error(ex, "The sizing of the range analysis failed");
                }
                catch (OperationCanceledException) {
                    // Stage B stopped at the cancellation.
                }
            }
        }

        async Task Publish(RangeAnalysisResult progress) {
            await switcher.SwitchToForeground();

            if (currentGeneration == generation && deadlockResult == null) {
                result = progress.With(sizing);
                page.ContentChanged(true);
            }
        }

        async Task PublishSizing(RangeSizing newSizing) {
            await switcher.SwitchToForeground();

            // Snapshots may arrive out of order; keep the latest one.
            if (currentGeneration != generation || sizing?.isFinished == true || (!newSizing.isFinished && newSizing.stateCount < sizing?.stateCount)) {
                return;
            }

            sizing = newSizing;
            previousSizing = newSizing;
            result = result.With(sizing);

            if (deadlockResult != null) {
                finishedResult = result;
            }

            if (newSizing.isFinished) {
                table.ApplyRangeSizing(page);
            }

            page.ContentChanged(true);
        }

        async Task FinishDeadlockSearch(RangeAnalysisResult final) {
            await switcher.SwitchToForeground();

            if (currentGeneration != generation || deadlockResult?.status == RangeAnalysisStatus.DeadlockFound) {
                return;
            }

            deadlockResult = final;
            result = final.With(sizing);
            finishedResult = result;
            table.ApplyRangeAnalysisResult(final);
            page.ContentChanged(true);
        }

        void OnStageAStep(RangeAnalysisStep step) {
            lock (gate) {
                if (step == RangeAnalysisStep.Proof) {
                    stageAInProof = true;

                    if (sizingDeadlock != null) {
                        stopStageA.Cancel();
                    }
                }
            }

            _ = Publish(new RangeAnalysisResult(RangeAnalysisStatus.Analysing, step));

            if (step == RangeAnalysisStep.Proof) {
                proofStarting?.Invoke(stopStageA.Token);
            }
        }

        void OnSizingDeadlock(StageAResult deadlock) {
            RangeAnalysisResult found = CreateResult(model, deadlock);
            bool lateDeadlock;

            lock (gate) {
                sizingDeadlock = found;
                lateDeadlock = stageAFinished;

                if (stageAInProof && !stageAFinished) {
                    stopStageA.Cancel();
                }
            }

            if (lateDeadlock) {
                _ = FinishDeadlockSearch(found);
            }
        }
    }

    /// <summary>
    /// Creates the result of Stage A for the UI. Runs on a background thread.
    /// </summary>
    private static RangeAnalysisResult CreateResult(RangeModel model, StageAResult stageA) {
        switch (stageA.status) {
            case StageAStatus.Deadlock:
                // null-forgiving: a deadlock always has a witness and its solution.
                StateSolution description = DescribeDeadlock(model, stageA.witnessSolution!);

                // The solution has numerical noise in many rows (about 1e-9 per hour); report only the imbalances that matter.
                List<RangeRowImbalance> rows = [.. Phase1Lp.Imbalances(model, description)
                    .Where(i => i.weightedAmount >= model.threshold * ReportedImbalance && model.rowLinks[i.row] != null)];
                List<RangeImbalance> imbalances = [.. rows.Select(i => new RangeImbalance(model.rowLinks[i.row]!, (float)i.amount))];

                return new RangeAnalysisResult(RangeAnalysisStatus.DeadlockFound) {
                    witness = CreateScenario(model, stageA.witness!, imbalances, SolveImbalances(model, rows)),
                };
            case StageAStatus.Proven:
                return new RangeAnalysisResult(RangeAnalysisStatus.NoDeadlockProven);
            default:
                return new RangeAnalysisResult(RangeAnalysisStatus.NoDeadlockNotProven);
        }
    }

    /// <summary>
    /// Returns the imbalances of a deadlocked state that the result reports, the largest first: those of rows with a link above the threshold.
    /// The rows below it are rounding errors of the solver, unless the deadlock is spread over links that are each below the threshold; then
    /// the largest one is reported.
    /// </summary>
    private static List<RangeRowImbalance> ReportedImbalances(RangeModel model, StateSolution solution) {
        List<RangeRowImbalance> rows = [.. Phase1Lp.Imbalances(model, solution).Where(i => model.rowLinks[i.row] != null)];
        List<RangeRowImbalance> reported = [.. rows.Where(i => Math.Abs(i.amount) > model.threshold)];

        return reported.Count > 0 || rows.Count == 0 ? reported : [rows[0]];
    }

    /// <summary>
    /// Returns the imbalances that the normal solve of a deadlocked scenario allows (<see cref="ChestScenario.solveImbalances"/>): each reported
    /// imbalance, larger by the threshold of the model or by the precision of the row's numbers (<see cref="SolveMarginOfThroughput"/>),
    /// whichever is larger.
    /// </summary>
    /// <param name="rows">The reported imbalances, all on rows with a link.</param>
    private static List<RangeImbalance> SolveImbalances(RangeModel model, List<RangeRowImbalance> rows) {
        List<RangeImbalance> imbalances = [];

        foreach (var imbalance in rows) {
            // The amount itself is in the scale, because the solve rounds it to float too (a shortage of a full chest that nothing produces).
            double scale = imbalance.throughput + Math.Abs(imbalance.amount);
            double margin = Math.Max(model.threshold, scale * SolveMarginOfThroughput);
            // null-forgiving: the caller keeps only the rows with a link.
            imbalances.Add(new RangeImbalance(model.rowLinks[imbalance.row]!, (float)(imbalance.amount + (Math.Sign(imbalance.amount) * margin))));
        }

        return imbalances;
    }

    /// <summary>
    /// Returns the description of a deadlocked state for the banner: among the solutions with the smallest weighted imbalance Φ, the one whose
    /// unbalanced goods are the cheapest (the infeasibility diagnostics of the normal solve divide by the cost instead, so they prefer expensive
    /// goods). The phase-1 LP alone returns any of them, which often names a good that the sheet converts the surplus into. If the LP fails,
    /// the phase-1 solution is kept.
    /// </summary>
    internal static StateSolution DescribeDeadlock(RangeModel model, StateSolution phase1) {
        if (phase1.recipesPerSecond == null || !double.IsFinite(phase1.imbalance)) {
            return phase1;
        }

        double budget = (phase1.imbalance * (1 + 1e-6)) + (model.threshold * 1e-9);
        using LimitedLp lp = new(model, LimitedObjective.ImbalanceCost, relaxedTolerance: false);

        if (lp.Solve(phase1.chestAmounts, budget) is not double[] cheapest) {
            return phase1;
        }

        double residual = model.WeightedImbalance(cheapest, phase1.chestAmounts, false);

        // The direct imbalance of the cheapest solution must still be the smallest one (within the solver's precision).
        if (residual > Math.Max(budget, phase1.residual) * (1 + 1e-3)) {
            return phase1;
        }

        return phase1 with { residual = residual, recipesPerSecond = cheapest };
    }

    /// <summary>
    /// Creates the scenario of a state of <paramref name="model"/>. Runs on any thread: the amounts come from the model, not from the links.
    /// </summary>
    /// <param name="state">For each chest, <see langword="true"/> if it requests.</param>
    /// <param name="imbalances">For a deadlock: the links that the sheet cannot balance in this state.</param>
    /// <param name="solveImbalances">For a deadlock: the imbalances that the normal solve of the scenario allows, or <see langword="null"/> for
    /// exactly the <paramref name="imbalances"/>.</param>
    internal static ChestScenario CreateScenario(RangeModel model, bool[] state, IReadOnlyList<RangeImbalance> imbalances,
        IReadOnlyList<RangeImbalance>? solveImbalances = null) {

        List<ProductionLink> full = [];
        List<(ProductionLink link, float min, float max)> chests = [];

        for (int i = 0; i < model.chests.Length; i++) {
            if (model.chests[i].link is ProductionLink link) {
                chests.Add((link, (float)model.chests[i].min, (float)model.chests[i].max));

                if (!state[i]) {
                    full.Add(link);
                }
            }
        }

        return new ChestScenario(full, chests, imbalances, solveImbalances);
    }
}
