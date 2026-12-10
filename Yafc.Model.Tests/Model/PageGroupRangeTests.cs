using System;
using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests the output chest mode of a page group, with the waste-consumer sheet of ProductionTableRangeTests.lua split into two pages: make-a makes
/// a and waste on the first page, and make-b uses the waste to make b on the second page. The group links the waste, with Match.
/// </summary>
[Collection("LuaDependentTests")]
public class PageGroupRangeTests {
    [Fact]
    public async Task Analysis_FindsAStallBetweenThePages() {
        (PageGroup group, ProjectPage pageA, ProjectPage pageB) = CreateGroup();

        RangeAnalysisResult result = await SolveAndAnalyse(group, pageA);

        // When the chest of b is full, make-b uses no waste, so make-a cannot make a.
        Assert.Equal(RangeAnalysisStatus.StallFound, result.status);
        Assert.Same(((ProductionTable)pageA.content).rangeAnalysis, ((ProductionTable)pageB.content).rangeAnalysis);
    }

    [Fact]
    public async Task ShowWitness_ShowsTheScenarioOnEveryPage() {
        (PageGroup group, ProjectPage pageA, ProjectPage pageB) = CreateGroup();
        RangeAnalysisResult result = await SolveAndAnalyse(group, pageA);
        ProductionTable tableA = (ProductionTable)pageA.content;
        ProductionTable tableB = (ProductionTable)pageB.content;

        tableA.ShowWitness(result.witness!);

        Assert.Same(tableA.scenario, tableB.scenario);
        Assert.NotNull(tableB.scenario);
    }

    [Fact]
    public async Task Analysis_TreatsAGroupGoalAsAChest() {
        (PageGroup group, ProjectPage pageA, _) = CreateGroup(bAsGroupGoal: true);

        RangeAnalysisResult result = await SolveAndAnalyse(group, pageA);

        // When the chest of the goal b is full, make-b uses no waste, so make-a cannot make a.
        Assert.Equal(RangeAnalysisStatus.StallFound, result.status);
        Assert.Equal([group.GetGoods(Goods("b"))!], result.witness!.fullChests);
    }

    [Fact]
    public async Task ShowChestToggled_GivesAFullGroupGoalItsMinimum() {
        (PageGroup group, ProjectPage pageA, _) = CreateGroup(bAsGroupGoal: true);
        ProductionTable tableA = (ProductionTable)pageA.content;
        GroupGoods goal = group.GetGoods(Goods("b"))!;
        goal.amountMin = 0.25f;
        tableA.links[0].amountMin = 0.25f;

        tableA.ShowChestToggled(tableA.links[0]);
        tableA.ShowChestToggled(goal);
        _ = await pageA.ExternalSolve();

        Assert.Equal(0.25f, group.links.Single(l => l.goods == Goods("b")).made, 1e-5f);
    }

    [Fact]
    public async Task SetGoods_KeepsTheChestOfTheGoalFull() {
        (PageGroup group, ProjectPage pageA, _) = CreateGroup(bAsGroupGoal: true);
        ProductionTable tableA = (ProductionTable)pageA.content;
        GroupGoods goal = group.GetGoods(Goods("b"))!;
        tableA.ShowChestToggled(goal);

        group.SetGoods(Goods("b"), LinkAlgorithm.Match, 2);
        group.owner.undo.FlushPendingChanges();
        _ = await pageA.ExternalSolve();

        Assert.Same(goal, group.GetGoods(Goods("b")));
        Assert.True(tableA.scenario!.IsFull(goal));
    }

    private static IObjectWithQuality<Goods> Goods(string name) => Database.items.all.Single(i => i.name == name).With(Quality.Normal);

    // With overproduction of the waste allowed, the group balances in every scenario, and Stage B sizes the flows of both pages.
    [Fact]
    public async Task Sizing_CoversTheFlowsOfEveryPage() {
        (PageGroup group, ProjectPage pageA, ProjectPage pageB) = CreateGroup();
        IObjectWithQuality<Goods> waste = Database.items.all.Single(i => i.name == "waste").With(Quality.Normal);
        group.SetGoods(waste, LinkAlgorithm.AllowOverProduction, 0);
        ProductionTable tableA = (ProductionTable)pageA.content;

        RangeAnalysisResult result = await SolveAndAnalyse(group, pageA);

        RangeSizing sizing = Assert.IsType<RangeSizing>(result.sizing);
        Assert.True(sizing.isFinished);

        Assert.NotNull(sizing.TableProduction(tableA, waste, true));
        Assert.NotNull(sizing.TableConsumption((ProductionTable)pageB.content, waste));
    }

    // The summary of a page does not subtract a goal of the group from the production, like the sheet: the page gives the group all that it makes.
    [Fact]
    public async Task FlowLayout_DoesNotSubtractAGroupGoal() {
        (PageGroup group, ProjectPage pageA, ProjectPage pageB) = CreateGroup(bAsGroupGoal: true);
        group.SetGoods(Goods("waste"), LinkAlgorithm.AllowOverProduction, 0);

        _ = await SolveAndAnalyse(group, pageA);

        RangeModel model = ((ProductionTable)pageA.content).rangeAnalysis!.model!;
        int entry = model.flowLayout!.Entry((ProductionTable)pageB.content, Goods("b"));
        Assert.Contains(model.chests, c => c.link == group.GetGoods(Goods("b")));
        Assert.Equal((-1, 0.0), model.flowLayout.entryLinkAmounts[entry]);
    }

    private static async Task<RangeAnalysisResult> SolveAndAnalyse(PageGroup group, ProjectPage page) {
        _ = await page.ExternalSolve();
        ProductionTable table = (ProductionTable)page.content;
        await table.rangeAnalysis!.task;

        return table.rangeAnalysis.result;
    }

    /// <param name="bAsGroupGoal">If <see langword="true"/>, b is a goal of the group instead of a desired product of the second page.</param>
    private static (PageGroup group, ProjectPage pageA, ProjectPage pageB) CreateGroup(bool bAsGroupGoal = false) {
        Project project = LuaDependentTestHelper.GetProjectForLua("Yafc.Model.Tests.Model.ProductionTableRangeTests.lua");
        RangeAnalysis.debounce = TimeSpan.Zero;
        ProjectPage pageA = CreatePage(project, "make-a", "a");
        ProjectPage pageB = CreatePage(project, "make-b", bAsGroupGoal ? null : "b");
        PageGroup group = new(project);
        project.SetPageGroup(pageA, group);
        project.SetPageGroup(pageB, group);

        if (bAsGroupGoal) {
            group.SetGoods(Goods("b"), LinkAlgorithm.Match, 1);
        }

        project.undo.FlushPendingChanges();
        ((ProductionTable)pageA.content).rangeAnalysisEnabled = true;

        return (group, pageA, pageB);
    }

    private static ProjectPage CreatePage(Project project, string recipe, string goods) {
        ProjectPage page = new(project, typeof(ProductionTable));
        project.pages.Add(page);
        ProductionTable table = (ProductionTable)page.content;
        table.AddRecipe(Database.recipes.all.Single(r => r.name == recipe).With(Quality.Normal), DataUtils.DeterministicComparer);

        if (goods != null) {
            Assert.True(table.CreateLink(Goods(goods)));
            table.links[^1].amount = 1;
        }

        return page;
    }
}
