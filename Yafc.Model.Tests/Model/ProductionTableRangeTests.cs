using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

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

    [Theory]
    // The margin is 1e-3 of the tolerance, or 1e-5 of the scale of the waste link (production 1/s plus the surplus 1/s), whichever is larger.
    [InlineData(100, 100e-3 / 3600)]
    [InlineData(0.01, 2e-5)]
    public async Task ScenarioSolve_AllowsTheImbalanceWithAMargin(float tolerancePerHour, double margin) {
        // The analysis finds the smallest imbalance. A solve that allows exactly it has only solutions on the edge of its bounds, and its
        // rounding errors can leave it without any (then the diagnostics ignore the recipe costs).
        Sheet sheet = CreateSheet();
        sheet.project.settings.deadlockToleranceItems = tolerancePerHour / 3600;
        ChestScenario witness = await AnalyseAndShowDeadlock(sheet);

        RangeImbalance shown = Assert.Single(witness.imbalances);
        RangeImbalance allowed = Assert.Single(witness.solveImbalances);
        Assert.Same(shown.link, allowed.link);
        Assert.Equal(shown.amount + margin, allowed.amount, 1e-7);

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
        table.ShowScenario(new ChestScenario([a], [(a, a.rangeMin, a.amount)], [new RangeImbalance(implicitLink, 0.5f)]));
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

        sheet.project.settings.deadlockToleranceItems = 2f / 3600; // A new tolerance restarts the analysis.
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
    public void RangeSettings_AreSavedAndLoaded() {
        Sheet sheet = CreateSheet();
        sheet.b.amountMin = 0.25f;
        sheet.project.settings.deadlockToleranceFluids = 0.5f;

        ErrorCollector collector = new();
        using MemoryStream stream = new();
        sheet.project.Save(stream);
        Project loaded = Project.Read(stream.ToArray(), collector);

        Assert.Equal(ErrorSeverity.None, collector.severity);
        ProductionTable table = (ProductionTable)loaded.pages.Single().content;
        Assert.True(table.rangeAnalysisEnabled);
        Assert.Equal(0.25f, table.links.Single(l => l.goods == sheet.b.goods).amountMin);
        Assert.Null(table.links.Single(l => l.goods == sheet.a.goods).amountMin);
        Assert.Equal(0.5f, loaded.settings.deadlockToleranceFluids);
        Assert.Equal(1f / 3600, loaded.settings.deadlockToleranceItems);
    }

    [Theory]
    [InlineData(0.5f, 0.5f)]
    [InlineData(1e-9f, ProjectSettings.DefaultDeadlockToleranceFluids * ProjectSettings.MinimumDeadlockToleranceShare)] // Below the noise.
    [InlineData(0f, ProjectSettings.DefaultDeadlockToleranceFluids)]
    [InlineData(-1f, ProjectSettings.DefaultDeadlockToleranceFluids)]
    [InlineData(float.NaN, ProjectSettings.DefaultDeadlockToleranceFluids)]
    public void DeadlockTolerance_IsAboveTheMinimum(float value, float expected) {
        ProjectSettings settings = LuaDependentTestHelper.GetProjectForLua().settings;

        settings.deadlockToleranceFluids = value;

        Assert.Equal(expected, settings.deadlockToleranceFluids);
    }

    [Fact]
    public void DeadlockTolerance_IsAboveTheMinimum_WhenLoaded() {
        // A project saved by hand, or by a version without the minimum.
        Project project = LuaDependentTestHelper.GetProjectForLua();
        project.settings.deadlockToleranceItems = 0.5f;
        using MemoryStream stream = new();
        project.Save(stream);
        string json = System.Text.Encoding.UTF8.GetString(stream.ToArray());
        Assert.Contains("\"deadlockToleranceItems\": 0.5,", json);
        json = json.Replace("\"deadlockToleranceItems\": 0.5,", "\"deadlockToleranceItems\": 1E-12,");

        ErrorCollector collector = new();
        Project loaded = Project.Read(System.Text.Encoding.UTF8.GetBytes(json), collector);

        Assert.Equal(ProjectSettings.DefaultDeadlockToleranceItems * ProjectSettings.MinimumDeadlockToleranceShare, loaded.settings.deadlockToleranceItems);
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
