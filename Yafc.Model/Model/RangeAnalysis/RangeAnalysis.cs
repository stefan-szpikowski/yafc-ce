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
    internal RangeAnalysisResult With(RangeSizing? newSizing) => new(status) {
        witness = witness,
        error = error,
        sizing = newSizing,
    };
}

/// <summary>
/// A state of the chests that the sheet shows instead of the nominal state, in which all chests request their full-load amounts: some chests are
/// full, and their desired products have their minimum amount; or one chest is at its maximum and all others are full. It is never
/// saved or recorded in the undo history.
/// </summary>
public sealed class ChestScenario {
    private readonly HashSet<ProductionLink> full;
    private readonly (ProductionLink link, float min, float fullLoad, float max)[] chests;

    /// <param name="fullChests">The desired products whose chests are full.</param>
    /// <param name="chestAtMax">The desired product whose chest is at its maximum, or <see langword="null"/>.</param>
    /// <param name="chests">All chests of the analysed sheet, with the amounts at the time, to notice when the player edits them.</param>
    /// <param name="imbalances">For a deadlock: the links that the sheet cannot balance in this state.</param>
    /// <param name="solveImbalances">The imbalances that the normal solve of this scenario allows (see <see cref="solveImbalances"/>), or
    /// <see langword="null"/> for exactly the <paramref name="imbalances"/>.</param>
    internal ChestScenario(IEnumerable<ProductionLink> fullChests, ProductionLink? chestAtMax,
        IEnumerable<(ProductionLink link, float min, float fullLoad, float max)> chests, IReadOnlyList<RangeImbalance> imbalances,
        IReadOnlyList<RangeImbalance>? solveImbalances = null) {

        this.chests = [.. chests];
        full = [.. fullChests];
        this.fullChests = [.. this.chests.Select(c => c.link).Where(full.Contains)];
        this.chestAtMax = chestAtMax;
        this.imbalances = imbalances;
        this.solveImbalances = solveImbalances ?? imbalances;
    }

    /// <summary>The desired products whose chests are full, in the order of the sheet.</summary>
    public IReadOnlyList<ProductionLink> fullChests { get; }

    /// <summary>The desired product whose chest is at its maximum, or <see langword="null"/>.</summary>
    public ProductionLink? chestAtMax { get; }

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

    /// <summary>For a deadlock: how it relates to the last change of the sheet.</summary>
    public DeadlockCauseKind cause { get; private init; }

    /// <summary>
    /// For a deadlock caused by the last change (<see cref="DeadlockCauseKind.LastChange"/>): the link where the change shows, which carries the
    /// whole imbalance of <see cref="imbalances"/>; the explanation starts there.
    /// </summary>
    public IProductionLink? explanationRoot { get; private init; }

    /// <summary>Returns this scenario with the cause of its deadlock.</summary>
    internal ChestScenario WithCause(DeadlockCauseKind newCause, IProductionLink? root)
        => new(fullChests, chestAtMax, chests, imbalances, solveImbalances) { cause = newCause, explanationRoot = root };

    /// <summary>Returns <see langword="true"/> if the chest of this desired product is full in this scenario.</summary>
    public bool IsFull(ProductionLink link) => full.Contains(link);

    /// <summary>Returns <see langword="true"/> if the chest of this desired product is at its maximum in this scenario.</summary>
    public bool IsAtMax(ProductionLink link) => chestAtMax == link;

    /// <summary>
    /// Returns <see langword="true"/> if the chest of this desired product got its maximum in this scenario, with the amounts at the time: it was
    /// at its maximum, or it requested and its full-load amount was its maximum.
    /// </summary>
    internal bool GotMaximum(ProductionLink link)
        => chestAtMax == link || (!full.Contains(link) && Array.Exists(chests, c => c.link == link && c.fullLoad >= c.max));

    /// <summary>Returns <see langword="true"/> if <paramref name="other"/> has the same full chests and the same chest at its maximum.</summary>
    public bool SameState(ChestScenario? other) => other != null && full.SetEquals(other.full) && chestAtMax == other.chestAtMax;

    /// <summary>
    /// Returns <see langword="true"/> if the player changed the amounts of a chest (also its full-load amount) or removed it since this scenario
    /// was created.
    /// </summary>
    internal bool IsStale() => chests.Any(c => c.link.rangeMin != c.min || c.link.rangeFullLoad != c.fullLoad || c.link.amount != c.max
        || !c.link.owner.links.Contains(c.link));

    /// <summary>
    /// Returns this scenario as a state of <paramref name="model"/>.
    /// </summary>
    internal ChestState StateFor(RangeModel model) {
        int atMax = Array.FindIndex(model.chests, c => c.link != null && c.link == chestAtMax);
        ChestState state = new([.. model.chests.Select(c => c.link == null || !full.Contains(c.link))]);

        return model.Normalise(state.WithAtMax(atMax));
    }

    /// <summary>
    /// Returns this scenario without unbalanced links: the analysis found that the player balanced it.
    /// </summary>
    internal ChestScenario Balanced() => imbalances.Count == 0 ? this : new ChestScenario(fullChests, chestAtMax, chests, []);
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
    /// The model of the last analysis whose deadlock search found no deadlock: a deadlock of a later analysis is explained by the changes since
    /// then. Used on the model thread.
    /// </summary>
    private RangeModel? balancedModel;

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
        List<ChestState> recheck = [.. table.scenarioHistory.Select(s => s.StateFor(newModel))];
        result = new RangeAnalysisResult(RangeAnalysisStatus.Waiting);
        task = RunAsync(newModel, recheck, table, page, currentGeneration, balancedModel, cancellation.Token);
    }

    /// <summary>
    /// Cancels the running analysis and forgets the results.
    /// </summary>
    internal void Stop() {
        Cancel();
        result = RangeAnalysisResult.waiting;
        finishedResult = null;
        previousSizing = null;
        balancedModel = null;
    }

    /// <summary>
    /// Explains why <paramref name="scenario"/> deadlocks, from <paramref name="root"/>, or by default from the link where the last change shows
    /// (<see cref="ChestScenario.explanationRoot"/>) or the first unbalanced link of the scenario. Returns <see langword="null"/> if the analysis
    /// was stopped, the link is not in the sheet, or the link cannot carry the imbalance of the scenario alone. Called on the model thread; it
    /// solves two linear programs of the sheet.
    /// </summary>
    public DeadlockExplanation? Explain(ChestScenario scenario, IProductionLink? root = null) {
        if (model is not RangeModel current) {
            return null;
        }

        IProductionLink? link = root ?? scenario.explanationRoot ?? scenario.imbalances.FirstOrDefault()?.link;
        int row = link == null ? -1 : Array.FindIndex(current.rowLinks, l => ProductionTable.SameLink(l, link));

        return row < 0 ? null : DeadlockExplanation.Create(current, scenario.StateFor(current), row);
    }

    /// <summary>Finds the cause of a deadlock; a failure of the solver only loses the explanation.</summary>
    private static (DeadlockCauseKind, DeadlockExplanation?) FindCause(RangeModel reference, RangeModel model, ChestState witness) {
        try {
            return DeadlockCause.Find(reference, model, witness);
        }
        catch (Exception ex) when (ex is not OperationCanceledException) {
            logger.Error(ex, "The cause of a deadlock could not be found");

            return (DeadlockCauseKind.Unknown, null);
        }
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
    /// deadlock that Stage B meets is reported if Stage A finds none.
    /// </summary>
    /// <param name="reference">The model of the last analysis without a deadlock, to explain a deadlock by the changes since then.</param>
    private async Task RunAsync(RangeModel model, List<ChestState> recheck, ProductionTable table, ProjectPage page, int currentGeneration,
        RangeModel? reference, CancellationToken token) {

        IModelThreadSwitcher switcher = page.owner.modelThreadSwitcher;
        // Shared with the background threads, under the lock.
        Lock gate = new();
        RangeAnalysisResult? sizingDeadlock = null;
        bool stageAFinished = false;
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
                stageA = await Task.Run(() => CreateResult(model, DeadlockProver.Run(model, recheck, token), reference), token);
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
                bool deadlock;

                lock (gate) {
                    deadlock = sizingDeadlock != null;
                }

                // The actual full-load speed is only meaningful when every state is balanced.
                if (!deadlock && stageA.status is RangeAnalysisStatus.NoDeadlockProven or RangeAnalysisStatus.NoDeadlockNotProven
                    && finalSizing.isFinished && model.chests.Any(c => c.hasExcess)) {

                    RangeSizing sized = finalSizing;

                    if (await Task.Run(() => FullLoadShare.Compute(model, sized.ColumnCapacities()), token) is double share) {
                        finalSizing = finalSizing.WithExcessShare(share);
                    }
                }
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
            // A cancellation stops Stage B too, but this method does not wait for it otherwise. Wait for it, so that its failure is not lost.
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

            // A deadlock that Stage B finds after Stage A found none: the model is not a reference after all.
            if (final.status is RangeAnalysisStatus.NoDeadlockProven or RangeAnalysisStatus.NoDeadlockNotProven) {
                balancedModel = model;
            }
            else if (balancedModel == model) {
                balancedModel = reference;
            }

            table.ApplyRangeAnalysisResult(final);
            page.ContentChanged(true);
        }

        void OnSizingDeadlock(StageAResult deadlock) {
            RangeAnalysisResult found = CreateResult(model, deadlock, reference);
            bool lateDeadlock;

            lock (gate) {
                sizingDeadlock = found;
                lateDeadlock = stageAFinished;
            }

            if (lateDeadlock) {
                _ = FinishDeadlockSearch(found);
            }
        }
    }

    /// <summary>
    /// Creates the result of Stage A for the UI. Runs on a background thread.
    /// </summary>
    /// <param name="reference">The model of the last analysis without a deadlock, or <see langword="null"/>.</param>
    private static RangeAnalysisResult CreateResult(RangeModel model, StageAResult stageA, RangeModel? reference) {
        switch (stageA.status) {
            case StageAStatus.Deadlock:
                // null-forgiving: a deadlock always has a witness and its solution.
                ChestState witness = stageA.witness!;
                var (cause, explanation) = reference == null ? (DeadlockCauseKind.Unknown, null) : FindCause(reference, model, witness);
                List<RangeRowImbalance> rows;

                if (explanation != null) {
                    // The imbalance where the change shows: the plan of the old sheet, and what of it no longer fits.
                    int root = explanation.root.row;
                    double amount = explanation.rootImbalance;
                    rows = model.rowLinks[root] == null ? [] : [new RangeRowImbalance(root, amount, explanation.root.production + explanation.root.consumption)];
                }
                else {
                    rows = ReportedImbalances(model, DescribeDeadlock(model, stageA.witnessSolution!));
                }

                List<RangeImbalance> imbalances = [.. rows.Select(i => new RangeImbalance(model.rowLinks[i.row]!, (float)i.amount))];
                ChestScenario scenario = CreateScenario(model, witness, imbalances, SolveImbalances(model, rows));

                return new RangeAnalysisResult(RangeAnalysisStatus.DeadlockFound) {
                    witness = scenario.WithCause(cause, explanation == null ? null : model.rowLinks[explanation.root.row]),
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
    /// Returns the description of a deadlocked state for the banner: among the solutions with the smallest imbalance Φ, the one whose
    /// unbalanced goods are the cheapest (the infeasibility diagnostics of the normal solve divide by the cost instead, so they prefer expensive
    /// goods). The phase-1 LP alone returns any of them, which often names a good that the sheet converts the surplus into. If the LP fails,
    /// the phase-1 solution is kept.
    /// </summary>
    internal static StateSolution DescribeDeadlock(RangeModel model, StateSolution phase1) {
        if (phase1.recipesPerSecond == null || !double.IsFinite(phase1.imbalance)) {
            return phase1;
        }

        // Half the threshold covers the rounding errors of Φ; the cheaper solution cannot move a reported amount (above the threshold) elsewhere.
        double budget = phase1.imbalance + (model.threshold / 2);
        using LimitedLp lp = new(model, LimitedObjective.ImbalanceCost, relaxedTolerance: false);

        if (lp.Solve(phase1.chestAmounts, budget, phase1.chestLimits) is not double[] cheapest) {
            return phase1;
        }

        double residual = model.Imbalance(cheapest, phase1.chestAmounts, phase1.chestLimits, false);

        // The direct imbalance of the cheapest solution must still be the smallest one (within the solver's precision).
        if (residual > Math.Max(budget, phase1.residual) * (1 + 1e-3)) {
            return phase1;
        }

        return phase1 with { residual = residual, recipesPerSecond = cheapest };
    }

    /// <summary>
    /// Creates the scenario of a state of <paramref name="model"/>. Runs on any thread: the amounts come from the model, not from the links.
    /// </summary>
    /// <param name="state">The state of the chests.</param>
    /// <param name="imbalances">For a deadlock: the links that the sheet cannot balance in this state.</param>
    /// <param name="solveImbalances">For a deadlock: the imbalances that the normal solve of the scenario allows, or <see langword="null"/> for
    /// exactly the <paramref name="imbalances"/>.</param>
    internal static ChestScenario CreateScenario(RangeModel model, ChestState state, IReadOnlyList<RangeImbalance> imbalances,
        IReadOnlyList<RangeImbalance>? solveImbalances = null) {

        List<ProductionLink> full = [];
        List<(ProductionLink link, float min, float fullLoad, float max)> chests = [];
        ProductionLink? atMax = null;

        for (int i = 0; i < model.chests.Length; i++) {
            RangeChest chest = model.chests[i];

            if (chest.link is ProductionLink link) {
                chests.Add((link, (float)chest.min, (float)chest.fullLoad, (float)chest.max));

                if (!state.IsRequesting(i)) {
                    full.Add(link);
                }
                else if (i == state.atMax) {
                    atMax = link;
                }
            }
        }

        return new ChestScenario(full, atMax, chests, imbalances, solveImbalances);
    }
}
