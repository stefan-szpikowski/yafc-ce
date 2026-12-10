using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Channels;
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
    /// <summary>A combination of full chests in which a desired product (or another goal) gets nothing was found.</summary>
    StallFound,
    /// <summary>Nothing stalls, but a combination of full chests that the sheet cannot balance was found: its goals get less.</summary>
    SlowdownFound,
    /// <summary>Every combination of full chests can be balanced, and this is proven.</summary>
    BalanceProven,
    /// <summary>
    /// No unbalanced scenario was found, but the single chests do not prove that there is none; see
    /// <see cref="RangeAnalysisResult.noStallProven"/>.
    /// </summary>
    BalanceNotProven,
    /// <summary>The analysis failed; see <see cref="RangeAnalysisResult.error"/>.</summary>
    Failed,
}

/// <summary>
/// One link that the sheet cannot balance in an unbalanced state.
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

    /// <param name="running"><see langword="true"/> for the best witness found so far by an analysis that still runs.</param>
    internal RangeAnalysisResult(RangeAnalysisStatus status, bool running = false) {
        this.status = status;
        isRunning = running || status is RangeAnalysisStatus.Waiting or RangeAnalysisStatus.Analysing;
    }

    public RangeAnalysisStatus status { get; }
    /// <summary>
    /// <see langword="true"/> if the analysis has not finished yet. The result may still have a <see cref="witness"/>: the best one found so
    /// far.
    /// </summary>
    public bool isRunning { get; }
    /// <summary>
    /// For <see cref="RangeAnalysisStatus.StallFound"/> and <see cref="RangeAnalysisStatus.SlowdownFound"/>: the unbalanced state, with its full
    /// chests and its unbalanced links: the stall with the fewest full chests, or the worst slowdown that was found.
    /// </summary>
    public ChestScenario? witness { get; init; }
    /// <summary><see langword="true"/> if no desired product stalls in any scenario, and this is proven.</summary>
    public bool noStallProven { get; init; }
    /// <summary>The goal rows that can stall (<see cref="StageAResult.stallingGoals"/>), for the evaluation of other scenarios, or
    /// <see langword="null"/> if they are not known.</summary>
    internal int[]? stallingGoals { get; init; }
    /// <summary>
    /// The scenario that the sheet showed when the analysis started, <see cref="ChestScenario.analysed"/>, or <see langword="null"/> for the base
    /// scenario or a result that is not final.
    /// </summary>
    public ChestScenario? shown { get; init; }
    /// <summary>The base scenario (all chests requesting), analysed, or <see langword="null"/> for a result that is not final.</summary>
    public ChestScenario? baseScenario { get; init; }
    /// <summary>For <see cref="RangeAnalysisStatus.Failed"/>: the error message.</summary>
    public string? error { get; init; }
    /// <summary>
    /// The sizing (Stage B) so far, or <see langword="null"/> before its first results. It continues after the search for unbalanced scenarios
    /// has finished, until <see cref="RangeSizing.isFinished"/>.
    /// </summary>
    public RangeSizing? sizing { get; init; }
    /// <summary>
    /// No scenario has a lower share λ* (<see cref="ChestScenario.share"/>) than this, and this is proven; 0 until more is proven. The narrowing
    /// of the worst slowdown (<see cref="SlowdownBound"/>) raises it towards the share of the worst scenario after the search for unbalanced
    /// scenarios, while the sizing runs, and after it.
    /// </summary>
    public double shareBound { get; init; }

    /// <summary>
    /// Returns this result with another <see cref="sizing"/> and <see cref="shareBound"/>. A bound of 1 proves that every scenario balances.
    /// </summary>
    internal RangeAnalysisResult With(RangeSizing? newSizing, double newShareBound)
        => new(status == RangeAnalysisStatus.BalanceNotProven && newShareBound >= 1 ? RangeAnalysisStatus.BalanceProven : status, isRunning) {
            witness = witness,
            noStallProven = noStallProven,
            stallingGoals = stallingGoals,
            shown = shown,
            baseScenario = baseScenario,
            error = error,
            sizing = newSizing,
            shareBound = newShareBound,
        };
}

/// <summary>
/// A state of the chests that the sheet shows instead of the nominal state, in which all chests request: some chests are full, and their
/// desired products have their minimum amount. It is never saved or recorded in the undo history.
/// </summary>
public sealed class ChestScenario {
    private readonly HashSet<IOutputChest> full;
    private readonly (IOutputChest link, float min, float max)[] chests;

    /// <param name="fullChests">The desired products and group goals whose chests are full.</param>
    /// <param name="chests">All chests of the analysed sheet or group, with the amounts at the time, to notice when the player edits them.</param>
    /// <param name="imbalances">For an unbalanced scenario: the links that the sheet cannot balance in this state.</param>
    /// <param name="solveImbalances">The imbalances that the normal solve of this scenario allows (see <see cref="solveImbalances"/>), or
    /// <see langword="null"/> for exactly the <paramref name="imbalances"/>.</param>
    /// <param name="analysed">See <see cref="analysed"/>.</param>
    internal ChestScenario(IEnumerable<IOutputChest> fullChests, IEnumerable<(IOutputChest link, float min, float max)> chests,
        IReadOnlyList<RangeImbalance> imbalances, IReadOnlyList<RangeImbalance>? solveImbalances = null, bool analysed = false) {

        this.chests = [.. chests];
        full = [.. fullChests];
        this.fullChests = [.. this.chests.Select(c => c.link).Where(full.Contains)];
        requestingChests = [.. this.chests.Where(c => c.min < c.max && !full.Contains(c.link)).Select(c => c.link)];
        this.imbalances = imbalances;
        this.solveImbalances = solveImbalances ?? imbalances;
        this.analysed = analysed;
    }

    /// <summary>The desired products and group goals whose chests are full, in the order of the sheet.</summary>
    public IReadOnlyList<IOutputChest> fullChests { get; }

    /// <summary>The desired products and group goals whose chests can be full (their minimum is below their amount) but request, in the order of
    /// the sheet.</summary>
    public IReadOnlyList<IOutputChest> requestingChests { get; }

    /// <summary>
    /// <see langword="true"/> if the range analysis evaluated this scenario with these amounts: it is unbalanced exactly when it has
    /// <see cref="imbalances"/>. A scenario that the player picks, or that an edit changed, is not analysed yet.
    /// </summary>
    public bool analysed { get; }

    /// <summary>For an unbalanced scenario: <see langword="true"/> if a desired product (or another goal) gets nothing in it.</summary>
    public bool stall { get; init; }

    /// <summary>
    /// For an unbalanced scenario without a stall: the share of its amount that every goal gets at an equal split (λ*), or NaN if unknown.
    /// </summary>
    public double share { get; init; } = double.NaN;

    /// <summary>For an unbalanced scenario: the goals that get nothing, or for a slowdown the goals that get the lowest share.</summary>
    public IReadOnlyList<IProductionLink> slowestGoals { get; init; } = [];

    /// <summary>
    /// For an unbalanced scenario: the links that the sheet cannot balance in this state, the largest imbalance first. The normal solve may accept such a
    /// small imbalance within its tolerance, so the scenario view marks these links itself.
    /// </summary>
    public IReadOnlyList<RangeImbalance> imbalances { get; }

    /// <summary>
    /// For an unbalanced scenario: the imbalances that the normal solve of this scenario allows: the <see cref="imbalances"/>, each larger by a small margin.
    /// The analysis found the smallest imbalance, so a solve that allows exactly it has only solutions on the edge of its bounds, and its
    /// rounding errors can leave it without any. The noise that the analysis does not report is within the tolerance of the solve.
    /// </summary>
    internal IReadOnlyList<RangeImbalance> solveImbalances { get; }

    /// <summary>Returns <see langword="true"/> if the chest of this desired product or group goal is full in this scenario.</summary>
    public bool IsFull(IOutputChest chest) => full.Contains(chest);

    /// <summary>Returns <see langword="true"/> if <paramref name="other"/> has the same full chests.</summary>
    public bool SameState(ChestScenario? other) => other != null && full.SetEquals(other.full);

    /// <summary>
    /// Returns <see langword="true"/> if this unbalanced scenario is worse than <paramref name="other"/>: a stall is worse than a slowdown, and
    /// a slowdown with a lower share is worse (beyond the noise of the solver, <see cref="ShareLp.Noise"/>).
    /// </summary>
    public bool IsWorseThan(ChestScenario other) => stall ? !other.stall : !other.stall && share < other.share - ShareLp.Noise;

    /// <summary>
    /// Returns <see langword="true"/> if the player changed the amount of a chest or removed it since this scenario was created.
    /// </summary>
    internal bool IsStale() => chests.Any(c => c.link.rangeMin != c.min || c.link.amount != c.max || !c.link.exists);

    /// <summary>
    /// Returns this scenario as a state of <paramref name="model"/>: for each chest, <see langword="true"/> if it requests.
    /// </summary>
    internal bool[] StateFor(RangeModel model) => [.. model.chests.Select(c => c.link == null || !full.Contains(c.link))];
}

/// <summary>
/// Runs the range analysis of one sheet in the background, and keeps its latest result. A new model cancels the running analysis,
/// unless it describes the same problem.
/// See https://github.com/Yafc-CE/yafc-ce/issues/792.
/// </summary>
public sealed class RangeAnalysis {
    private static readonly ILogger logger = Logging.GetLogger<RangeAnalysis>();

    /// <summary>How long the sheet must stay unchanged before the analysis starts.</summary>
    internal static TimeSpan debounce { get; set; } = TimeSpan.FromMilliseconds(300);
    /// <summary>
    /// How long the analysis keeps the best witness found so far to itself. A quick analysis then shows only its final witness, so the banner does
    /// not flicker; after this time each better witness is shown at once.
    /// </summary>
    internal static TimeSpan progressDelay { get; set; } = TimeSpan.FromSeconds(2);
    /// <summary>
    /// The margin of an imbalance that the normal solve of an unbalanced scenario allows, as a fraction of the scale of its link: the production
    /// plus the consumption, plus the imbalance (see <see cref="SolveImbalances"/>). The model stores the coefficients as float (about 6e-8
    /// relative precision).
    /// </summary>
    private const double SolveMarginOfThroughput = 1e-5;

    private CancellationTokenSource? cancellation;
    private int generation;

    /// <summary>The latest result. It is replaced (never modified) on the model thread.</summary>
    public RangeAnalysisResult result { get; private set; } = RangeAnalysisResult.waiting;

    /// <summary>
    /// The latest finished result, or the best witness found so far by the running analysis, or <see langword="null"/>. After an edit that changes the
    /// problem it is <see langword="null"/> until the new analysis has a witness or finishes.
    /// </summary>
    public RangeAnalysisResult? finishedResult { get; private set; }

    /// <summary>
    /// The latest sizing: of the running analysis, or, until it has one, of the previous analysis (then it may be out of date). It is
    /// <see langword="null"/> before the first one.
    /// </summary>
    public RangeSizing? latestSizing => result.sizing ?? previousSizing;

    /// <summary>
    /// The latest sizing that any analysis of this sheet published. A finished search for unbalanced scenarios of a restarted analysis can come
    /// before its first sizing; without this, the sheet would lose its worst cases (and change its layout) until then.
    /// </summary>
    private RangeSizing? previousSizing;

    /// <summary>The running analysis, for tests.</summary>
    internal Task task { get; private set; } = Task.CompletedTask;

    /// <summary>The latest evaluation of a scenario that the player picked (<see cref="EvaluateShown"/>), for tests.</summary>
    internal Task shownTask { get; private set; } = Task.CompletedTask;

    /// <summary>The scenario of <see cref="shownTask"/>, so that each scenario is evaluated once.</summary>
    private ChestScenario? evaluating;

    /// <summary>The goals that can stall, from the finished analysis of the current model, or <see langword="null"/>.</summary>
    private int[]? stallingGoals;

    /// <summary>The model of the current analysis, or <see langword="null"/> if it was stopped.</summary>
    internal RangeModel? model { get; private set; }

    /// <summary>
    /// The witness of this analysis that the player opened from the banner, or <see langword="null"/>. The banner keeps leading to it, also when a
    /// simpler stall is found later; a worse witness gets a link of its own. A new analysis (after an edit) forgets it.
    /// </summary>
    public ChestScenario? viewedWitness { get; internal set; }

    /// <summary>
    /// Starts the analysis of <paramref name="newModel"/>, unless the current analysis is of the same problem. Then only a scenario that the
    /// player picked is evaluated. Called on the model thread after the sheet was built for the normal solve.
    /// </summary>
    internal void Update(RangeModel newModel, ProductionTable table, ProjectPage page) {
        if (model != null) {
            string? difference = model.Difference(newModel);

            if (difference == null) {
                if (table.scenario is { analysed: false } shown && shown != evaluating) {
                    EvaluateShown(model, shown, table, page);
                }

                return;
            }

            logger.Information("The range analysis starts again, because the problem changed: {Difference}", difference);
        }

        Cancel();
        // The sheet changed, so the old result may be wrong: the banner shows the new analysis from the start.
        finishedResult = null;
        model = newModel;
        cancellation = new CancellationTokenSource();
        int currentGeneration = ++generation;
        // Check the scenarios that the player knows first, so the banner keeps showing them while they are still unbalanced.
        List<bool[]> recheck = [.. table.scenarioHistory.Select(s => s.StateFor(newModel))];
        bool[]? shownState = table.scenario?.StateFor(newModel);
        result = new RangeAnalysisResult(RangeAnalysisStatus.Waiting);
        task = RunAsync(newModel, recheck, shownState, table, page, currentGeneration, cancellation.Token);
    }

    /// <summary>
    /// Evaluates a scenario that the player picked while the analysis of the same problem runs or after it finished, and applies the result to
    /// the sheet if it still shows that scenario. This is one linear program, so it is not cancelled.
    /// </summary>
    private void EvaluateShown(RangeModel model, ChestScenario shown, ProductionTable table, ProjectPage page) {
        evaluating = shown;
        int currentGeneration = generation;
        bool[] state = shown.StateFor(model);
        int[]? goals = stallingGoals;
        shownTask = EvaluateAsync();

        async Task EvaluateAsync() {
            ChestScenario evaluated;

            try {
                evaluated = await Task.Run(() => Evaluate(model, state, goals));
            }
            catch (Exception ex) {
                logger.Error(ex, "The evaluation of a scenario failed");

                return;
            }

            await page.owner.modelThreadSwitcher.SwitchToForeground();

            if (currentGeneration == generation) {
                table.ApplyScenarioEvaluation(evaluated);
            }
        }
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
        viewedWitness = null;
        evaluating = null;
        stallingGoals = null;
        generation++;
    }

    /// <summary>
    /// Runs Stage A (the search for unbalanced scenarios) and Stage B (the sizing) in parallel, and publishes their results on the model thread.
    /// After its own search, the thread of Stage A narrows the worst slowdown from below (<see cref="SlowdownBound"/>), and another one ranks the
    /// unbalanced states that Stage B and the narrowing meet, and publishes each worse witness.
    /// </summary>
    private async Task RunAsync(RangeModel model, List<bool[]> recheck, bool[]? shownState, ProductionTable table, ProjectPage page,
        int currentGeneration, CancellationToken token) {

        IModelThreadSwitcher switcher = page.owner.modelThreadSwitcher;
        // The best witness so far, kept until progressDelay has passed (late).
        object gate = new();
        RangeAnalysisResult? pending = null;
        bool late = false;
        // The unbalanced states that Stage B and the narrowing meet, for the ranking.
        Channel<bool[]> unbalancedStates = Channel.CreateUnbounded<bool[]>(new UnboundedChannelOptions { SingleReader = true });
        Task ranking = Task.CompletedTask;
        Task narrowing = Task.CompletedTask;
        // Only used on the model thread.
        RangeSizing? sizing = null;
        double shareBound = 0;
        Task<RangeSizing>? stageB = null;
        bool stageBObserved = false;

        try {
            await Task.Delay(debounce, token);
            await Publish(new RangeAnalysisResult(RangeAnalysisStatus.Analysing));
            _ = PublishAfterDelay();
            stageB = Task.Run(() => {
                using SizingSearch search = new(model, recheck, s => _ = PublishSizing(s), s => unbalancedStates.Writer.TryWrite(s), token);

                return search.Run();
            }, token);

            StageAResult? stageA = null;
            RangeAnalysisResult stageAResult;

            try {
                (stageA, stageAResult) = await Task.Run(() => {
                    StageAResult found = BalanceProver.Run(model, recheck, token, Progress);

                    return (found, CreateResult(model, found, shownState));
                }, token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException) {
                logger.Error(ex, "The search for unbalanced scenarios failed");
                stageAResult = new RangeAnalysisResult(RangeAnalysisStatus.Failed) { error = ex.Message };
            }

            await PublishStageA(stageAResult);

            // A stall is the worst witness already, and a proof leaves no unbalanced state to rank.
            if (stageA?.status is StageAStatus.Slowdown or StageAStatus.NotProven) {
                SlowdownBound bound = new(model, stageA.witness);
                ranking = Task.Run(() => RankUnbalancedStates(stageA, stageAResult, bound), token);
                narrowing = Task.Run(() => bound.Run(b => _ = PublishBound(b), s => unbalancedStates.Writer.TryWrite(s), token), token);
            }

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
            // The ranking ends when both sources of unbalanced states have ended; a failure of the narrowing is logged below.
            _ = await Task.WhenAny(narrowing);
            _ = unbalancedStates.Writer.TryComplete();
            await ranking;
        }
        catch (OperationCanceledException) {
            return;
        }
        finally {
            // A cancellation stops Stage B and the ranking too, but this method does not wait for them otherwise. Wait for them, so that their
            // failures are not lost.
            if (stageB != null && !stageBObserved) {
                await Observe(stageB, "The sizing of the range analysis failed");
            }

            await Observe(narrowing, "The narrowing of the worst slowdown failed");
            _ = unbalancedStates.Writer.TryComplete();
            await Observe(ranking, "The ranking of the unbalanced states failed");
        }

        async Task Publish(RangeAnalysisResult progress) {
            await switcher.SwitchToForeground();

            if (currentGeneration == generation && result.isRunning) {
                result = progress.With(sizing, shareBound);

                if (progress.witness != null) {
                    finishedResult = result;
                    table.ApplyBaseEvaluation();
                }

                table.chestMode.ReportChange();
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
            RangeAnalysisResult updated = result.With(sizing, shareBound);

            if (finishedResult == result) {
                finishedResult = updated;
            }

            result = updated;

            if (newSizing.isFinished) {
                table.ApplyRangeSizing();
            }

            table.chestMode.ReportChange();
        }

        // Publishes the result of Stage A, and then each worse witness of the ranking.
        async Task PublishStageA(RangeAnalysisResult final) {
            await switcher.SwitchToForeground();

            if (currentGeneration != generation) {
                return;
            }

            result = final.With(sizing, shareBound);
            finishedResult = result;
            stallingGoals = final.stallingGoals;
            table.ApplyScenarioEvaluation(final.shown);
            table.ApplyBaseEvaluation();
            table.chestMode.ReportChange();
        }

        async Task PublishBound(double bound) {
            await switcher.SwitchToForeground();

            if (currentGeneration != generation || bound <= shareBound) {
                return;
            }

            shareBound = bound;
            RangeAnalysisResult updated = result.With(sizing, shareBound);

            if (finishedResult == result) {
                finishedResult = updated;
            }

            result = updated;
            table.chestMode.ReportChange();
        }

        // Runs on a background thread. Each witness is published without waiting, so that the ranking does not continue on the model thread. The
        // narrowing stops at each witness.
        async Task RankUnbalancedStates(StageAResult best, RangeAnalysisResult published, SlowdownBound bound) {
            using Phase1Lp real = new(model, RangeCopy.Real);
            using Phase1Lp cone = BalanceProver.CreateCone(model);
            using ShareLp shares = new(model);

            await foreach (bool[] state in unbalancedStates.Reader.ReadAllAsync(token)) {
                if (best.status == StageAStatus.Stall) {
                    // The ranking found a stall, which only a sheet without the proof that nothing stalls can have.
                    return;
                }

                if (BalanceProver.RankState(model, real, cone, shares, state, best, token) is not StageAResult worse) {
                    continue;
                }

                best = worse;
                bound.AddWitness(worse.witness!); // null-forgiving: the ranking returns only witnesses.
                _ = PublishStageA(new RangeAnalysisResult(StatusOf(worse.status)) {
                    witness = Scenario(model, worse.witness!, worse.description!), // null-forgiving: the ranking returns only witnesses.
                    shown = published.shown,
                    baseScenario = published.baseScenario,
                    noStallProven = worse.noStallProven,
                    stallingGoals = worse.stallingGoals,
                });
            }
        }

        // Called on the thread of the analysis.
        void Progress(StageAResult best) {
            RangeAnalysisResult progress = new(StatusOf(best.status), running: true) {
                witness = Scenario(model, best.witness!, best.description!), // null-forgiving: the progress is always a witness.
            };
            bool now;

            lock (gate) {
                pending = progress;
                now = late;
            }

            if (now) {
                _ = PublishPending();
            }
        }

        async Task PublishAfterDelay() {
            try {
                await Task.Delay(progressDelay, token);
            }
            catch (OperationCanceledException) {
                return;
            }

            lock (gate) {
                late = true;
            }

            await PublishPending();
        }

        async Task PublishPending() {
            RangeAnalysisResult? progress;

            lock (gate) {
                progress = pending;
                pending = null;
            }

            if (progress != null) {
                await Publish(progress);
            }
        }
    }

    /// <summary>Waits for a background task that may fail or be cancelled, and logs its failure.</summary>
    private static async Task Observe(Task task, string message) {
        try {
            await task;
        }
        catch (OperationCanceledException) {
            // The task stopped at the cancellation.
        }
        catch (Exception ex) {
            logger.Error(ex, message);
        }
    }

    private static RangeAnalysisStatus StatusOf(StageAStatus status) => status switch {
        StageAStatus.Stall => RangeAnalysisStatus.StallFound,
        StageAStatus.Slowdown => RangeAnalysisStatus.SlowdownFound,
        StageAStatus.Proven => RangeAnalysisStatus.BalanceProven,
        _ => RangeAnalysisStatus.BalanceNotProven,
    };

    /// <param name="shownState">The state of the scenario that the sheet showed when the analysis started, or <see langword="null"/> for the
    /// base scenario.</param>
    private static RangeAnalysisResult CreateResult(RangeModel model, StageAResult stageA, bool[]? shownState) {
        // null-forgiving: an unbalanced result always has a witness and its description.
        ChestScenario? witness = stageA.status is StageAStatus.Stall or StageAStatus.Slowdown
            ? Scenario(model, stageA.witness!, stageA.description!) : null;
        ChestScenario? EvaluateUnlessWitness(bool[] state) => witness != null && state.SequenceEqual(stageA.witness!) ? witness
            : Evaluate(model, state, stageA.stallingGoals);

        return new RangeAnalysisResult(StatusOf(stageA.status)) {
            witness = witness,
            shown = shownState == null ? null : EvaluateUnlessWitness(shownState),
            baseScenario = EvaluateUnlessWitness(BalanceProver.AllRequesting(model.chests.Length)),
            noStallProven = stageA.noStallProven,
            stallingGoals = stageA.stallingGoals,
        };
    }

    /// <summary>
    /// Evaluates one state with its own linear programs (<see cref="BalanceProver.Describe"/>).
    /// </summary>
    /// <param name="stallingGoals">The goals that can stall, or <see langword="null"/> if they are not known yet.</param>
    private static ChestScenario Evaluate(RangeModel model, bool[] state, int[]? stallingGoals) {
        using Phase1Lp real = new(model, RangeCopy.Real);
        using Phase1Lp cone = BalanceProver.CreateCone(model);
        using ShareLp shares = new(model);

        return Scenario(model, state, BalanceProver.Describe(model, real, cone, shares, state, stallingGoals));
    }

    /// <summary>
    /// Returns a described state as a scenario of the sheet: with the reported imbalances if it is unbalanced, without them if it is balanced,
    /// and not <see cref="ChestScenario.analysed"/> if the solver failed.
    /// </summary>
    private static ChestScenario Scenario(RangeModel model, bool[] state, StateDescription description) {
        var (full, chests) = ScenarioChests(model, state);
        StateSolution solution = description.solution;

        if (solution.status != StateClass.Unbalanced) {
            return new ChestScenario(full, chests, [], analysed: solution.status == StateClass.Balanced);
        }

        List<RangeRowImbalance> rows = ReportedImbalances(model, DescribeImbalance(model, solution));
        List<RangeImbalance> imbalances = [.. rows.Select(i => new RangeImbalance(model.rowLinks[i.row]!, (float)i.amount))];

        return new ChestScenario(full, chests, imbalances, SolveImbalances(model, rows), analysed: true) {
            stall = description.stall,
            share = description.share,
            slowestGoals = [.. description.slowestGoals.Select(row => model.rowLinks[row]).OfType<IProductionLink>()],
        };
    }

    /// <summary>Returns a state that Stage B sized as a scenario of the sheet: balanced, and <see cref="ChestScenario.analysed"/>.</summary>
    internal static ChestScenario BalancedScenario(RangeModel model, bool[] state) {
        var (full, chests) = ScenarioChests(model, state);

        return new ChestScenario(full, chests, [], analysed: true);
    }

    /// <summary>
    /// Returns the full chests of a state and all chests with their amounts, for a <see cref="ChestScenario"/>. Runs on any thread: the amounts
    /// come from the model, not from the links.
    /// </summary>
    private static (List<IOutputChest> full, List<(IOutputChest link, float min, float max)> chests) ScenarioChests(RangeModel model, bool[] state) {
        List<IOutputChest> full = [];
        List<(IOutputChest link, float min, float max)> chests = [];

        for (int i = 0; i < model.chests.Length; i++) {
            if (model.chests[i].link is IOutputChest link) {
                chests.Add((link, (float)model.chests[i].min, (float)model.chests[i].max));

                if (!state[i]) {
                    full.Add(link);
                }
            }
        }

        return (full, chests);
    }

    /// <summary>
    /// Returns the imbalances of an unbalanced state that the result reports, the largest first: those of rows with a link above the threshold.
    /// The rows below it are rounding errors of the solver, unless the imbalance is spread over links that are each below the threshold; then
    /// the largest one is reported.
    /// </summary>
    private static List<RangeRowImbalance> ReportedImbalances(RangeModel model, StateSolution solution) {
        List<RangeRowImbalance> rows = [.. Phase1Lp.Imbalances(model, solution).Where(i => model.rowLinks[i.row] != null)];
        List<RangeRowImbalance> reported = [.. rows.Where(i => Math.Abs(i.amount) > model.threshold)];

        return reported.Count > 0 || rows.Count == 0 ? reported : [rows[0]];
    }

    /// <summary>
    /// Returns the imbalances that the normal solve of an unbalanced scenario allows (<see cref="ChestScenario.solveImbalances"/>): each reported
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
    /// Returns the description of an unbalanced state for the banner: among the solutions with the smallest imbalance Φ, the one whose
    /// unbalanced goods are the cheapest (the infeasibility diagnostics of the normal solve divide by the cost instead, so they prefer expensive
    /// goods). The phase-1 LP alone returns any of them, which often names a good that the sheet converts the surplus into. If the LP fails,
    /// the phase-1 solution is kept.
    /// </summary>
    internal static StateSolution DescribeImbalance(RangeModel model, StateSolution phase1) {
        if (phase1.recipesPerSecond == null || !double.IsFinite(phase1.imbalance)) {
            return phase1;
        }

        // Half the threshold covers the rounding errors of Φ; the cheaper solution cannot move a reported amount (above the threshold) elsewhere.
        double budget = phase1.imbalance + (model.threshold / 2);
        using LimitedLp lp = new(model, LimitedObjective.ImbalanceCost, relaxedTolerance: false);

        if (lp.Solve(phase1.chestAmounts, budget) is not double[] cheapest) {
            return phase1;
        }

        double residual = model.Imbalance(cheapest, phase1.chestAmounts, RangeCopy.Real);

        // The direct imbalance of the cheapest solution must still be the smallest one (within the solver's precision).
        if (residual > Math.Max(budget, phase1.residual) * (1 + 1e-3)) {
            return phase1;
        }

        return phase1 with { residual = residual, recipesPerSecond = cheapest };
    }
}
