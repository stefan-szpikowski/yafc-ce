using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;
using Yafc.I18n;

namespace Yafc.Model.Tests.Model;

[Collection("LuaDependentTests")]
public class ProductionTableRangeTests {
    private sealed record Sheet(Project project, ProjectPage page, ProductionTable table, ProductionLink a, ProductionLink b, ProductionLink waste) {
        public RecipeRow Row(string recipe) => table.recipes.Single(r => r.recipe.target.name == recipe);
    }

    /// <summary>Creates an empty sheet with the Lua data of the calling test. Its range analysis starts without a delay.</summary>
    private static (Project project, ProjectPage page, ProductionTable table) CreateEmptySheet() {
        Project project = LuaDependentTestHelper.GetProjectForLua();
        RangeAnalysis.debounce = TimeSpan.Zero;
        ProjectPage page = new(project, typeof(ProductionTable));
        project.pages.Add(page);

        return (project, page, (ProductionTable)page.content);
    }

    /// <summary>
    /// Creates the waste-consumer sheet of ProductionTableRangeTests.lua in the range analysis mode: desired products a and b (1/s each), a link
    /// of the waste, and the recipes make-a, make-b and make-b-alt.
    /// </summary>
    private static Sheet CreateSheet() {
        var (project, page, table) = CreateEmptySheet();

        foreach (string recipe in new[] { "make-a", "make-b", "make-b-alt" }) {
            table.AddRecipe(Database.recipes.all.Single(r => r.name == recipe).With(Quality.Normal), DataUtils.DeterministicComparer);
        }

        ProductionLink Link(string name, float amount) {
            Assert.True(table.CreateLink(Database.items.all.Single(i => i.name == name).With(Quality.Normal)));
            ProductionLink link = table.links[^1];
            link.amount = amount;

            return link;
        }

        ProductionLink a = Link("a", 1), b = Link("b", 1), waste = Link("waste", 0);
        table.rangeAnalysisEnabled = true;

        return new Sheet(project, page, table, a, b, waste);
    }

    /// <summary>
    /// Creates the waste-consumer sheet with a slowdown: the full chest of b takes 0.5 b/s, so make-b consumes half of the waste and the chest of a
    /// gets half of its amount.
    /// </summary>
    private static Sheet CreateSlowdownSheet() {
        Sheet sheet = CreateSheet();
        sheet.b.amountMin = 0.5f;

        return sheet;
    }

    /// <summary>
    /// Creates the waste-consumer sheet with a slowdown in the base scenario: the sheet must consume 0.5 waste/s from outside, and b is a fixed
    /// target of 1 b/s, so make-b cannot also consume all the waste of make-a while the chest of a requests.
    /// </summary>
    private static Sheet CreateBaseSlowdownSheet() {
        Sheet sheet = CreateSheet();
        sheet.b.amountMin = 1;
        sheet.waste.amount = -0.5f;

        return sheet;
    }

    private static async Task<RangeAnalysisResult> SolveAndAnalyse(Sheet sheet) {
        _ = await sheet.table.Solve(sheet.page);
        await sheet.table.rangeAnalysis!.task;

        return sheet.table.rangeAnalysis.result;
    }

    /// <summary>Analyses the sheet and shows the unbalanced scenario that the analysis found, as the player does with the button of the banner.</summary>
    private static async Task<ChestScenario> AnalyseAndShowWitness(Sheet sheet) {
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        ChestScenario witness = Assert.IsType<ChestScenario>(result.witness);
        sheet.table.ShowScenario(witness);

        return witness;
    }

    [Fact]
    public async Task UnbalancedScenario_IsFound_WithoutSwitchingTheView() {
        Sheet sheet = CreateSheet();

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        Assert.Equal(RangeAnalysisStatus.StallFound, result.status);
        Assert.Same(result, sheet.table.rangeAnalysis!.finishedResult);
        Assert.Equal([sheet.b], result.witness!.fullChests);
        RangeImbalance imbalance = Assert.Single(result.witness.imbalances);
        Assert.Same(sheet.waste, imbalance.link);
        Assert.Equal(1, imbalance.amount, 4); // A surplus of waste.
        Assert.Null(sheet.table.scenario);
    }

    [Fact]
    public async Task Scenario_KeepsTheFullChestAsAConstraint_WithoutUndoOrRestart() {
        Sheet sheet = CreateSheet();
        _ = await AnalyseAndShowWitness(sheet);
        Task analysis = sheet.table.rangeAnalysis!.task;
        uint version = sheet.project.projectVersion;

        string error = await sheet.table.Solve(sheet.page);

        // In the scenario chest b is full (its amount is 0), so make-a cannot run without a surplus of waste. The solve allows the surplus of the
        // banner, so the sheet shows it on the waste link and in the extra products, instead of the diagnostics of an infeasible solve.
        Assert.Null(error);
        Assert.True(sheet.waste.flags.HasFlags(ProductionLink.Flags.LinkNotMatched | ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.Equal(1, sheet.waste.notMatchedFlow, 4);
        ProductionTableFlow waste = Assert.Single(sheet.table.flow, f => f.goods == sheet.waste.goods);
        Assert.Equal(1, waste.amount, 4);
        // The summary subtracts the amount of the shown state from the flows: the minimum of a full chest.
        Assert.Equal(0, sheet.table.ShownAmount(sheet.b));
        Assert.Equal(1, sheet.table.ShownAmount(sheet.a));
        Assert.Contains(sheet.b, sheet.table.links);
        Assert.True(sheet.b.flags.HasFlags(ProductionLink.Flags.HasProductionAndConsumption));
        Assert.Equal(version, sheet.project.projectVersion);
        Assert.Equal(1, sheet.b.amount);
        // The same problem: the analysis is not restarted.
        Assert.Same(analysis, sheet.table.rangeAnalysis.task);
    }

    [Fact]
    public async Task ScenarioSolve_AllowsTheImbalanceWithAMargin() {
        // The analysis finds the smallest imbalance. A solve that allows exactly it has only solutions on the edge of its bounds, and its
        // rounding errors can leave it without any (then the diagnostics ignore the recipe costs).
        Sheet sheet = CreateSheet();
        ChestScenario witness = await AnalyseAndShowWitness(sheet);

        RangeImbalance shown = Assert.Single(witness.imbalances);
        RangeImbalance allowed = Assert.Single(witness.solveImbalances);
        Assert.Same(shown.link, allowed.link);
        // The margin is 1e-5 of the scale of the waste link (production 1/s plus the surplus 1/s), because that is above the threshold.
        Assert.Equal(shown.amount + 2e-5, allowed.amount, 1e-7);

        // The sheet shows the imbalance of the banner, not the allowed one.
        Assert.Null(await sheet.table.Solve(sheet.page));
        Assert.Equal(shown.amount, sheet.waste.notMatchedFlow);
    }

    [Fact]
    public async Task SmallImbalance_IsMarkedInTheScenarioView() {
        Sheet sheet = CreateSheet();
        // With b full at 0.9995/s, make-b consumes almost all the waste: a surplus of 0.0005/s (1.8/h) remains. That is an unbalanced scenario, but the
        // normal solve accepts it within its relaxed tolerance.
        sheet.b.amountMin = 0.9995f;
        _ = await AnalyseAndShowWitness(sheet);

        string error = await sheet.table.Solve(sheet.page);

        Assert.Null(error);
        Assert.True(sheet.waste.flags.HasFlags(ProductionLink.Flags.LinkNotMatched | ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.Equal(0.0005f, sheet.waste.notMatchedFlow, 6);
        Assert.True(sheet.Row("make-a").parameters.warningFlags.HasFlags(WarningFlags.OverproductionRequired));
    }

    // The base scenario has no scenario object, but the analysis describes it, so its solve allows and marks the imbalance of the banner too.
    [Fact]
    public async Task BaseScenarioImbalance_IsMarkedAfterTheAnalysis() {
        Sheet sheet = CreateBaseSlowdownSheet();
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        RangeImbalance imbalance = Assert.Single(result.baseScenario!.imbalances);

        string error = await sheet.table.Solve(sheet.page);

        Assert.Null(error);
        Assert.Null(sheet.table.scenario);
        Assert.True(imbalance.link.flags.HasFlags(ProductionLink.Flags.LinkNotMatched | ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.Equal(imbalance.amount, imbalance.link.notMatchedFlow, 6);
    }

    // The analysis finishes after the solve, so the sheet solves again when the analysis finds the base scenario unbalanced, once.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnalysedBaseScenario_SolvesAgainOnlyWhenUnbalanced(bool unbalanced) {
        Sheet sheet = unbalanced ? CreateBaseSlowdownSheet() : CreateSheet();
        _ = await sheet.page.ExternalSolve();
        Task analysis = sheet.table.rangeAnalysis!.task;
        await analysis;

        Assert.Equal(unbalanced, sheet.page.IsSolutionStale());

        _ = await sheet.page.ExternalSolve();

        Assert.False(sheet.page.IsSolutionStale());
        Assert.Same(analysis, sheet.table.rangeAnalysis.task);
    }

    [Fact]
    public async Task ScenarioImbalance_IsMarkedOnAnImplicitLink() {
        // ProductionTableRangeTests.ScenarioImbalance_IsMarkedOnAnImplicitLink.lua: the uncommon pack of make-pack goes to research through an
        // implicit link, which each build of the sheet creates again.
        var (_, page, table) = CreateEmptySheet();
        table.AddRecipe(Database.technologies.all.Single(t => t.name == "research").With(Quality.Normal), DataUtils.DeterministicComparer);
        Quality uncommon = Database.qualities.all.Single(q => q.name == "uncommon");
        table.AddRecipe(Database.recipes.all.Single(r => r.name == "make-pack").With(uncommon), DataUtils.DeterministicComparer);
        table.AddRecipe(Database.recipes.all.Single(r => r.name == "make-a").With(Quality.Normal), DataUtils.DeterministicComparer);
        Assert.True(table.CreateLink(Database.items.all.Single(i => i.name == "pack").With(Quality.Normal)));
        Assert.True(table.CreateLink(Database.items.all.Single(i => i.name == "a").With(Quality.Normal)));
        ProductionLink a = table.links[^1];
        a.amount = 1;
        table.rangeAnalysisEnabled = true;
        _ = await table.Solve(page);
        await table.rangeAnalysis!.task; // Its result must not replace the scenario below.
        IProductionLink implicitLink = Assert.Single(table.implicitLinks);

        // A scenario as the analysis would report it, with an imbalance on the implicit link of this build.
        table.ShowScenario(new ChestScenario([a], [(a, a.rangeMin, a.amount)], [new RangeImbalance(implicitLink, 0.5f)], analysed: true));
        _ = await table.Solve(page);

        IProductionLink rebuilt = Assert.Single(table.implicitLinks);
        Assert.NotSame(implicitLink, rebuilt);
        Assert.Equal(0.5f, rebuilt.notMatchedFlow, 6);
        Assert.True(rebuilt.flags.HasFlags(ProductionLink.Flags.LinkNotMatched | ProductionLink.Flags.LinkRecursiveNotMatched));
    }

    [Fact]
    public void ShowChestToggled_FillsAndEmptiesAChest() {
        Sheet sheet = CreateSheet();

        sheet.table.ShowChestToggled(sheet.b);
        Assert.Equal([sheet.b], sheet.table.scenario!.fullChests);

        sheet.table.ShowChestToggled(sheet.a);
        Assert.Equal([sheet.a, sheet.b], sheet.table.scenario!.fullChests);

        sheet.table.ShowChestToggled(sheet.b);
        Assert.Equal([sheet.a], sheet.table.scenario!.fullChests);

        // Without full chests, the sheet shows the nominal state.
        sheet.table.ShowChestToggled(sheet.a);
        Assert.Null(sheet.table.scenario);
        Assert.Equal(3, sheet.table.scenarioHistory.Count); // {b}, {a, b} and {a}.
    }

    [Fact]
    public void ShowChestAlone_FillsTheOtherChests() {
        Sheet sheet = CreateSheet();

        sheet.table.ShowChestAlone(sheet.a);

        // The waste link is not a chest (its amount is 0).
        Assert.Equal([sheet.b], sheet.table.scenario!.fullChests);
    }

    [Fact]
    public void RequestingChests_AreTheVariableChestsThatAreNotFull() {
        Sheet sheet = CreateSheet();

        sheet.table.ShowChestToggled(sheet.b);
        Assert.Equal([sheet.a], sheet.table.scenario!.requestingChests);

        sheet.table.ShowChestToggled(sheet.a);
        Assert.Empty(sheet.table.scenario!.requestingChests);

        // A chest with a fixed target never requests.
        sheet.a.amountMin = 1;
        sheet.table.ShowChestToggled(sheet.a);
        Assert.Empty(sheet.table.scenario!.requestingChests);
    }

    [Fact]
    public void ShowChestAlone_IgnoresAChestWithAFixedTarget() {
        Sheet sheet = CreateSheet();
        sheet.a.amountMin = 1;

        Assert.Equal([sheet.b], sheet.table.VariableChests());
        sheet.table.ShowChestToggled(sheet.a);
        Assert.Null(sheet.table.scenario);
        sheet.table.ShowChestAlone(sheet.b);
        Assert.Null(sheet.table.scenario);
    }

    [Fact]
    public async Task EditingAChest_KeepsTheScenarioWithTheNewAmounts() {
        Sheet sheet = CreateSheet();
        ChestScenario shown = await AnalyseAndShowWitness(sheet);

        // The player tries to fix the imbalance with a minimum for b: make-b now consumes half of the waste, so half of it is still a surplus.
        sheet.b.amountMin = 0.5f;
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        Assert.True(shown.IsStale());
        Assert.Equal([sheet.b], sheet.table.scenario!.fullChests);
        Assert.Equal(0.5f, sheet.table.ShownAmount(sheet.b));
        Assert.True(sheet.table.scenario.SameState(Assert.Single(sheet.table.scenarioHistory)));
        // The analysis checked the shown scenario first, and the sheet shows its new imbalance.
        Assert.True(result.witness!.SameState(sheet.table.scenario));
        Assert.Equal(0.5, Assert.Single(sheet.table.scenario.imbalances).amount, 4);

        // A full chest that becomes a fixed target can no longer be full: the scenario is the base scenario.
        sheet.b.amountMin = 1;
        _ = await SolveAndAnalyse(sheet);

        Assert.Null(sheet.table.scenario);
        Assert.Empty(sheet.table.scenarioHistory);
    }

    [Fact]
    public async Task BalancedScenario_StaysShownWithoutImbalances() {
        Sheet sheet = CreateSheet();
        ChestScenario shown = await AnalyseAndShowWitness(sheet);

        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction; // The player fixes the imbalance.
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        string error = await sheet.table.Solve(sheet.page);

        Assert.Equal(RangeAnalysisStatus.BalanceProven, result.status);
        Assert.True(shown.SameState(sheet.table.scenario));
        Assert.Empty(sheet.table.scenario!.imbalances);
        Assert.Null(error);
        Assert.Equal(0, sheet.waste.notMatchedFlow);
    }

    [Fact]
    public async Task ScenarioFromTheMenu_IsEvaluatedWithoutRestartingTheAnalysis() {
        // With a chest for the waste (0.5/s), the witness is "a full": the chest of the waste gets nothing. "b and waste full" is unbalanced too
        // (the waste of make-a has nowhere to go), but it is not the witness.
        Sheet sheet = CreateSheet();
        sheet.waste.amount = 0.5f;
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        Assert.Equal([sheet.a], result.witness!.fullChests);
        Task analysis = sheet.table.rangeAnalysis!.task;

        sheet.table.ShowChestToggled(sheet.b);
        sheet.table.ShowChestToggled(sheet.waste);
        _ = await sheet.table.Solve(sheet.page);
        await sheet.table.rangeAnalysis.shownTask;

        Assert.Same(analysis, sheet.table.rangeAnalysis.task);
        ChestScenario shown = sheet.table.scenario!;
        Assert.Equal([sheet.b, sheet.waste], shown.fullChests);
        Assert.True(shown.analysed);
        // An imbalance of 1/s: a surplus of waste, or of b if make-b consumes the waste, or a shortage of a. All three are chests, so the
        // cheapest description may name any of them.
        RangeImbalance imbalance = Assert.Single(shown.imbalances);
        Assert.Contains(imbalance.link, new[] { sheet.waste, sheet.b, sheet.a });
        Assert.Equal(imbalance.link == sheet.a ? -1 : 1, imbalance.amount, 4);

        // A balanced scenario from the menu is evaluated too.
        sheet.table.ShowChestToggled(sheet.b);
        _ = await sheet.table.Solve(sheet.page);
        await sheet.table.rangeAnalysis.shownTask;

        Assert.Equal([sheet.waste], sheet.table.scenario!.fullChests);
        Assert.True(sheet.table.scenario.analysed);
        Assert.Empty(sheet.table.scenario.imbalances);
    }

    [Fact]
    public async Task Stall_NamesTheChestThatGetsNothing() {
        Sheet sheet = CreateSheet();

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        sheet.table.ShowChestToggled(sheet.b);
        _ = await sheet.table.Solve(sheet.page);
        await sheet.table.rangeAnalysis!.shownTask;

        Assert.Equal(RangeAnalysisStatus.StallFound, result.status);
        Assert.True(result.witness!.stall);
        Assert.Equal([sheet.a], result.witness.slowestGoals); // With b full, a stalls: its waste has nowhere to go.
        Assert.False(result.noStallProven);
        Assert.True(result.baseScenario!.analysed); // The base scenario is balanced.
        Assert.Empty(result.baseScenario.imbalances);
        ChestScenario shown = sheet.table.scenario!;
        Assert.True(shown.stall);
        Assert.Equal([sheet.a], shown.slowestGoals);
    }

    [Fact]
    public async Task Slowdown_GivesTheShareOfTheSlowestChest() {
        Sheet sheet = CreateSlowdownSheet();

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        Assert.Equal(RangeAnalysisStatus.SlowdownFound, result.status);
        Assert.True(result.noStallProven);
        ChestScenario witness = result.witness!;
        Assert.False(witness.stall);
        Assert.Equal([sheet.b], witness.fullChests);
        Assert.Equal(0.5, witness.share, 1e-4);
        Assert.Equal([sheet.a], witness.slowestGoals);

        // A scenario from the menu is described the same way.
        sheet.table.ShowChestToggled(sheet.b);
        _ = await sheet.table.Solve(sheet.page);
        await sheet.table.rangeAnalysis!.shownTask;

        Assert.False(sheet.table.scenario!.stall);
        Assert.Equal(0.5, sheet.table.scenario.share, 1e-4);
    }

    [Fact]
    public async Task ShowWitness_ShowsTheBaseScenarioForAWitnessWithoutFullChests() {
        Sheet sheet = CreateBaseSlowdownSheet();
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        Assert.Equal(RangeAnalysisStatus.SlowdownFound, result.status);
        Assert.Empty(result.witness!.fullChests); // The base scenario is the worst slowdown.
        Assert.Same(result.witness, result.baseScenario);
        sheet.table.ShowChestToggled(sheet.a);
        Assert.NotNull(sheet.table.scenario);

        sheet.table.ShowWitness(result.witness);

        Assert.Null(sheet.table.scenario);
        Assert.Same(result.witness, sheet.table.rangeAnalysis!.viewedWitness);
    }

    [Fact]
    public async Task ViewedWitness_IsRememberedUntilAnEdit() {
        Sheet sheet = CreateSheet();
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        sheet.table.ShowWitness(result.witness!);
        _ = await sheet.table.Solve(sheet.page); // The same problem: the analysis goes on.

        Assert.Same(result.witness, sheet.table.rangeAnalysis!.viewedWitness);

        sheet.a.amount = 2;
        _ = await SolveAndAnalyse(sheet);

        Assert.Null(sheet.table.rangeAnalysis.viewedWitness);
    }

    [Fact]
    public void WorseScenario_IsAStallOrALowerShare() {
        ChestScenario Scenario(bool stall, double share) => new([], [], [], analysed: true) { stall = stall, share = share };
        ChestScenario stall = Scenario(true, 0), slow = Scenario(false, 0.4), slower = Scenario(false, 0.3);

        Assert.True(stall.IsWorseThan(slow));
        Assert.False(slow.IsWorseThan(stall));
        Assert.False(stall.IsWorseThan(Scenario(true, 0))); // Stalls are not compared.
        Assert.True(slower.IsWorseThan(slow));
        Assert.False(slow.IsWorseThan(slower));
        Assert.False(Scenario(false, 0.4 - (ShareLp.Noise / 2)).IsWorseThan(slow)); // Within the noise of the solver.
    }

    [Fact]
    public async Task ShowScenario_SolvesTheActivePageAgain() {
        Sheet sheet = CreateSheet();
        _ = await SolveAndAnalyse(sheet);
        sheet.page.SetActive();
        List<bool> changes = [];
        sheet.page.contentChanged += changes.Add;

        sheet.table.ShowChestAlone(sheet.a);

        Assert.Contains(false, changes); // A solve reports a change that is not only visual.
    }

    [Fact]
    public async Task Analysis_ReportsItsResultToThePage() {
        Sheet sheet = CreateSheet();
        List<bool> changes = [];
        sheet.page.contentChanged += changes.Add;

        _ = await SolveAndAnalyse(sheet);

        Assert.Contains(true, changes); // The banner is drawn again with the result.
    }

    [Fact]
    public async Task Edit_DoesNotSwitchTheView() {
        Sheet sheet = CreateSheet();
        ChestScenario known = await AnalyseAndShowWitness(sheet);
        sheet.table.ShowNominal();

        sheet.a.amount = 2; // An edit restarts the analysis.
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        Assert.Equal(RangeAnalysisStatus.StallFound, result.status);
        Assert.True(result.witness!.SameState(known));
        Assert.Null(sheet.table.scenario); // The view does not switch by itself.
        Assert.True(known.SameState(Assert.Single(sheet.table.scenarioHistory)));
    }

    [Fact]
    public async Task Edit_ForgetsTheOldResultAtOnce() {
        Sheet sheet = CreateSheet();
        _ = await SolveAndAnalyse(sheet);
        Assert.NotNull(sheet.table.rangeAnalysis!.finishedResult);
        // The new analysis of this small sheet may finish while Solve runs, so the model thread runs only when the test lets it.
        QueueingModelThreadSwitcher switcher = new();
        sheet.project.modelThreadSwitcher = switcher;

        sheet.a.amount = 2;
        Task<string> solve = sheet.table.Solve(sheet.page);

        Assert.Null(sheet.table.rangeAnalysis.finishedResult); // The banner shows "Analysing…" until the new analysis has a witness.
        await switcher.RunUntil(solve);
        await switcher.RunUntil(sheet.table.rangeAnalysis.task);
        Assert.NotNull(sheet.table.rangeAnalysis.finishedResult);
    }

    /// <summary>
    /// Queues the work that switches to the model thread, and runs it only in <see cref="RunUntil"/>, like the UI thread runs it between frames.
    /// </summary>
    private sealed class QueueingModelThreadSwitcher : IModelThreadSwitcher, IModelThreadSwitchAwaitable, IModelThreadSwitchAwaiter {
        private readonly ConcurrentQueue<Action> queue = new();

        public ModelThreadSwitch SwitchToBackground() => default;
        public ModelThreadSwitch SwitchToForeground() => new(this);

        /// <summary>Runs the queued work in order until <paramref name="task"/> completes, and leaves the rest queued.</summary>
        public async Task RunUntil(Task task) {
            while (!task.IsCompleted) {
                if (queue.TryDequeue(out Action continuation)) {
                    continuation();
                }
                else {
                    await Task.Delay(1);
                }
            }

            await task;
        }

        IModelThreadSwitchAwaiter IModelThreadSwitchAwaitable.GetAwaiter() => this;
        bool IModelThreadSwitchAwaiter.IsCompleted => false;
        void IModelThreadSwitchAwaiter.GetResult() { }
        void INotifyCompletion.OnCompleted(Action continuation) => queue.Enqueue(continuation);
    }

    [Fact]
    public async Task VoidForTheWaste_ProvesThatEveryScenarioBalances() {
        Sheet sheet = CreateSheet();
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        Assert.Equal(RangeAnalysisStatus.BalanceProven, result.status);
        Assert.Null(sheet.table.scenario);
    }

    [Fact]
    public async Task Sizing_ReportsTheWorstCaseOfEachRow() {
        Sheet sheet = CreateSheet();
        RecipeRow makeBAlt = sheet.table.recipes.Single(r => r.recipe.target.name == "make-b-alt");
        makeBAlt.builtBuildings = 0;

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        RangeSizing sizing = Assert.IsType<RangeSizing>(result.sizing);
        Assert.True(sizing.isFinished);

        foreach (RecipeRow row in sheet.table.recipes) {
            // The nominal state is one of the analysed states.
            Assert.True(sizing.RecipesPerSecond(row)!.Value.value >= row.recipesPerSecond - 1e-9);
        }

        // make-b-alt does not run in the nominal state, but it makes b when the chest of a is full, because then nothing makes the waste.
        Assert.Equal(0, makeBAlt.recipesPerSecond, 6);
        RangeMaximum maximum = sizing.RecipesPerSecond(makeBAlt)!.Value;
        Assert.Equal(1, maximum.value, 4);
        Assert.Equal([sheet.a], sizing.CreateScenario(maximum).fullChests);
        Assert.Equal(1, makeBAlt.BuildingCountAt(maximum.value), 4);
        Assert.Equal(1, sizing.LinkProduction(sheet.waste)!.Value.value, 4);
        // The built count is compared with the worst case.
        Assert.True(makeBAlt.warningFlags.HasFlags(WarningFlags.ExceedsBuiltCount));
    }

    [Fact]
    public async Task FinishedSizing_UpdatesTheBuiltCountWarningOfThePage() {
        Sheet sheet = CreateSheet();
        RecipeRow makeBAlt = sheet.table.recipes.Single(r => r.recipe.target.name == "make-b-alt");
        makeBAlt.builtBuildings = 1;
        sheet.b.amount = 2;
        // Each solve finishes before its analysis, as in the app: the solve queues its work on the model thread before the analysis starts.
        QueueingModelThreadSwitcher switcher = new();
        sheet.project.modelThreadSwitcher = switcher;

        // As ProjectPage.RunSolveJob does. The nominal state needs one make-b-alt, and there is no sizing yet.
        Task<string> solve = sheet.table.Solve(sheet.page);
        await switcher.RunUntil(solve);
        sheet.page.modelError = await solve;
        Assert.Null(sheet.page.modelError);
        await switcher.RunUntil(sheet.table.rangeAnalysis!.task);

        // The worst case (the chest of a full) needs two.
        Assert.Equal(LSs.ProductionTableRequiresMoreBuildings, sheet.page.modelError);
        Assert.True(makeBAlt.warningFlags.HasFlags(WarningFlags.ExceedsBuiltCount));

        // The solve compares with the previous sizing until the new one finishes; its worst case needs only one.
        sheet.b.amount = 1;
        solve = sheet.table.Solve(sheet.page);
        await switcher.RunUntil(solve);
        sheet.page.modelError = await solve;
        Assert.Equal(LSs.ProductionTableRequiresMoreBuildings, sheet.page.modelError);
        await switcher.RunUntil(sheet.table.rangeAnalysis.task);

        Assert.Null(sheet.page.modelError);
        Assert.False(makeBAlt.warningFlags.HasFlags(WarningFlags.ExceedsBuiltCount));
    }

    [Fact]
    public async Task ShowingTheStateOfAMaximum_DoesNotRestartTheAnalysis() {
        Sheet sheet = CreateSheet();
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        Task analysis = sheet.table.rangeAnalysis!.task;
        RecipeRow makeBAlt = sheet.table.recipes.Single(r => r.recipe.target.name == "make-b-alt");

        sheet.table.ShowScenario(result.sizing!.CreateScenario(result.sizing.RecipesPerSecond(makeBAlt)!.Value));
        _ = await sheet.table.Solve(sheet.page);

        Assert.Same(analysis, sheet.table.rangeAnalysis.task);
        Assert.Same(result.sizing, sheet.table.rangeAnalysis.latestSizing);
    }

    [Fact]
    public async Task UnbalancedStateOfStageB_IsRanked_WhenStageAIsNotProven() {
        // Chests a and b each make 0.6 θ of waste, which only c consumes (1.2 θ). Alone, each chest is balanced within the threshold, so the
        // single chests do not prove the sheet; Stage B meets the slowdown "c full" in its simple states. At an equal split, a and b get
        // 1/1.2 of their amounts: the waste of that is the threshold.
        const double threshold = 1e-3;
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1), b = builder.Chest(0, 1), c = builder.Chest(0, 1);
        int waste = builder.Row();
        builder.Column((a, 1), (waste, 0.6 * threshold));
        builder.Column((b, 1), (waste, 0.6 * threshold));
        builder.Column((c, 1), (waste, -1.2 * threshold));
        builder.Column((c, 1));
        RangeModel model = builder.Build(threshold);
        Sheet sheet = CreateSheet();
        Assert.Equal(StageAStatus.NotProven, RangeModelBuilder.RunStageA(model).status);

        RangeAnalysis analysis = new();
        analysis.Update(model, sheet.table, sheet.page);
        await analysis.task;

        Assert.Equal(RangeAnalysisStatus.SlowdownFound, analysis.result.status);
        Assert.Same(analysis.result, analysis.finishedResult);
        Assert.Equal(1 / 1.2, analysis.result.witness!.share, 1e-4);
        Assert.True(analysis.result.sizing!.isFinished);
    }

    [Fact]
    public async Task WorseSlowdownOfStageB_ReplacesTheWitnessOfStageA() {
        RangeModel model = BalanceProverTests.HiddenSlowdown();
        Sheet sheet = CreateSheet();

        RangeAnalysis analysis = new();
        analysis.Update(model, sheet.table, sheet.page);
        await analysis.task;

        Assert.Equal(RangeAnalysisStatus.SlowdownFound, analysis.result.status);
        Assert.Same(analysis.result, analysis.finishedResult);
        // The imbalance budget of the share LP (the threshold, 1e-3) may raise the share by up to the threshold.
        Assert.Equal(0.25, analysis.result.witness!.share, 2e-3);
        Assert.True(analysis.result.sizing!.isFinished);
    }

    [Fact]
    public async Task ShareBound_ReachesTheWorstSlowdown() {
        RangeModel model = BalanceProverTests.HiddenSlowdown();
        Sheet sheet = CreateSheet();

        RangeAnalysis analysis = new();
        analysis.Update(model, sheet.table, sheet.page);
        await analysis.task;

        // The bound is proven with a smaller imbalance budget, so it may be a little below the share of the witness.
        double share = analysis.result.witness!.share;
        Assert.InRange(analysis.result.shareBound, share - 1e-3, share + ShareLp.Noise);
        Assert.Same(analysis.result, analysis.finishedResult);
    }

    [Fact]
    public async Task Sizing_ReportsTheSurplusOfAnOverproductionLink() {
        Sheet sheet = CreateSheet();
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        // With the chest of b full, the waste of make-a is a surplus of 1/s, which the summary shows as an extra product.
        Assert.Equal(1, result.sizing!.TableProduction(sheet.table, sheet.waste.goods, summary: true)!.Value.value, 4);
    }

    [Fact]
    public async Task Flow_KeepsTheGoodsOfABalancedOverproductionLink() {
        Sheet sheet = CreateSheet();
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;
        sheet.a.algorithm = LinkAlgorithm.AllowOverProduction;
        sheet.a.amount = 0;
        _ = sheet.table.recipes.Remove(sheet.table.recipes.Single(r => r.recipe.target.name == "make-b-alt"));

        _ = await SolveAndAnalyse(sheet);

        // make-a runs only for the waste that make-b needs, so the waste link is balanced and its constraint limits the plan: the solve does not
        // mark it as unmatched. The waste stays in the flow, because the sheet lists a goods of such a link when another state leaves a surplus.
        Assert.Equal(1, sheet.table.recipes.Single(r => r.recipe.target.name == "make-a").recipesPerSecond, 4);
        Assert.False(sheet.waste.flags.HasFlags(ProductionLink.Flags.LinkNotMatched));
        ProductionTableFlow waste = Assert.Single(sheet.table.flow, f => f.goods == sheet.waste.goods);
        Assert.Equal(0, waste.amount, 4);

        sheet.table.rangeAnalysisEnabled = false;
        _ = await sheet.table.Solve(sheet.page);

        Assert.DoesNotContain(sheet.table.flow, f => f.goods == sheet.waste.goods);
    }

    [Fact]
    public async Task Sizing_CoversEveryFlowOfTheSheet() {
        // A nested table: make-b-alt with make-a inside, whose waste leaves the nested table and is consumed by make-b.
        Sheet sheet = CreateSheet();
        RecipeRow makeBAlt = sheet.table.recipes.Single(r => r.recipe.target.name == "make-b-alt");
        makeBAlt.subgroup = new ProductionTable(makeBAlt);
        makeBAlt.subgroup.AddRecipe(Database.recipes.all.Single(r => r.name == "make-a").With(Quality.Normal), DataUtils.DeterministicComparer);
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        RangeSizing sizing = result.sizing!;

        foreach (ProductionTable table in new[] { sheet.table, makeBAlt.subgroup }) {
            Assert.NotEmpty(table.flow);

            foreach (ProductionTableFlow flow in table.flow) {
                // The nominal state is one of the analysed states, so the worst case is at least the flow that the sheet shows.
                RangeMaximum? maximum = flow.amount < 0 ? sizing.TableConsumption(table, flow.goods) : sizing.TableProduction(table, flow.goods, false);
                Assert.True(maximum?.value >= Math.Abs(flow.amount) - 1e-6, $"{flow.goods.QualityName()} in {table.owner}");
            }
        }
    }

    [Fact]
    public async Task FixedBuildings_AreIgnoredInTheRangeMode() {
        Sheet sheet = CreateSheet();
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;
        RecipeRow makeA = sheet.Row("make-a");
        makeA.fixedBuildings = 5; // Five machines make 5 a/s, but only 1 a/s is requested.

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        string error = await sheet.table.Solve(sheet.page);

        Assert.Null(error);
        Assert.Equal(1, makeA.recipesPerSecond, 4);
        Assert.Equal(RangeAnalysisStatus.BalanceProven, result.status); // As without the fixed count.

        sheet.table.rangeAnalysisEnabled = false;
        error = await sheet.table.Solve(sheet.page);

        Assert.NotNull(error); // With the mode off, the five machines must run, and nothing consumes the extra a.
    }

    [Fact]
    public async Task SwitchingTheModeOff_StopsTheAnalysisAndTheScenario() {
        Sheet sheet = CreateSheet();
        _ = await AnalyseAndShowWitness(sheet);

        sheet.table.rangeAnalysisEnabled = false;
        _ = await sheet.table.Solve(sheet.page);

        Assert.Null(sheet.table.scenario);
        Assert.Equal(RangeAnalysisStatus.Waiting, sheet.table.rangeAnalysis!.result.status);
    }

    [Fact]
    public async Task GeneralCase_ModelOfTheSheetAgreesWithBruteForce() {
        // A minimum above 0, a desired ingredient (a constant row) and a constant link in a nested table.
        Sheet sheet = CreateSheet();
        sheet.b.amountMin = 0.25f;
        sheet.waste.amount = -0.2f; // 0.2/s of waste comes from outside.
        RecipeRow makeBAlt = sheet.Row("make-b-alt");
        makeBAlt.subgroup = new ProductionTable(makeBAlt);
        makeBAlt.subgroup.AddRecipe(Database.recipes.all.Single(r => r.name == "make-a").With(Quality.Normal), DataUtils.DeterministicComparer);
        Assert.True(makeBAlt.subgroup.CreateLink(sheet.a.goods));
        makeBAlt.subgroup.links[^1].amount = 0.1f; // The nested table must make 0.1/s of a for itself.

        _ = await SolveAndAnalyse(sheet);
        RangeModel model = sheet.table.rangeAnalysis!.model!;

        Assert.False(model.isHomogeneous);
        Assert.Equal([0, 0.25], model.chests.Select(c => c.min));
        Assert.Contains(model.rowAmounts, amount => amount != 0);
        double maximum = RangeModelBuilder.BruteForceMaximum(model, out _);
        StageAResult result = RangeModelBuilder.RunStageA(model);

        if (result.status is StageAStatus.Stall or StageAStatus.Slowdown) {
            Assert.True(maximum > model.threshold);
        }
        else {
            Assert.True(result.bound >= maximum - 1e-7);
            Assert.True(result.status == StageAStatus.NotProven || maximum <= model.threshold);
        }
    }

    [Fact]
    public void ChestMinimum_IsSavedButNotTheMode() {
        Sheet sheet = CreateSheet();
        sheet.b.amountMin = 0.25f;

        ErrorCollector collector = new();
        using MemoryStream stream = new();
        sheet.project.Save(stream);
        Project loaded = Project.Read(stream.ToArray(), collector);

        Assert.Equal(ErrorSeverity.None, collector.severity);
        ProductionTable table = (ProductionTable)loaded.pages.Single().content;
        Assert.False(table.rangeAnalysisEnabled);
        Assert.Equal(0.25f, table.links.Single(l => l.goods == sheet.b.goods).amountMin);
        Assert.Null(table.links.Single(l => l.goods == sheet.a.goods).amountMin);
    }

    [Fact]
    public async Task SwitchingTheMode_SolvesAgainWithoutAnEdit() {
        Sheet sheet = CreateSheet();
        _ = await sheet.page.ExternalSolve();
        uint version = sheet.project.projectVersion;

        sheet.table.rangeAnalysisEnabled = false;

        Assert.True(sheet.page.IsSolutionStale());
        Assert.Equal(version, sheet.project.projectVersion);
    }

    [Theory]
    [InlineData(1e-6f)]
    [InlineData(1)]
    [InlineData(1e6f)]
    public async Task Threshold_ScalesWithTheAmounts(float scale) {
        // The same flaw at any scale: the imbalance scales with the amounts, and so do the threshold and the rounding errors of the solvers.
        Sheet sheet = CreateSheet();
        sheet.a.amount = scale;
        sheet.b.amount = scale;

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        RangeModel model = sheet.table.rangeAnalysis!.model!;

        Assert.Equal(2 * scale, model.amountScale, 2 * scale * 1e-6);
        Assert.Equal(RangeModel.NoiseShare * model.amountScale, model.threshold);
        Assert.Equal(RangeAnalysisStatus.StallFound, result.status);
        Assert.Equal([sheet.b], result.witness!.fullChests);
        Assert.Equal(scale, Assert.Single(result.witness.imbalances).amount, scale * 1e-4);
    }

    [Theory]
    [InlineData(null, 1, 0)]
    [InlineData(0.5f, 1, 0.5f)]
    [InlineData(2f, 1, 1)] // Never above the maximum.
    [InlineData(-1f, 1, 0)]
    [InlineData(0.5f, -1, -1)] // Desired ingredients have no range.
    public void RangeMin_IsLimitedToTheAmount(float? amountMin, float amount, float expected) {
        Sheet sheet = CreateSheet();
        sheet.a.amount = amount;
        sheet.a.amountMin = amountMin;

        Assert.Equal(expected, sheet.a.rangeMin);
    }
}
