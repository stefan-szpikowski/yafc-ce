using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Xunit;
using static Yafc.Model.Tests.ProductionTableTestHelper;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests the output chest mode of a page group, with the waste-consumer sheet of ProductionTableRangeTests.lua split into two pages: make-a makes
/// a and waste on the first page, and make-b uses the waste to make b on the second page. The group links the waste, with Match.
/// </summary>
[Collection("LuaDependentTests")]
public class PageGroupRangeTests {
    [Fact]
    public async Task Analysis_FindsAStallBetweenThePages() {
        (_, ProjectPage pageA, ProjectPage pageB) = CreateGroup();

        RangeAnalysisResult result = await SolveAndAnalyse(pageA);

        // When the chest of b is full, make-b uses no waste, so make-a cannot make a.
        Assert.Equal(RangeAnalysisStatus.StallFound, result.status);
        Assert.Same(((ProductionTable)pageA.content).rangeAnalysis, ((ProductionTable)pageB.content).rangeAnalysis);
    }

    [Fact]
    public async Task ShowWitness_ShowsTheScenarioOnEveryPage() {
        (_, ProjectPage pageA, ProjectPage pageB) = CreateGroup();
        RangeAnalysisResult result = await SolveAndAnalyse(pageA);
        ProductionTable tableA = (ProductionTable)pageA.content;
        ProductionTable tableB = (ProductionTable)pageB.content;

        tableA.ShowWitness(result.witness!);

        Assert.Same(tableA.scenario, tableB.scenario);
        Assert.NotNull(tableB.scenario);
    }

    // With the chest of the goal b full, the desired product a of the first page gets nothing, and the second page shows that too.
    [Fact]
    public async Task IsStalled_InTheShownWitness_FindsTheChestThatGetsNothing() {
        (PageGroup group, ProjectPage pageA, ProjectPage pageB) = CreateGroup(bAsGroupGoal: true);
        RangeAnalysisResult result = await SolveAndAnalyse(pageA);
        ProductionTable tableA = (ProductionTable)pageA.content;
        ProductionTable tableB = (ProductionTable)pageB.content;

        tableB.ShowWitness(result.witness!);
        _ = await pageA.ExternalSolve();

        Assert.True(tableB.IsStalled(tableA.links[0]));
        Assert.False(tableB.IsStalled(group.GetSettings(GetGoods("b"))!));
    }

    [Fact]
    public async Task IsStalled_InAScenarioWithSeveralStalledChests_FindsEachOfThem() {
        (PageGroup group, ProjectPage pageA, _) = CreateGroup(bAsGroupGoal: true);
        ProductionTable tableA = (ProductionTable)pageA.content;
        ProductionLink a = tableA.links[0];
        GroupGoods goal = group.GetSettings(GetGoods("b"))!;
        _ = await pageA.ExternalSolve();

        tableA.ShowScenario(new ChestScenario([], [], []) { stall = true, slowestGoals = [a, ((IOutputChest)goal).chestLink!] });

        Assert.True(tableA.IsStalled(a));
        Assert.True(tableA.IsStalled(goal));
    }

    [Fact]
    public void IsChest_IsForThePositiveGoalsOfTheGroupAndItsPages_InTheOutputChestMode() {
        (PageGroup group, ProjectPage pageA, ProjectPage pageB) = CreateGroup(bAsGroupGoal: true);
        ProductionTable tableA = (ProductionTable)pageA.content;
        ProductionTable tableB = (ProductionTable)pageB.content;
        ProductionLink a = tableA.links[0];
        ProductionLink linkWithoutAmount = CreateLink(tableA, "waste");
        ProductionLink ingredient = CreateLink(tableB, "waste", -1f);
        (ProductionTable outsideTable, ProjectPage outsidePage) = CreatePage(group.owner);
        ProductionLink outsideLink = CreateLink(outsideTable, "a", 1f);
        PageGroup otherGroup = CreatePageGroup(outsidePage);
        otherGroup.SetSettings(GetGoods("b"), LinkAlgorithm.Match, 1f);
        GroupGoods goal = group.GetSettings(GetGoods("b"))!;

        Assert.True(tableB.IsChest(a));
        Assert.True(tableB.IsChest(goal));
        Assert.False(tableB.IsChest(linkWithoutAmount));
        Assert.False(tableB.IsChest(ingredient));
        Assert.False(tableB.IsChest(outsideLink));
        Assert.False(tableB.IsChest(otherGroup.GetSettings(GetGoods("b"))!));

        tableA.rangeAnalysisEnabled = false;

        Assert.False(tableB.IsChest(a));
        Assert.False(tableB.IsChest(goal));
    }

    [Fact]
    public async Task Analysis_TreatsAGroupGoalAsAChest() {
        (PageGroup group, ProjectPage pageA, _) = CreateGroup(bAsGroupGoal: true);

        RangeAnalysisResult result = await SolveAndAnalyse(pageA);

        // When the chest of the goal b is full, make-b uses no waste, so make-a cannot make a.
        Assert.Equal(RangeAnalysisStatus.StallFound, result.status);
        Assert.Equal([group.GetSettings(GetGoods("b"))!], result.witness!.fullChests);
    }

    [Fact]
    public async Task ShowChestToggled_GivesAFullGroupGoalItsMinimum() {
        (PageGroup group, ProjectPage pageA, _) = CreateGroup(bAsGroupGoal: true);
        ProductionTable tableA = (ProductionTable)pageA.content;
        GroupGoods goal = group.GetSettings(GetGoods("b"))!;
        goal.amountMin = 0.25f;
        tableA.links[0].amountMin = 0.25f;

        tableA.ShowChestToggled(tableA.links[0]);
        tableA.ShowChestToggled(goal);
        _ = await pageA.ExternalSolve();

        Assert.Equal(goal.amountMin.Value, group.links.Single(l => l.goods == GetGoods("b")).made, 1e-5f);
    }

    // The Summary page shows groups without an open page, and solves them when their pages report a change.
    [Fact]
    public void ShowChestToggled_ReportsTheChangeOnEveryPage() {
        (PageGroup group, ProjectPage pageA, ProjectPage pageB) = CreateGroup(bAsGroupGoal: true);
        List<(ProjectPage page, bool visualOnly)> reported = [];
        pageA.contentChanged += visualOnly => reported.Add((pageA, visualOnly));
        pageB.contentChanged += visualOnly => reported.Add((pageB, visualOnly));

        ((ProductionTable)pageA.content).ShowChestToggled(group.GetSettings(GetGoods("b"))!);

        Assert.Equal([(pageA, true), (pageB, true)], reported);
        Assert.True(pageA.IsSolutionStale());
    }

    // A full chest of the goal b gets the 1 b that make-b makes from the waste of a.
    [Theory]
    [InlineData(0.5f, 1f - 0.5f)]
    [InlineData(2f, 0f)]
    public async Task Solve_FullGroupGoal_HasAnExcessOnlyBeyondItsAmount(float amount, float expectedExcess) {
        (PageGroup group, ProjectPage pageA, _) = CreateGroup(bAsGroupGoal: true);
        ProductionTable tableA = (ProductionTable)pageA.content;
        group.SetSettings(GetGoods("b"), LinkAlgorithm.AllowOverProduction, amount);
        group.owner.undo.FlushPendingChanges();

        tableA.ShowChestToggled(group.GetSettings(GetGoods("b"))!);
        _ = await pageA.ExternalSolve();

        Assert.Equal(expectedExcess, group.links.Single(l => l.goods == GetGoods("b")).excess, 1e-5f);
    }

    [Theory]
    [InlineData(1f, false)]
    [InlineData(2f, true)]
    [InlineData(0f, true)]
    public void IsStale_WhenTheAmountOfAGroupGoalChanged(float newAmount, bool expected) {
        (PageGroup group, ProjectPage pageA, _) = CreateGroup(bAsGroupGoal: true);
        ProductionTable tableA = (ProductionTable)pageA.content;
        tableA.ShowChestToggled(group.GetSettings(GetGoods("b"))!);

        group.SetSettings(GetGoods("b"), LinkAlgorithm.AllowOverProduction, newAmount);

        Assert.Equal(expected, tableA.scenario!.IsStale());
    }

    [Fact]
    public async Task SetSettings_KeepsTheChestOfTheGoalFull() {
        (PageGroup group, ProjectPage pageA, _) = CreateGroup(bAsGroupGoal: true);
        ProductionTable tableA = (ProductionTable)pageA.content;
        GroupGoods goal = group.GetSettings(GetGoods("b"))!;
        tableA.ShowChestToggled(goal);

        group.SetSettings(GetGoods("b"), LinkAlgorithm.Match, 2);
        group.owner.undo.FlushPendingChanges();
        _ = await pageA.ExternalSolve();

        Assert.Same(goal, group.GetSettings(GetGoods("b")));
        Assert.True(tableA.scenario!.IsFull(goal));
    }

    [Fact]
    public void Leave_OfTheLastPage_TakesOverTheMinimumOfAGroupGoal() {
        (PageGroup group, ProjectPage pageA, ProjectPage pageB) = CreateGroup(bAsGroupGoal: true);
        group.GetSettings(GetGoods("b"))!.amountMin = 0.25f;

        group.owner.SetPageGroup(pageA, null);
        group.owner.SetPageGroup(pageB, null);

        Assert.Equal(0.25f, Assert.Single(((ProductionTable)pageB.content).links).amountMin);
    }

    private static async Task<RangeAnalysisResult> SolveAndAnalyse(ProjectPage page) {
        _ = await page.ExternalSolve();
        ProductionTable table = (ProductionTable)page.content;
        await table.rangeAnalysis!.task;

        return table.rangeAnalysis.result;
    }

    /// <param name="bAsGroupGoal">If <see langword="true"/>, b is a goal of the group instead of a desired product of the second page.</param>
    private static (PageGroup group, ProjectPage pageA, ProjectPage pageB) CreateGroup(bool bAsGroupGoal = false) {
        Project project = LuaDependentTestHelper.GetProjectForLua("Yafc.Model.Tests.Model.ProductionTableRangeTests.lua");
        RangeAnalysis.debounce = TimeSpan.Zero;
        ProjectPage pageA = CreateSheet(project, "make-a", "a");
        ProjectPage pageB = CreateSheet(project, "make-b", bAsGroupGoal ? null : "b");
        PageGroup group = CreatePageGroup(pageA, pageB);

        if (bAsGroupGoal) {
            group.SetSettings(GetGoods("b"), LinkAlgorithm.Match, 1);
        }

        project.undo.FlushPendingChanges();
        ((ProductionTable)pageA.content).rangeAnalysisEnabled = true;

        return (group, pageA, pageB);
    }

    /// <summary>Creates a page with <paramref name="recipe"/>, and one <paramref name="desiredProduct"/> per second, if it is not <see langword="null"/>.</summary>
    private static ProjectPage CreateSheet(Project project, string recipe, string desiredProduct) {
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        _ = AddRecipe(table, recipe, crafterName: "assembling-machine");

        if (desiredProduct != null) {
            _ = CreateLink(table, desiredProduct, 1f);
        }

        return page;
    }
}
