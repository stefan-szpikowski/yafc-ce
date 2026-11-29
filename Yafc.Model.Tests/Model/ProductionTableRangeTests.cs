using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Yafc.I18n;

namespace Yafc.Model.Tests.Model;

[Collection("LuaDependentTests")]
public class ProductionTableRangeTests {
    private sealed record Sheet(Project project, ProjectPage page, ProductionTable table, ProductionLink a, ProductionLink b, ProductionLink waste);

    /// <summary>
    /// Creates the waste-consumer sheet of ProductionTableRangeTests.lua in the range analysis mode: desired products a and b (1/s each), a link
    /// of the waste, and the recipes make-a, make-b and make-b-alt.
    /// </summary>
    private static Sheet CreateSheet() {
        Project project = LuaDependentTestHelper.GetProjectForLua();
        RangeAnalysis.debounce = TimeSpan.Zero;
        ProjectPage page = new(project, typeof(ProductionTable));
        project.pages.Add(page);
        ProductionTable table = (ProductionTable)page.content;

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

    private static async Task<RangeAnalysisResult> SolveAndAnalyse(Sheet sheet) {
        _ = await sheet.table.Solve(sheet.page);
        await sheet.table.rangeAnalysis!.task;

        return sheet.table.rangeAnalysis.result;
    }

    /// <summary>Analyses the sheet and shows the deadlock that the analysis found, as the player does with the button of the banner.</summary>
    private static async Task<ChestScenario> AnalyseAndShowDeadlock(Sheet sheet) {
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        ChestScenario witness = Assert.IsType<ChestScenario>(result.witness);
        sheet.table.ShowScenario(witness);

        return witness;
    }

    [Fact]
    public async Task Deadlock_IsFound_WithoutSwitchingTheView() {
        Sheet sheet = CreateSheet();

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        Assert.Equal(RangeAnalysisStatus.DeadlockFound, result.status);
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
        _ = await AnalyseAndShowDeadlock(sheet);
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
        ChestScenario witness = await AnalyseAndShowDeadlock(sheet);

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
    public async Task SmallDeadlock_IsMarkedInTheScenarioView() {
        Sheet sheet = CreateSheet();
        // With b full at 0.9995/s, make-b consumes almost all the waste: a surplus of 0.0005/s (1.8/h) remains. That is a deadlock, but the
        // normal solve accepts it within its relaxed tolerance.
        sheet.b.amountMin = 0.9995f;
        _ = await AnalyseAndShowDeadlock(sheet);

        string error = await sheet.table.Solve(sheet.page);

        Assert.Null(error);
        Assert.True(sheet.waste.flags.HasFlags(ProductionLink.Flags.LinkNotMatched | ProductionLink.Flags.LinkRecursiveNotMatched));
        Assert.Equal(0.0005f, sheet.waste.notMatchedFlow, 6);
        RecipeRow makeA = sheet.table.recipes.Single(r => r.recipe.target.name == "make-a");
        Assert.True(makeA.parameters.warningFlags.HasFlags(WarningFlags.OverproductionRequired));
    }

    [Fact]
    public async Task ScenarioImbalance_IsMarkedOnAnImplicitLink() {
        // ProductionTableRangeTests.ScenarioImbalance_IsMarkedOnAnImplicitLink.lua: the uncommon pack of make-pack goes to research through an
        // implicit link, which each build of the sheet creates again.
        Project project = LuaDependentTestHelper.GetProjectForLua();
        RangeAnalysis.debounce = TimeSpan.Zero;
        ProjectPage page = new(project, typeof(ProductionTable));
        project.pages.Add(page);
        ProductionTable table = (ProductionTable)page.content;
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
        table.ShowScenario(new ChestScenario([a], null, [(a, a.rangeMin, a.rangeFullLoad, a.amount)], [new RangeImbalance(implicitLink, 0.5f)]));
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
    public void ShowChestToggled_AChestRequestingAlone_GetsItsMaximumAboveItsFullLoadAmount() {
        Sheet sheet = CreateSheet();
        sheet.table.fullLoadSpeed = 0.5f;
        sheet.b.fullLoadSpeed = 1; // The full-load amount of b is its maximum.

        sheet.table.ShowChestToggled(sheet.b);
        Assert.Equal([sheet.b], sheet.table.scenario!.fullChests);
        Assert.Same(sheet.a, sheet.table.scenario.chestAtMax);
        Assert.Equal(1f, sheet.table.ShownAmount(sheet.a));

        sheet.table.ShowChestToggled(sheet.a);
        Assert.Null(sheet.table.scenario!.chestAtMax);

        // b alone at its maximum is b at its full-load amount: the same state as in the analysis.
        sheet.table.ShowChestAlone(sheet.b);
        Assert.Equal([sheet.a], sheet.table.scenario!.fullChests);
        Assert.Null(sheet.table.scenario.chestAtMax);

        // Without full chests, a chest alone at its maximum is still a scenario.
        sheet.b.amount = 0;
        sheet.table.ShowChestAlone(sheet.a);
        Assert.Empty(sheet.table.scenario!.fullChests);
        Assert.Same(sheet.a, sheet.table.scenario.chestAtMax);
    }

    [Fact]
    public async Task EditingAChest_KeepsTheScenarioWithTheNewAmounts() {
        Sheet sheet = CreateSheet();
        ChestScenario shown = await AnalyseAndShowDeadlock(sheet);

        // The player tries to fix the deadlock with a minimum for b: make-b now consumes half of the waste, so half of it is still a surplus.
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
        ChestScenario shown = await AnalyseAndShowDeadlock(sheet);

        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction; // The player fixes the deadlock.
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        string error = await sheet.table.Solve(sheet.page);

        Assert.Equal(RangeAnalysisStatus.NoDeadlockProven, result.status);
        Assert.True(shown.SameState(sheet.table.scenario));
        Assert.Empty(sheet.table.scenario!.imbalances);
        Assert.Null(error);
        Assert.Equal(0, sheet.waste.notMatchedFlow);
    }

    [Fact]
    public async Task KnownScenarios_AreCheckedFirst() {
        Sheet sheet = CreateSheet();
        ChestScenario known = await AnalyseAndShowDeadlock(sheet);
        sheet.table.ShowNominal();

        sheet.a.amount = 2; // An edit restarts the analysis.
        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        Assert.Equal(RangeAnalysisStatus.DeadlockFound, result.status);
        Assert.True(result.witness!.SameState(known));
        Assert.Null(sheet.table.scenario); // The view does not switch by itself.
        Assert.True(known.SameState(Assert.Single(sheet.table.scenarioHistory)));
    }

    [Fact]
    public async Task VoidForTheWaste_ProvesThatNothingDeadlocks() {
        Sheet sheet = CreateSheet();
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        Assert.Equal(RangeAnalysisStatus.NoDeadlockProven, result.status);
        Assert.Null(sheet.table.scenario);
    }

    [Fact]
    public async Task Deadlock_AfterAChange_IsExplainedFromTheChangedLink() {
        Sheet sheet = CreateSheet();
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;
        Assert.Equal(RangeAnalysisStatus.NoDeadlockProven, (await SolveAndAnalyse(sheet)).status);
        sheet.waste.algorithm = LinkAlgorithm.Match;

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        ChestScenario witness = result.witness!;
        Assert.Equal(DeadlockCauseKind.LastChange, witness.cause);
        Assert.Same(sheet.waste, witness.explanationRoot);
        RangeImbalance imbalance = Assert.Single(witness.imbalances);
        Assert.Same(sheet.waste, imbalance.link);
        Assert.Equal(1, imbalance.amount, 4);
        DeadlockExplanation explanation = sheet.table.rangeAnalysis!.Explain(witness)!;
        Assert.Same(sheet.waste, explanation.root.link);
        Assert.Equal(ExplainedGoodKind.NoOutlet, explanation.root.kind);
        ExplainedRecipe maker = Assert.Single(explanation.root.Sections().Single(s => s.question == ExplanationQuestion.NotMadeLess).recipes);
        Assert.Same(sheet.a, Assert.Single(maker.blockers).good.link);
        Assert.Equal("make-a", maker.row!.RecipeRow!.recipe.target.name);
    }

    [Fact]
    public async Task Deadlock_WithoutAnEarlierBalancedAnalysis_HasNoCause() {
        Sheet sheet = CreateSheet();

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);

        Assert.Equal(DeadlockCauseKind.Unknown, result.witness!.cause);
        Assert.Null(result.witness.explanationRoot);
        // The explanation starts from the link of the banner then.
        Assert.Same(sheet.waste, sheet.table.rangeAnalysis!.Explain(result.witness)!.root.link);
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
        // Each solve must finish before its analysis, as in the app.
        RangeAnalysis.debounce = TimeSpan.FromSeconds(1);

        try {
            // As ProjectPage.RunSolveJob does. The nominal state needs one make-b-alt, and there is no sizing yet.
            sheet.page.modelError = await sheet.table.Solve(sheet.page);
            Assert.Null(sheet.page.modelError);
            await sheet.table.rangeAnalysis!.task;

            // The worst case (the chest of a full) needs two.
            Assert.Equal(LSs.ProductionTableRequiresMoreBuildings, sheet.page.modelError);
            Assert.True(makeBAlt.warningFlags.HasFlags(WarningFlags.ExceedsBuiltCount));

            // The solve compares with the previous sizing until the new one finishes; its worst case needs only one.
            sheet.b.amount = 1;
            sheet.page.modelError = await sheet.table.Solve(sheet.page);
            Assert.Equal(LSs.ProductionTableRequiresMoreBuildings, sheet.page.modelError);
            await sheet.table.rangeAnalysis.task;
        }
        finally {
            RangeAnalysis.debounce = TimeSpan.Zero;
        }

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
    public async Task DeadlockOfStageB_IsReported_WhenStageAIsNotProven() {
        // Chests a and b each make 0.6 θ of waste, which only c consumes (1.2 θ). Alone, each chest is balanced within the threshold, so the
        // single chests do not prove the sheet; Stage B meets the deadlock "c full" in its simple states.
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

        Assert.Equal(RangeAnalysisStatus.DeadlockFound, analysis.result.status);
        Assert.True(analysis.result.sizing!.isFinished);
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
    public async Task FixedBuildings_AreALimitInTheRangeMode() {
        Sheet sheet = CreateSheet();
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;
        RecipeRow makeA = sheet.table.recipes.Single(r => r.recipe.target.name == "make-a");
        makeA.fixedBuildings = 5; // Five machines make 5 a/s, but only 1 a/s is requested.

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        string error = await sheet.table.Solve(sheet.page);

        Assert.Null(error);
        Assert.Equal(1, makeA.recipesPerSecond, 4);
        Assert.Equal(RangeAnalysisStatus.NoDeadlockNotProven, result.status); // The single chests do not cover the limit.

        sheet.table.rangeAnalysisEnabled = false;
        error = await sheet.table.Solve(sheet.page);

        Assert.NotNull(error); // With the mode off, the five machines must run, and nothing consumes the extra a.
    }

    [Fact]
    public async Task SwitchingTheModeOff_StopsTheAnalysisAndTheScenario() {
        Sheet sheet = CreateSheet();
        _ = await AnalyseAndShowDeadlock(sheet);

        sheet.table.rangeAnalysisEnabled = false;
        _ = await sheet.table.Solve(sheet.page);

        Assert.Null(sheet.table.scenario);
        Assert.Equal(RangeAnalysisStatus.Waiting, sheet.table.rangeAnalysis!.result.status);
    }

    [Fact]
    public async Task GeneralCase_ModelOfTheSheetAgreesWithBruteForce() {
        // A minimum above 0, a desired ingredient (a constant row), a fixed row (a limit) and a constant link in a nested table.
        Sheet sheet = CreateSheet();
        sheet.b.amountMin = 0.25f;
        sheet.waste.amount = -0.2f; // 0.2/s of waste comes from outside.
        RecipeRow makeBAlt = sheet.table.recipes.Single(r => r.recipe.target.name == "make-b-alt");
        makeBAlt.fixedBuildings = 0.5f;
        makeBAlt.subgroup = new ProductionTable(makeBAlt);
        makeBAlt.subgroup.AddRecipe(Database.recipes.all.Single(r => r.name == "make-a").With(Quality.Normal), DataUtils.DeterministicComparer);
        Assert.True(makeBAlt.subgroup.CreateLink(sheet.a.goods));
        makeBAlt.subgroup.links[^1].amount = 0.1f; // The nested table must make 0.1/s of a for itself.

        _ = await SolveAndAnalyse(sheet);
        RangeModel model = sheet.table.rangeAnalysis!.model!;

        Assert.False(model.isHomogeneous);
        Assert.Equal([0, 0.25], model.chests.Select(c => c.min));
        Assert.Contains(model.columnLimits, limit => limit != null);
        Assert.Contains(model.rowAmounts, amount => amount != 0);
        double maximum = RangeModelBuilder.BruteForceMaximum(model, out _);
        StageAResult result = RangeModelBuilder.RunStageA(model);

        if (result.status == StageAStatus.Deadlock) {
            Assert.True(maximum > model.threshold);
        }
        else {
            Assert.True(result.bound >= maximum - 1e-7);
            Assert.True(result.status == StageAStatus.NotProven || maximum <= model.threshold);
        }
    }

    [Fact]
    public async Task FullLoadSpeed_TheNominalStateRequestsTheFullLoadAmounts() {
        Sheet sheet = CreateSheet();
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;
        sheet.table.fullLoadSpeed = 0.5f;
        sheet.b.fullLoadSpeed = 1; // b always gets its full amount.
        RecipeRow makeA = sheet.table.recipes.Single(r => r.recipe.target.name == "make-a");

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        _ = await sheet.table.Solve(sheet.page);

        Assert.Equal(0.5f, sheet.table.ShownAmount(sheet.a));
        Assert.Equal(1f, sheet.table.ShownAmount(sheet.b));
        Assert.Equal(0.5, makeA.recipesPerSecond, 4);
        RangeModel model = sheet.table.rangeAnalysis!.model!;
        Assert.Equal([0.5, 1], model.chests.Select(c => c.fullLoad));

        // Nothing limits the factory, so the capacity for "a at its maximum" gives a its maximum also when all chests request.
        Assert.Equal(1, result.sizing!.excessShare!.Value, 6);
        Assert.Equal(1, result.sizing.ActualFullLoadSpeed(sheet.a)!.Value, 6);

        // The analysis also sizes the state in which a is at its maximum, and b is full, which the scenario view shows.
        RangeMaximum maximum = result.sizing!.RecipesPerSecond(makeA)!.Value;
        Assert.Equal(1, maximum.value, 4);
        ChestScenario scenario = result.sizing.CreateScenario(maximum);
        Assert.Same(sheet.a, scenario.chestAtMax);
        Assert.True(scenario.IsFull(sheet.b));
        sheet.table.ShowScenario(scenario);
        _ = await sheet.table.Solve(sheet.page);
        Assert.Equal(1f, sheet.table.ShownAmount(sheet.a));
        Assert.Equal(1, makeA.recipesPerSecond, 4);

        // The design value of make-a: a alone at its maximum.
        Assert.True(result.sizing.offersDesignView);
        Assert.True(result.sizing.designComplete);
        Assert.Equal(1, maximum.design!.Value, 4);

        // "Show at maximum" in the menu of a chest gives the same state.
        sheet.table.ShowNominal();
        sheet.table.ShowChestAlone(sheet.a);
        Assert.True(scenario.SameState(sheet.table.scenario));
        Assert.Equal(1f, sheet.table.ShownAmount(sheet.a));

        // The design view shows the base scenario. A scenario replaces it, and going back to the base scenario returns to the design view, until
        // the player chooses the nominal values.
        sheet.table.ShowDesignValues();
        Assert.True(sheet.table.showDesignValues);
        Assert.Null(sheet.table.scenario);
        Assert.Equal(0.5f, sheet.table.ShownAmount(sheet.a)); // The solve of the design view is the nominal plan.
        sheet.table.ShowScenario(scenario);
        Assert.Same(scenario, sheet.table.scenario);
        sheet.table.ShowNominal();
        Assert.Null(sheet.table.scenario);
        Assert.True(sheet.table.showDesignValues);
        sheet.table.ShowNominalValues();
        Assert.False(sheet.table.showDesignValues);
        sheet.table.ShowScenario(scenario);
        _ = await sheet.table.Solve(sheet.page);

        // A new full-load speed keeps the scenario view, like an edited chest: a stays at its maximum.
        sheet.table.fullLoadSpeed = 0.25f;
        _ = await SolveAndAnalyse(sheet);
        Assert.True(scenario.IsStale());
        Assert.True(scenario.SameState(sheet.table.scenario));
        Assert.Equal(1f, sheet.table.ShownAmount(sheet.a));

        // At 100% a chest has no separate maximum: a requests (its full-load amount is its maximum), and b stays full.
        sheet.a.fullLoadSpeed = 1;
        _ = await SolveAndAnalyse(sheet);
        Assert.Equal([sheet.b], sheet.table.scenario!.fullChests);
        Assert.Null(sheet.table.scenario.chestAtMax);
        Assert.Equal(1f, sheet.table.ShownAmount(sheet.a));

        // Below 100% again, a requesting alone gets its maximum, as it did: the shown amount does not change.
        sheet.a.fullLoadSpeed = null;
        _ = await SolveAndAnalyse(sheet);
        Assert.True(scenario.SameState(sheet.table.scenario));
        Assert.Equal(1f, sheet.table.ShownAmount(sheet.a));
    }

    [Fact]
    public async Task SurplusIntoARequestingChest_IsTakenOnlyWhenNeeded() {
        // a requests 1/s, so make-a makes 1/s of waste, and only make-b consumes it: b gets 1/s although its chest requests its full-load amount of
        // 0.5/s. That is not a deadlock.
        Sheet sheet = CreateSheet();
        sheet.b.fullLoadSpeed = 0.5f;
        RecipeRow makeB = sheet.table.recipes.Single(r => r.recipe.target.name == "make-b");

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        string error = await sheet.table.Solve(sheet.page);

        // The nominal state is balanced; the deadlock is still the one with the chest of b full.
        Assert.Equal(RangeAnalysisStatus.DeadlockFound, result.status);
        Assert.Equal([sheet.b], result.witness!.fullChests);
        Assert.Null(error);
        Assert.Equal(0.5f, sheet.table.ShownAmount(sheet.b));
        Assert.Equal(1, makeB.recipesPerSecond, 4);
        Assert.Equal(0.5f, sheet.b.surplus, 4);
        Assert.Equal(0, sheet.a.surplus);

        // When the waste may overflow, the exact amounts are balanced, so the chest of b gets no surplus.
        sheet.waste.algorithm = LinkAlgorithm.AllowOverProduction;
        error = await sheet.table.Solve(sheet.page);

        Assert.Null(error);
        Assert.Equal(0, sheet.b.surplus);
    }

    [Fact]
    public async Task SurplusIntoARequestingChest_IsTakenOnlyOnAnExactLink() {
        // As in SurplusIntoARequestingChest_IsTakenOnlyWhenNeeded, but the link of b allows overconsumption. The analysis keeps the upper limit
        // of such a link, so b cannot take the surplus of waste: the nominal state deadlocks, and the normal solve must not balance it either.
        Sheet sheet = CreateSheet();
        sheet.b.fullLoadSpeed = 0.5f;
        sheet.b.algorithm = LinkAlgorithm.AllowOverConsumption;
        RecipeRow makeB = sheet.table.recipes.Single(r => r.recipe.target.name == "make-b");

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        string error = await sheet.table.Solve(sheet.page);

        Assert.Equal(RangeAnalysisStatus.DeadlockFound, result.status);
        Assert.Empty(result.witness!.fullChests);
        // No solution (the test data has no costs, so the infeasibility diagnostics fail too).
        Assert.NotNull(error);
        Assert.NotEqual(1, makeB.recipesPerSecond, 4);
    }

    [Fact]
    public async Task OverproductionIntoAChest_IsAnExtraProductOnlyAboveItsMaximum() {
        // a requests 1/s, so make-a makes 1/s of waste, which only make-b consumes: b gets 1/s, its maximum, although its chest requests 0.5/s.
        // The chest of b allows overproduction, but up to its maximum it only gets more within its range: no extra product.
        Sheet sheet = CreateSheet();
        sheet.b.fullLoadSpeed = 0.5f;
        sheet.b.algorithm = LinkAlgorithm.AllowOverProduction;

        _ = await SolveAndAnalyse(sheet);
        _ = await sheet.table.Solve(sheet.page);

        Assert.Equal(0.5f, sheet.table.ShownAmount(sheet.b));
        Assert.Equal(1f, sheet.table.SummaryAmount(sheet.b));
        Assert.Equal(0.5f, sheet.b.surplus, 4);
        Assert.Equal(0, sheet.table.flow.Single(f => f.goods == sheet.b.goods).amount - sheet.table.SummaryAmount(sheet.b), 4);

        RangeModel model = sheet.table.rangeAnalysis!.model!;
        Assert.Equal([0.5, 1], model.ChestAmounts(ChestState.AllRequesting(2)).Order());
        Assert.Equal([1, 1], model.SummaryAmounts(ChestState.AllRequesting(2)));

        // A full chest takes nothing, so above its minimum it is overproduced.
        sheet.table.ShowChestToggled(sheet.b);
        _ = await sheet.table.Solve(sheet.page);

        Assert.Equal(0f, sheet.table.SummaryAmount(sheet.b));
        Assert.Equal(1, sheet.table.flow.Single(f => f.goods == sheet.b.goods).amount - sheet.table.SummaryAmount(sheet.b), 4);
        Assert.Equal([1, 0], model.SummaryAmounts(ChestState.AllRequesting(2).With(1, false)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OverproductionLimit_LetsARequestingChestTakeASurplus(bool withLimit) {
        // b requests 0.5/s at 100%, but a requests 1/s, so make-a makes 1/s of waste, and only make-b consumes it: b gets 1/s. Without a limit
        // that is a deadlock of the nominal state; with the limit of 1/s, only the chest of b full deadlocks.
        Sheet sheet = CreateSheet();
        sheet.b.amount = 0.5f;
        sheet.b.overproductionLimit = withLimit ? 1 : null;
        RecipeRow makeB = sheet.table.recipes.Single(r => r.recipe.target.name == "make-b");

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        string error = await sheet.table.Solve(sheet.page);

        Assert.Equal(RangeAnalysisStatus.DeadlockFound, result.status);

        if (!withLimit) {
            Assert.Empty(result.witness!.fullChests);

            return;
        }

        Assert.Equal([sheet.b], result.witness!.fullChests);
        Assert.Null(error);
        Assert.Equal(1, makeB.recipesPerSecond, 4);
        Assert.Equal(0.5f, sheet.b.surplus, 4);

        // The link of b keeps its goods in the flow, so the summary lists the surplus above the maximum among the extra products, with its
        // worst case.
        ProductionTableFlow flowOfB = Assert.Single(sheet.table.flow, f => f.goods == sheet.b.goods);
        Assert.Equal(1, flowOfB.amount, 4);
        Assert.Equal(0.5f, ProductionTable.SurplusAboveAmount(sheet.b), 4);
        Assert.Equal(0.5, result.sizing!.TableProduction(sheet.table, sheet.b.goods, summary: true)!.Value.value, 4);

        // A full chest takes no surplus, also with the limit.
        sheet.table.ShowScenario(result.witness);
        _ = await sheet.table.Solve(sheet.page);
        Assert.Equal(0f, sheet.table.ShownAmount(sheet.b));
        Assert.Equal(0, sheet.b.surplus);
    }

    [Fact]
    public async Task OverproductionLimit_OnlyTheSurplusAboveTheMaximumIsAnExtraProduct() {
        // As in SurplusIntoARequestingChest_IsTakenOnlyWhenNeeded, b requests its full-load amount of 0.5/s and gets 1/s, its maximum. With a
        // limit, that surplus is still within the range of the chest, so it is not an extra product, in no state.
        Sheet sheet = CreateSheet();
        sheet.b.fullLoadSpeed = 0.5f;
        sheet.b.overproductionLimit = 2;

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        _ = await sheet.table.Solve(sheet.page);

        Assert.Equal(0.5f, sheet.b.surplus, 4);
        Assert.Equal(0, ProductionTable.SurplusAboveAmount(sheet.b));
        ProductionTableFlow flowOfB = Assert.Single(sheet.table.flow, f => f.goods == sheet.b.goods);
        Assert.Equal(0, flowOfB.amount - sheet.table.SummaryAmount(sheet.b), 4);
        Assert.False(result.sizing!.TableProduction(sheet.table, sheet.b.goods, summary: true)?.value > 1e-6);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OverproductionLimit_LetsAFixedTargetTakeASurplus(bool withLimit) {
        // b has the fixed target 0.5/s (minimum = maximum), so it is a constant row of the analysis, never full. When a requests, b gets the
        // 1/s made from the waste, which the limit allows; when a is full, make-b-alt makes the exact 0.5/s.
        Sheet sheet = CreateSheet();
        sheet.b.amount = 0.5f;
        sheet.b.amountMin = 0.5f;
        sheet.b.overproductionLimit = withLimit ? 1 : null;

        RangeAnalysisResult result = await SolveAndAnalyse(sheet);
        string error = await sheet.table.Solve(sheet.page);

        // Without the limit, the surplus of b is a deadlock. With it, no deadlock exists, but the single chests do not prove that for a row with
        // a limit.
        Assert.Equal(withLimit ? RangeAnalysisStatus.NoDeadlockNotProven : RangeAnalysisStatus.DeadlockFound, result.status);

        if (withLimit) {
            Assert.Null(error);
            Assert.Equal(0.5f, sheet.b.surplus, 4);
        }
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(1f, null)] // Exact amounts are balanced: no surplus.
    [InlineData(0.5f, 0.5f)]
    public async Task OverproductionLimit_WorksWithoutTheRangeAnalysisMode(float? bAmount, float? expectedSurplus) {
        // Without the mode, b is a normal desired product. With b at 0.5/s, the waste of a (1/s) makes 1/s of b: only the limit of 1/s allows it.
        Sheet sheet = CreateSheet();
        sheet.table.rangeAnalysisEnabled = false;
        sheet.b.amount = bAmount ?? 0.5f;
        sheet.b.overproductionLimit = bAmount == null ? null : 1;
        RecipeRow makeB = sheet.table.recipes.Single(r => r.recipe.target.name == "make-b");

        string error = await sheet.table.Solve(sheet.page);

        if (bAmount == null) {
            Assert.NotNull(error); // No solution (the test data has no costs, so the infeasibility diagnostics fail too).

            return;
        }

        Assert.Null(error);
        Assert.Equal(1, makeB.recipesPerSecond, 4);
        Assert.Equal(expectedSurplus ?? 0, sheet.b.surplus, 4);
        // Only a surplus keeps the goods of the balanced link in the flow, so that the summary lists it among the extra products.
        Assert.Equal(expectedSurplus != null, sheet.table.flow.Any(f => f.goods == sheet.b.goods));
    }

    [Theory]
    [InlineData(1f, LinkAlgorithm.Match, 2f, 2f)]
    [InlineData(1f, LinkAlgorithm.Match, null, null)]
    [InlineData(1f, LinkAlgorithm.Match, 0.5f, null)] // Not above the amount.
    [InlineData(1f, LinkAlgorithm.Match, float.PositiveInfinity, null)]
    [InlineData(1f, LinkAlgorithm.AllowOverProduction, 2f, null)] // Kept, but the link has no upper limit.
    [InlineData(-1f, LinkAlgorithm.Match, 2f, null)] // Desired ingredients have no surplus.
    public void OverproductionLimitInEffect_IsAboveTheAmountOfAnExactDesiredProduct(float amount, LinkAlgorithm algorithm, float? limit,
        float? expected) {

        Sheet sheet = CreateSheet();
        sheet.a.amount = amount;
        sheet.a.algorithm = algorithm;
        sheet.a.overproductionLimit = limit;

        Assert.Equal(expected, sheet.a.overproductionLimitInEffect);
        Assert.Equal(limit, sheet.a.overproductionLimit);
    }

    [Theory]
    [InlineData(1f, null, 0f, 1f)] // 100% is exactly the amount.
    [InlineData(0.25f, null, 0.2f, 0.4f)] // The minimum plus 25% of the range.
    [InlineData(0.25f, 0.5f, 0f, 0.5f)] // The chest overrides the sheet.
    [InlineData(0.25f, 2f, 0f, 1f)] // Never above the amount.
    [InlineData(-1f, null, 0f, 0f)] // Never below the minimum.
    [InlineData(float.NaN, null, 0f, 1f)]
    public void RangeFullLoad_IsWithinTheRange(float sheetSpeed, float? chestSpeed, float amountMin, float expected) {
        Sheet sheet = CreateSheet();
        sheet.table.fullLoadSpeed = sheetSpeed;
        sheet.a.fullLoadSpeed = chestSpeed;
        sheet.a.amountMin = amountMin;

        Assert.Equal(expected, sheet.a.rangeFullLoad, 6);
    }

    [Fact]
    public void RangeSettings_AreSavedAndLoaded() {
        Sheet sheet = CreateSheet();
        sheet.b.amountMin = 0.25f;
        sheet.table.fullLoadSpeed = 0.3f;
        sheet.a.fullLoadSpeed = 0.75f;
        sheet.a.overproductionLimit = 1.5f;

        ErrorCollector collector = new();
        using MemoryStream stream = new();
        sheet.project.Save(stream);
        Project loaded = Project.Read(stream.ToArray(), collector);

        Assert.Equal(ErrorSeverity.None, collector.severity);
        ProductionTable table = (ProductionTable)loaded.pages.Single().content;
        Assert.True(table.rangeAnalysisEnabled);
        Assert.Equal(0.25f, table.links.Single(l => l.goods == sheet.b.goods).amountMin);
        Assert.Null(table.links.Single(l => l.goods == sheet.a.goods).amountMin);
        Assert.Equal(0.3f, table.fullLoadSpeed);
        Assert.Equal(0.75f, table.links.Single(l => l.goods == sheet.a.goods).fullLoadSpeed);
        Assert.Null(table.links.Single(l => l.goods == sheet.b.goods).fullLoadSpeed);
        Assert.Equal(1.5f, table.links.Single(l => l.goods == sheet.a.goods).overproductionLimit);
        Assert.Null(table.links.Single(l => l.goods == sheet.b.goods).overproductionLimit);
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
        Assert.Equal(RangeAnalysisStatus.DeadlockFound, result.status);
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
