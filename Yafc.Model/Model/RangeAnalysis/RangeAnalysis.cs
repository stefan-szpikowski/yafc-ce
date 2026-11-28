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
    /// <summary>The analysis is running; see <see cref="RangeAnalysisResult.step"/>.</summary>
    Analysing,
    /// <summary>A combination of full chests that the sheet cannot balance was found.</summary>
    DeadlockFound,
    /// <summary>No combination of full chests deadlocks, and this is proven.</summary>
    NoDeadlockProven,
    /// <summary>No deadlock was found, but the proof did not finish; see <see cref="RangeAnalysisResult.boundFactor"/>.</summary>
    NoDeadlockNotProven,
    /// <summary>The analysis failed; see <see cref="RangeAnalysisResult.error"/>.</summary>
    Failed,
}

/// <summary>
/// The step that a running range analysis is in.
/// </summary>
public enum RangeAnalysisStep {
    /// <summary>Checking the states with one requesting chest (fast).</summary>
    SingleChests,
    /// <summary>Searching all combinations of chests (may take long).</summary>
    Proof,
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

    internal RangeAnalysisResult(RangeAnalysisStatus status, RangeAnalysisStep step = RangeAnalysisStep.SingleChests) {
        this.status = status;
        this.step = step;
    }

    public RangeAnalysisStatus status { get; }
    /// <summary>The step of a running analysis.</summary>
    public RangeAnalysisStep step { get; }
    /// <summary><see langword="true"/> if the analysis has not finished yet.</summary>
    public bool isRunning => status is RangeAnalysisStatus.Waiting or RangeAnalysisStatus.Analysing;
    /// <summary>For <see cref="RangeAnalysisStatus.DeadlockFound"/>: the deadlocked state, with its full chests and its unbalanced links.</summary>
    public ChestScenario? witness { get; init; }
    /// <summary>
    /// A proven upper bound of the imbalance of every state, as a multiple of the item deadlock tolerance (K in the status of the deadlock search), or infinity if there is
    /// no bound.
    /// </summary>
    public double boundFactor { get; init; } = double.PositiveInfinity;
    /// <summary><see langword="true"/> if the full proof was needed but the MILP solver (SCIP) is not available.</summary>
    public bool proofSolverUnavailable { get; init; }
    /// <summary>For <see cref="RangeAnalysisStatus.Failed"/>: the error message.</summary>
    public string? error { get; init; }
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

    /// <summary>The running analysis, for tests.</summary>
    internal Task task { get; private set; } = Task.CompletedTask;

    /// <summary>The model of the current analysis, or <see langword="null"/> if it was stopped.</summary>
    internal RangeModel? model { get; private set; }

    /// <summary>
    /// Starts the analysis of <paramref name="newModel"/>, unless the current analysis is of the same problem. Called on the model thread
    /// after the sheet was built for the normal solve.
    /// </summary>
    internal void Update(RangeModel newModel, ProductionTable table, ProjectPage page) {
        if (model != null && model.SameAs(newModel)) {
            return;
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

    private async Task RunAsync(RangeModel model, List<bool[]> recheck, ProductionTable table, ProjectPage page, int currentGeneration,
        CancellationToken token) {

        IModelThreadSwitcher switcher = page.owner.modelThreadSwitcher;
        RangeAnalysisResult final;

        try {
            await Task.Delay(debounce, token);
            await Publish(new RangeAnalysisResult(RangeAnalysisStatus.Analysing));
            StageAResult stageA = await Task.Run(() => DeadlockProver.Run(model, proofTimeLimit, recheck,
                step => _ = Publish(new RangeAnalysisResult(RangeAnalysisStatus.Analysing, step)), token), token);
            final = CreateResult(model, stageA);
        }
        catch (OperationCanceledException) {
            return;
        }
        catch (Exception ex) {
            logger.Error(ex, "The range analysis failed");
            final = new RangeAnalysisResult(RangeAnalysisStatus.Failed) { error = ex.Message };
        }

        await switcher.SwitchToForeground();

        if (currentGeneration != generation) {
            return;
        }

        result = final;
        finishedResult = final;
        table.ApplyRangeAnalysisResult(final);
        page.ContentChanged(true);

        async Task Publish(RangeAnalysisResult progress) {
            await switcher.SwitchToForeground();

            if (currentGeneration == generation && result.isRunning) {
                result = progress;
                page.ContentChanged(true);
            }
        }
    }

    private static RangeAnalysisResult CreateResult(RangeModel model, StageAResult stageA) {
        double boundFactor = stageA.bound / model.threshold;

        switch (stageA.status) {
            case StageAStatus.Deadlock:
                // null-forgiving: a deadlock always has a witness and its solution.
                bool[] witness = stageA.witness!;
                List<ProductionLink> full = [];
                List<(ProductionLink link, float min, float max)> chests = [];

                for (int i = 0; i < model.chests.Length; i++) {
                    // The amounts come from the model, not from the links: this runs on a background thread.
                    if (model.chests[i].link is ProductionLink link) {
                        chests.Add((link, (float)model.chests[i].min, (float)model.chests[i].max));

                        if (!witness[i]) {
                            full.Add(link);
                        }
                    }
                }

                // The solution has numerical noise in many rows (about 1e-9 per hour); report only the imbalances that matter.
                List<RangeRowImbalance> rows = [.. Phase1Lp.Imbalances(model, stageA.witnessSolution!)
                    .Where(i => i.weightedAmount >= model.threshold * ReportedImbalance && model.rowLinks[i.row] != null)];
                List<RangeImbalance> imbalances = [.. rows.Select(i => new RangeImbalance(model.rowLinks[i.row]!, (float)i.amount))];

                return new RangeAnalysisResult(RangeAnalysisStatus.DeadlockFound) {
                    witness = new ChestScenario(full, chests, imbalances, SolveImbalances(model, rows)),
                };
            case StageAStatus.Proven:
                return new RangeAnalysisResult(RangeAnalysisStatus.NoDeadlockProven) { boundFactor = boundFactor };
            default:
                return new RangeAnalysisResult(RangeAnalysisStatus.NoDeadlockNotProven) {
                    boundFactor = boundFactor,
                    proofSolverUnavailable = stageA.milpUnavailable,
                };
        }
    }

    /// <summary>
    /// Returns the imbalances that the normal solve of a deadlocked scenario allows (<see cref="ChestScenario.solveImbalances"/>): each reported
    /// imbalance, larger by the noise level of the tolerance (<see cref="ReportedImbalance"/>) or by the precision of the row's numbers
    /// (<see cref="SolveMarginOfThroughput"/>), whichever is larger. The second one keeps the margin above the rounding errors when the player
    /// sets a small tolerance.
    /// </summary>
    /// <param name="rows">The reported imbalances, all on rows with a link.</param>
    private static List<RangeImbalance> SolveImbalances(RangeModel model, List<RangeRowImbalance> rows) {
        List<RangeImbalance> imbalances = [];

        foreach (var imbalance in rows) {
            double tolerance = model.threshold / model.rowWeights[imbalance.row];
            // The amount itself is in the scale, because the solve rounds it to float too (a shortage of a full chest that nothing produces).
            double scale = imbalance.throughput + Math.Abs(imbalance.amount);
            double margin = Math.Max(tolerance * ReportedImbalance, scale * SolveMarginOfThroughput);
            // null-forgiving: the caller keeps only the rows with a link.
            imbalances.Add(new RangeImbalance(model.rowLinks[imbalance.row]!, (float)(imbalance.amount + (Math.Sign(imbalance.amount) * margin))));
        }

        return imbalances;
    }
}
