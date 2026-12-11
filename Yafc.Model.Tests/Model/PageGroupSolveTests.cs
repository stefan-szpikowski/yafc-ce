using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using Yafc.I18n;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests the solve of a <see cref="PageGroup"/>, with the recipes of ProductionTableTests.InfeasibleLink.lua: "recipe" makes 5 dummy_3 and 3 ash,
/// and "recipe2" makes 5 dummy_3 from 5 dummy_3 and 10 ash. An assembling-machine-e1 makes 0.15 runs per second of each.
/// </summary>
/// <remarks>
/// The producer page links its dummy_3 itself, so only the ash flows between the pages: 10 producer buildings make 4.5 ash per second, which
/// 0.45 runs per second of "recipe2" use.
/// </remarks>
[Collection("LuaDependentTests")]
public class PageGroupSolveTests {
    private const string SheetLua = "Yafc.Model.Tests.Model.ProductionTableTests.InfeasibleLink.lua";

    [Fact]
    public void Solve_LinksTheFlowsThatThePagesDoNotLink() {
        Sheet sheet = CreateGroup();

        sheet.producerPage.SetActive();

        Assert.Equal(0.45, sheet.consumer.recipesPerSecond, 6);
        Assert.Null(sheet.producerPage.modelError);
        Assert.Null(sheet.consumerPage.modelError);
        Assert.False(sheet.producerPage.IsSolutionStale());
        Assert.False(sheet.consumerPage.IsSolutionStale());
        GroupLink ash = Assert.IsType<GroupLink>(Assert.Single(sheet.producerTable.flow, f => f.goods.target.name == "ash").link);
        Assert.Equal(4.5f, Assert.Single(sheet.producerTable.flow, f => f.goods == ash.goods).amount, 4);
        Assert.Equal(-4.5f, Assert.Single(sheet.consumerTable.flow, f => f.goods == ash.goods).amount, 4);
        Assert.True(sheet.consumerTable.FindLink(ash.goods, out var found));
        Assert.Same(ash, found);
        Assert.Same(ash, sheet.consumer.Ingredients.Single(i => i.Goods == ash.goods).Link);
        Assert.Same(ash, sheet.producer.Products.Single(p => p.Goods == ash.goods).Link);
        Assert.Equal(ProductionLink.Flags.HasProductionAndConsumption, ash.flags);
        Assert.Equal(4.5f, ash.made, 4);
        Assert.Equal(4.5f, ash.used, 4);
    }

    [Fact]
    public void Solve_GoodsLinkedOnAPage_StayOutOfTheGroup() {
        Sheet sheet = CreateGroup();
        ProductionLink localAsh = CreateLink(sheet.consumerTable, "ash");

        sheet.producerPage.SetActive();

        // The local link has no production, and the group's ash link has no consumption, so neither limits the solution.
        Assert.Equal(0, sheet.consumer.recipesPerSecond, 6);
        Assert.True(sheet.consumerTable.FindLink(localAsh.goods, out var found));
        Assert.Same(localAsh, found);
        Assert.IsType<GroupLink>(Assert.Single(sheet.producerTable.flow, f => f.goods == localAsh.goods).link);
    }

    [Fact]
    public void Edit_OfOnePage_SolvesTheWholeGroup() {
        Sheet sheet = CreateGroup();
        sheet.producerPage.SetActive();
        int consumerChanges = 0;
        sheet.consumerPage.contentChanged += _ => consumerChanges++;

        sheet.producer.RecordUndo().fixedBuildings = 20f;
        sheet.project.undo.FlushPendingChanges();

        Assert.Equal(0.9, sheet.consumer.recipesPerSecond, 6);
        Assert.False(sheet.consumerPage.IsSolutionStale());
        Assert.Equal(1, consumerChanges); // The other page shows the new solution.
    }

    [Fact]
    public async Task SolvePage_OfEachPage_SolvesTheGroupOnce() {
        Sheet sheet = CreateGroup();
        CountingModelThreadSwitcher switcher = new();
        sheet.project.modelThreadSwitcher = switcher;

        await sheet.producerPage.SolvePage();
        await sheet.consumerPage.SolvePage();

        Assert.Equal(1, switcher.backgroundSwitches);
        Assert.Equal(0.45, sheet.consumer.recipesPerSecond, 6);
    }

    // The consumer needs 15 ash per second, but the producer makes only 4.5.
    [Fact]
    public void Solve_GroupWithoutSolution_ReportsTheErrorOnEveryPage() {
        Sheet sheet = CreateGroup();
        sheet.consumer.fixedBuildings = 10f;

        sheet.producerPage.SetActive();

        Assert.NotNull(sheet.producerPage.modelError);
        Assert.Equal(sheet.producerPage.modelError, sheet.consumerPage.modelError);
    }

    [Fact]
    public void SetPageGroup_ToNull_SolvesThePageAlone() {
        Sheet sheet = CreateGroup();
        sheet.producerPage.SetActive();
        sheet.consumerPage.SetActive();

        sheet.project.SetPageGroup(sheet.consumerPage, null);
        sheet.project.undo.FlushPendingChanges();

        Assert.Equal(0, sheet.consumer.recipesPerSecond, 6);
        Assert.False(sheet.consumerTable.FindLink(sheet.producer.Products.Single(p => p.Goods.target.name == "ash").Goods, out _));
    }

    [Fact]
    public void Solve_GroupGoal_IsRequestedFromTheGroup() {
        Sheet sheet = CreateGroup();
        sheet.producer.fixedBuildings = 0f;
        sheet.producerPage.SetActive();

        sheet.group.SetGoods(Ash(), LinkAlgorithm.Match, 1.5f);
        sheet.project.undo.FlushPendingChanges();

        Assert.Equal(0.5, sheet.producer.recipesPerSecond, 6); // 3 ash per run.
        Assert.Equal(0, sheet.consumer.recipesPerSecond, 6);
        Assert.Equal(1.5f, Assert.Single(sheet.group.links, l => l.goods == Ash()).amount);
    }

    [Fact]
    public void Solve_NegativeGroupGoal_IsImported() {
        Sheet sheet = CreateGroup();
        sheet.group.SetGoods(Ash(), LinkAlgorithm.Match, -2f);

        sheet.producerPage.SetActive();

        Assert.Equal(0.65, sheet.consumer.recipesPerSecond, 6); // 4.5 ash made and 2 imported.
    }

    // The producer makes 4.5 ash per second, but the consumer uses only 3.
    [Theory]
    [InlineData(LinkAlgorithm.Match, false)]
    [InlineData(LinkAlgorithm.AllowOverProduction, true)]
    public void Solve_GroupAlgorithm_DecidesWhetherTheGoodsMayBeOverproduced(LinkAlgorithm algorithm, bool solved) {
        Sheet sheet = CreateGroup();
        sheet.consumer.fixedBuildings = 2f;
        sheet.group.SetGoods(Ash(), algorithm, 0f);

        sheet.producerPage.SetActive();

        Assert.Equal(solved, sheet.producerPage.modelError == null);
        Assert.Equal(algorithm, Assert.Single(sheet.group.links, l => l.goods == Ash()).algorithm);
    }

    // Nothing in the group makes or uses dummy_1 with a goal, so its settings have no effect.
    [Fact]
    public void Solve_GoodsWithSettingsThatNothingMakes_ReportsTheLostProducer() {
        Sheet sheet = CreateGroup();
        IObjectWithQuality<Goods> dummy1 = Database.items.all.Single(g => g.name == "dummy_1").With(Quality.Normal);
        sheet.group.SetGoods(dummy1, LinkAlgorithm.Match, 1f);
        sheet.group.SetGoods(Ash(), LinkAlgorithm.AllowOverProduction, 0f);

        sheet.producerPage.SetActive();

        GroupLink lost = Assert.Single(sheet.group.links, l => l.goods == dummy1);
        Assert.True(lost.lostProducerOrConsumer);
        Assert.Equal([LSs.LinkWarningNoProduction.L()], lost.LinkWarnings);
        Assert.False(Assert.Single(sheet.group.links, l => l.goods == Ash()).lostProducerOrConsumer);
    }

    // The group only imports dummy_1, and nothing in it makes or uses wood. A link algorithm without a goal does not change that, so it
    // neither adds a link nor warns, like the default algorithm.
    [Fact]
    public void Solve_LinkAlgorithmWithoutAGoal_DoesNotAddALinkOrAWarning() {
        Sheet sheet = CreateGroup();
        IObjectWithQuality<Goods> dummy1 = Database.items.all.Single(g => g.name == "dummy_1").With(Quality.Normal);
        IObjectWithQuality<Goods> wood = Database.items.all.Single(g => g.name == "wood").With(Quality.Normal);
        sheet.group.SetGoods(dummy1, LinkAlgorithm.AllowOverConsumption, 0f);
        sheet.group.SetGoods(wood, LinkAlgorithm.AllowOverProduction, 0f);

        sheet.producerPage.SetActive();

        GroupLink import = Assert.Single(sheet.group.links, l => l.goods == dummy1);
        Assert.False(import.isConstraint);
        Assert.Empty(import.LinkWarnings);
        Assert.DoesNotContain(sheet.group.links, l => l.goods == wood);
        Assert.Equal(2, sheet.group.goods.Count); // The settings stay for when the group makes and uses the goods.
    }

    // A group link explains why it is not matched, like a link of a page.
    [Theory]
    [InlineData(ProductionLink.Flags.ChildNotMatched, 0f, "link-warning-unmatched-nested-link")]
    [InlineData(ProductionLink.Flags.LinkRecursiveNotMatched, -1f, "link-warning-negative-feedback")]
    [InlineData(ProductionLink.Flags.LinkRecursiveNotMatched, 1f, "link-warning-needs-overproduction")]
    public void LinkWarnings_OfALinkThatIsNotMatched_ExplainWhy(ProductionLink.Flags flag, float notMatchedFlow, string expectedKey) {
        Sheet sheet = CreateGroup();
        IProductionLink link = sheet.group.AddLink(Ash());
        link.flags = ProductionLink.Flags.HasProductionAndConsumption | ProductionLink.Flags.LinkNotMatched | flag;
        link.notMatchedFlow = notMatchedFlow;

        Assert.Equal([new LocalizableString0("yafc." + expectedKey).L()], link.LinkWarnings);
    }

    // An infinite or NaN goal cannot be saved.
    [Theory]
    [InlineData(float.NaN)]
    [InlineData(float.PositiveInfinity)]
    public void SetGoods_WithAGoalThatIsNotFinite_Throws(float amount) {
        Sheet sheet = CreateGroup();

        _ = Assert.Throws<ArgumentOutOfRangeException>(() => sheet.group.SetGoods(Ash(), LinkAlgorithm.Match, amount));
        Assert.Empty(sheet.group.goods);
    }

    [Fact]
    public void SetGoods_WithTheDefaultSettings_RemovesTheSettings() {
        Sheet sheet = CreateGroup();
        sheet.group.SetGoods(Ash(), LinkAlgorithm.AllowOverProduction, 1f);

        sheet.group.SetGoods(Ash(), LinkAlgorithm.Match, 0f);

        Assert.Empty(sheet.group.goods);
    }

    // Each run of "recipe" imports 5 dummy_1 and 10 dummy_2, which only the producer page uses. The ash and the dummy_3 of "recipe2" come from
    // the group's links, which constrain them, so it imports nothing. The recipes cost 1 per run without their imports.
    [Theory]
    [InlineData(2f, -3f, 11d)] // A negative cost counts as 0.
    [InlineData(float.PositiveInfinity, 1f, 11d)] // An infinite cost counts as 0.
    public void BuildGroupSolverModel_AddsTheCostOfImportsToTheRecipes(float dummy1Cost, float dummy2Cost, double expectedProducerCost) {
        Sheet sheet = CreateGroup();
        SetImportCosts(dummy1Cost, dummy2Cost);

        SolverModel model = ProductionTable.BuildGroupSolverModel(sheet.group, [sheet.producerTable, sheet.consumerTable]);

        Assert.Equal(expectedProducerCost, ColumnCost(model, sheet.producer), 4);
        Assert.Equal(1d, ColumnCost(model, sheet.consumer), 4);
    }

    // With overconsumption, the ash that the producer does not make is imported: each run of "recipe2" imports 10 ash, which costs 5 each, and
    // each run of "recipe" saves 3 of them.
    [Fact]
    public void BuildGroupSolverModel_LinkThatAllowsOverconsumption_CostsTheImportedGoods() {
        Sheet sheet = CreateGroup();
        SetImportCosts(2f, 0f);
        sheet.group.SetGoods(Ash(), LinkAlgorithm.AllowOverConsumption, 0f);

        SolverModel model = ProductionTable.BuildGroupSolverModel(sheet.group, [sheet.producerTable, sheet.consumerTable]);

        Assert.Equal(11d - 15d, ColumnCost(model, sheet.producer), 4);
        Assert.Equal(1d + 50d, ColumnCost(model, sheet.consumer), 4);
    }

    // The cost of a recipe that pays the flat price for its energy already includes it, so the imported electricity costs nothing more.
    [Theory]
    [InlineData(0f, true)]
    [InlineData(0.5f, false)]
    public void BuildGroupSolverModel_ImportedFuel_CostsOnlyWhenTheRecipeCostDoesNotIncludeTheEnergy(float energyCost, bool fuelCosts) {
        Sheet sheet = CreateGroup();
        SetImportCosts(2f, 0f);
        CostAnalysis.Instance.cost[Database.goods.all.Single(g => g.name == "electricity")] = 1f;
        Recipe recipe = (Recipe)Database.recipes.all.Single(r => r.name == "recipe");
        CostAnalysis.Instance.recipeCostBreakdown[recipe] = CostAnalysis.Instance.recipeCostBreakdown[recipe] with { EnergyCost = energyCost };

        SolverModel model = ProductionTable.BuildGroupSolverModel(sheet.group, [sheet.producerTable, sheet.consumerTable]);

        double fuel = fuelCosts ? sheet.producer.parameters.fuelUsagePerSecondPerRecipe : 0;
        Assert.True(sheet.producer.parameters.fuelUsagePerSecondPerRecipe > 0);
        Assert.Equal(11d + fuel, ColumnCost(model, sheet.producer), 4);
    }

    private static void SetImportCosts(float dummy1Cost, float dummy2Cost) {
        CostAnalysis.Instance.recipeCost[(Recipe)Database.recipes.all.Single(r => r.name == "recipe")] = 1f;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "dummy_1")] = dummy1Cost;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "dummy_2")] = dummy2Cost;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "dummy_3")] = 7f;
        CostAnalysis.Instance.cost[Database.items.all.Single(g => g.name == "ash")] = 5f;
        CostAnalysis.Instance.cost[Database.goods.all.Single(g => g.name == "electricity")] = 0f;
    }

    private static double ColumnCost(SolverModel model, RecipeRow row) => model.columnCosts[model.recipes.FindIndex(r => r.RecipeRow == row)];

    private static IObjectWithQuality<Goods> Ash() => Database.items.all.Single(g => g.name == "ash").With(Quality.Normal);

    private sealed record Sheet(Project project, PageGroup group, ProjectPage producerPage, ProductionTable producerTable, RecipeRow producer,
        ProjectPage consumerPage, ProductionTable consumerTable, RecipeRow consumer);

    private static Sheet CreateGroup() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        CostAnalysis.Instance.recipeCost[(Recipe)Database.recipes.all.Single(r => r.name == "recipe2")] = 1f;
        (ProjectPage producerPage, ProductionTable producerTable) = CreatePage(project);
        RecipeRow producer = AddRecipe(producerTable, "recipe", 10f);
        CreateLink(producerTable, "dummy_3").algorithm = LinkAlgorithm.AllowOverProduction;
        (ProjectPage consumerPage, ProductionTable consumerTable) = CreatePage(project);
        RecipeRow consumer = AddRecipe(consumerTable, "recipe2", 0f);
        PageGroup group = new(project);
        project.SetPageGroup(producerPage, group);
        project.SetPageGroup(consumerPage, group);
        project.undo.FlushPendingChanges();

        return new Sheet(project, group, producerPage, producerTable, producer, consumerPage, consumerTable, consumer);
    }

    private static (ProjectPage page, ProductionTable table) CreatePage(Project project) {
        ProjectPage page = new(project, typeof(ProductionTable));
        project.pages.Add(page);

        return (page, (ProductionTable)page.content);
    }

    private static RecipeRow AddRecipe(ProductionTable table, string recipeName, float fixedBuildings) {
        table.AddRecipe(Database.recipes.all.Single(r => r.name == recipeName).With(Quality.Normal), DataUtils.DeterministicComparer);
        RecipeRow row = table.recipes[^1];
        row.entity = Database.allCrafters.Single(c => c.name == "assembling-machine-e1").With(Quality.Normal);
        row.fixedBuildings = fixedBuildings; // This must be after the entity, because changing the entity clears the fixed buildings.

        return row;
    }

    private static ProductionLink CreateLink(ProductionTable table, string goodsName) {
        IObjectWithQuality<Goods> goods = Database.items.all.Single(g => g.name == goodsName).With(Quality.Normal);
        Assert.True(table.CreateLink(goods));

        return table.links.Single(l => l.goods == goods);
    }
}
