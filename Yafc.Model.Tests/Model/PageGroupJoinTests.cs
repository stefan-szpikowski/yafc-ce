using System.Linq;
using System.Threading.Tasks;
using Xunit;
using static Yafc.Model.Tests.ProductionTableTestHelper;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests a page that joins a group with <see cref="PageGroupJoin"/>, and leaves it, with the recipes of ProductionTableTests.InfeasibleLink.lua:
/// "recipe" makes 5 dummy_3 and 3 ash from 5 dummy_1 and 10 dummy_2, and "recipe2" makes 5 dummy_3 from 5 dummy_3 and 10 ash. The group has a page
/// with "recipe2", and the joining page has "recipe".
/// </summary>
[Collection("LuaDependentTests")]
public class PageGroupJoinTests {
    private const string SheetLua = "Yafc.Model.Tests.Model.ProductionTableTests.InfeasibleLink.lua";

    // Per second.
    private const float RunsPerBuilding = 0.75f / 5; // The crafting speed of assembling-machine-e1 / the time of both recipes.
    private const float AshMadePerBuilding = RunsPerBuilding * 3; // By "recipe".
    private const float Dummy1UsedPerBuilding = RunsPerBuilding * 5; // By "recipe".
    private const float AshUsedPerBuilding = RunsPerBuilding * 10; // By "recipe2".

    private const float GroupBuildings = 3;
    private const float PageBuildings = 10;
    private const float GroupAsh = GroupBuildings * AshUsedPerBuilding;
    private const float PageAsh = PageBuildings * AshMadePerBuilding;
    private const float PageDummy1 = PageBuildings * Dummy1UsedPerBuilding;

    [Fact]
    public async Task Create_ListsTheLinksOfGoodsThatOtherPagesUse() {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash");
        _ = CreateLink(table, "dummy_1"); // Only this page uses dummy_1.
        await Solve(group, page);

        PageGroupJoin join = new(page, group);

        PageGroupJoin.LinkChoice choice = Assert.Single(join.links);
        Assert.Same(ash, choice.link);
        Assert.True(choice.linkInGroup);
    }

    // What the page of the group uses is linked in the group. An unused part stays a goal of the group if it is more than half of the desired
    // product, and is reported as dropped otherwise.
    [Theory]
    [InlineData(2f, null, 0f, 0f, 0f)]
    [InlineData(6f, null, 6f - GroupAsh, 0f, 6f - GroupAsh)]
    [InlineData(6f, 1f, 6f - GroupAsh, 1f, 6f - GroupAsh)]
    [InlineData(10f, null, 10f - GroupAsh, 10f - GroupAsh, 0f)]
    public async Task Create_DesiredProduct_LinksWhatTheGroupUses_AndKeepsALargeUnusedPart(float amount, float? existingGoal, float expectedUnused,
        float expectedGoal, float expectedDropped) {

        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash", amount);
        group.SetSettings(ash.goods, LinkAlgorithm.Match, existingGoal ?? 0f);
        await Solve(group, page);

        PageGroupJoin join = new(page, group);

        PageGroupJoin.DesiredProductChoice choice = Assert.Single(join.desiredProducts, c => c.link == ash);
        Assert.Equal(GroupAsh, choice.groupAmount, 4);
        Assert.Equal(0f, choice.ungroupedAmount);
        Assert.Equal(expectedUnused, choice.unusedAmount, 4);
        Assert.Equal(existingGoal, choice.existingGroupGoal);
        Assert.Equal(expectedGoal, choice.groupGoal, 4);
        Assert.Equal(expectedDropped, choice.droppedAmount, 4);
    }

    [Fact]
    public async Task Create_DesiredIngredient_AddsToTheGoalOfTheGroup() {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink dummy1 = CreateLink(table, "dummy_1", -PageDummy1);
        group.SetSettings(GetGoods("dummy_1"), LinkAlgorithm.Match, -1f);
        await Solve(group, page);

        PageGroupJoin join = new(page, group);

        PageGroupJoin.DesiredProductChoice choice = Assert.Single(join.desiredProducts, c => c.link == dummy1);
        Assert.Equal(-1f, choice.existingGroupGoal);
        Assert.Equal(PageDummy1, choice.unusedAmount);
        Assert.Equal(-1f - PageDummy1, choice.groupGoal); // Nothing makes dummy_1, so the group imports it for both.
    }

    [Fact]
    public async Task Create_DesiredProduct_CountsWhatAPageUsesBeyondWhatItMakes() {
        (Project project, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash", 10f);
        (ProductionTable outsideTable, ProjectPage outsidePage) = CreatePage(project);
        _ = AddRecipe(outsideTable, "recipe", 2f);
        _ = AddRecipe(outsideTable, "recipe2", 3f);
        await Solve(group, page, outsidePage);

        PageGroupJoin join = new(page, group);

        Assert.Equal((3f * AshUsedPerBuilding) - (2f * AshMadePerBuilding), Assert.Single(join.desiredProducts, c => c.link == ash).ungroupedAmount, 4);
    }

    // What a page without a group uses stays a goal of the group, because the page may join the group later, or not. A page of another group
    // does not count.
    [Theory]
    [InlineData(false, 3f * Dummy1UsedPerBuilding, 4f - (3f * Dummy1UsedPerBuilding), 3f * Dummy1UsedPerBuilding)]
    [InlineData(true, 0f, 4f, 4f)]
    public async Task Create_DesiredProductThatAPageOutsideTheGroupUses_StaysAGoalOfTheGroup(bool otherGroup, float expectedUngroupedAmount,
        float expectedUnused, float expectedGoal) {

        (Project project, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink dummy1 = CreateLink(table, "dummy_1", 4f);
        (ProductionTable outsideTable, ProjectPage outsidePage) = CreatePage(project);
        _ = AddRecipe(outsideTable, "recipe", 3f);

        if (otherGroup) {
            project.SetPageGroup(outsidePage, new PageGroup(project));
        }

        await Solve(group, page, outsidePage);

        PageGroupJoin join = new(page, group);

        PageGroupJoin.DesiredProductChoice choice = Assert.Single(join.desiredProducts, c => c.link == dummy1);
        Assert.Equal(0f, choice.groupAmount); // The page of the group does not use dummy_1.
        Assert.Equal(expectedUngroupedAmount, choice.ungroupedAmount, 4);
        Assert.Equal(expectedUnused, choice.unusedAmount, 4);
        Assert.Equal(expectedGoal, choice.groupGoal, 4);
    }

    [Theory]
    [InlineData(false, LinkAlgorithm.AllowOverProduction)]
    [InlineData(true, LinkAlgorithm.AllowOverConsumption)]
    public async Task Apply_DesiredProduct_SetsTheAlgorithmOfTheGroup_WhichTheGroupMayAlreadyHave(bool groupHasAlgorithm, LinkAlgorithm expected) {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink dummy1 = CreateLink(table, "dummy_1", 1f, LinkAlgorithm.AllowOverProduction);

        if (groupHasAlgorithm) {
            group.SetSettings(dummy1.goods, LinkAlgorithm.AllowOverConsumption, 0f);
        }

        await Solve(group, page);
        PageGroupJoin join = new(page, group);
        Assert.Equal(expected, Assert.Single(join.desiredProducts).algorithm);

        join.Apply();

        Assert.Equal(expected, group.GetSettings(GetGoods("dummy_1"))!.algorithm);
    }

    // The minimum of the output chest is an amount of the desired product, so it is kept only by a goal that takes over the whole desired product.
    [Theory]
    [InlineData(4f, 1f)]
    [InlineData(2f, null)]
    public async Task Apply_NewGoal_KeepsTheChestMinimumOfTheWholeDesiredProduct(float groupGoal, float? expectedMin) {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink dummy1 = CreateLink(table, "dummy_1", 4f);
        dummy1.amountMin = 1f;
        await Solve(group, page);
        PageGroupJoin join = new(page, group);
        Assert.Single(join.desiredProducts).groupGoal = groupGoal;

        join.Apply();

        Assert.Equal(expectedMin, group.GetSettings(GetGoods("dummy_1"))!.amountMin);
    }

    // The joining page brings what it makes (or uses) into the group, so a goal that the group has for it is lowered by that amount. The algorithm
    // lets the page of the group be solved with the goal.
    [Theory]
    [InlineData(-3f, LinkAlgorithm.AllowOverConsumption, 0f, PageAsh, 0f)]
    [InlineData(-10f, LinkAlgorithm.AllowOverProduction, 0f, PageAsh, PageAsh - 10f)]
    [InlineData(12f, LinkAlgorithm.Match, 10f, (10f * AshUsedPerBuilding) - PageAsh, 12f - ((10f * AshUsedPerBuilding) - PageAsh))]
    [InlineData(GroupAsh, LinkAlgorithm.Match, 0f, 0f, GroupAsh)]
    public async Task Create_GoodsThatBecomeLinked_LowerTheGoalOfTheGroupByWhatThePageBrings(float existingGoal, LinkAlgorithm algorithm,
        float recipe2Buildings, float expectedPageAmount, float expectedGoal) {

        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();

        if (recipe2Buildings > 0) {
            _ = AddRecipe(table, "recipe2", recipe2Buildings);
        }

        group.SetSettings(GetGoods("ash"), algorithm, existingGoal);
        await Solve(group, page);

        PageGroupJoin join = new(page, group);

        PageGroupJoin.GoodsChoice choice = Assert.Single(join.linkedGoods, g => g.goods == GetGoods("ash"));
        Assert.Equal(existingGoal, choice.existingGroupGoal);
        Assert.Equal(expectedPageAmount, choice.pageAmount, 4);
        Assert.Equal(expectedGoal, choice.groupGoal, 4);
    }

    [Fact]
    public async Task Apply_ChangesTheGoalThatTheGroupHasForGoodsThatBecomeLinked() {
        (_, PageGroup group, ProjectPage page, _) = CreateGroup();
        group.SetSettings(GetGoods("ash"), LinkAlgorithm.Match, GroupAsh);
        await Solve(group, page);
        PageGroupJoin join = new(page, group);
        PageGroupJoin.GoodsChoice ash = Assert.Single(join.linkedGoods, g => g.goods == GetGoods("ash"));

        ash.groupGoal = 0;
        join.Apply();

        Assert.Null(group.GetSettings(GetGoods("ash")));
    }

    [Fact]
    public async Task Create_ListsTheUnlinkedGoodsThatBecomeLinked() {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        _ = AddRecipe(table, "recipe2", 1f);
        await Solve(group, page);

        PageGroupJoin join = new(page, group);

        // Both pages make and use dummy_3, and both use ash, which only this page makes.
        Assert.False(Assert.Single(join.linkedGoods, g => g.goods == GetGoods("ash")).onlyThisPage);
        Assert.False(Assert.Single(join.linkedGoods, g => g.goods == GetGoods("dummy_3")).onlyThisPage);
        // Only this page uses dummy_1, and nothing makes it.
        Assert.DoesNotContain(join.linkedGoods, g => g.goods == GetGoods("dummy_1"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Create_ListsTheGoodsOfANestedRecipe_ButNotOfADisabledOne(bool nestedEnabled) {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        table.recipes[0].enabled = false;
        (_, ProductionTable nested) = AddNestedTable(table);
        AddRecipe(nested, "recipe", PageBuildings).enabled = nestedEnabled;
        await Solve(group, page);

        PageGroupJoin join = new(page, group);

        Assert.Equal(nestedEnabled, join.linkedGoods.Any(g => g.goods == GetGoods("ash")));
    }

    // The other page of the group is empty, but the group imports dummy_1 or requests ash for its goal, so its link limits what the joining page
    // uses or makes.
    [Theory]
    [InlineData("dummy_1", -1f)]
    [InlineData("ash", 1f)]
    public async Task Create_ListsTheGoodsThatOnlyAGoalOfTheGroupUsesOrMakes(string goodsName, float goal) {
        (Project project, _, ProjectPage page, _) = CreateGroup();
        PageGroup group = CreatePageGroup(CreatePage(project).page);
        group.SetSettings(GetGoods(goodsName), LinkAlgorithm.Match, goal);
        await Solve(group, page);

        PageGroupJoin join = new(page, group);

        PageGroupJoin.GoodsChoice choice = Assert.Single(join.linkedGoods);
        Assert.Equal(GetGoods(goodsName), choice.goods);
        Assert.Equal(goal, choice.existingGroupGoal);
        Assert.False(choice.onlyThisPage);
    }

    [Fact]
    public async Task Create_ListsTheLinksOfGoodsThatOnlyAGoalOfTheGroupUsesOrMakes() {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink dummy1 = CreateLink(table, "dummy_1");
        group.SetSettings(GetGoods("dummy_1"), LinkAlgorithm.Match, -1f);
        await Solve(group, page);

        Assert.Same(dummy1, Assert.Single(new PageGroupJoin(page, group).links).link);
    }

    // The joining page makes as much ash as 3 buildings of "recipe2" use. Without a link, the page imports or leaves over the difference, so the
    // default link type of the group allows it.
    [Theory]
    [InlineData(1f, LinkAlgorithm.AllowOverProduction)]
    [InlineData(3f, LinkAlgorithm.Match)]
    [InlineData(4f, LinkAlgorithm.AllowOverConsumption)]
    public async Task Create_ForANewGroup_ListsTheGoodsThatThePageMakesAndUses_WithALinkTypeThatKeepsThePageSolvable(float recipe2Buildings,
        LinkAlgorithm expected) {

        (Project project, _, ProjectPage page, ProductionTable table) = CreateGroup();
        _ = AddRecipe(table, "recipe2", recipe2Buildings);
        PageGroup newGroup = new(project);
        await Solve(newGroup, page);

        PageGroupJoin join = new(page, newGroup);

        PageGroupJoin.GoodsChoice ash = Assert.Single(join.linkedGoods, g => g.goods == GetGoods("ash"));
        Assert.True(ash.onlyThisPage);
        Assert.Equal(expected, ash.algorithm);

        join.Apply();
        project.undo.FlushPendingChanges();

        Assert.Null(await page.ExternalSolve());
    }

    // The group links goods by its recipes, also by a recipe that does not run.
    [Fact]
    public async Task Create_ListsTheGoodsThatAnIdleRecipeUses() {
        (Project project, _, ProjectPage page, ProductionTable table) = CreateGroup();
        _ = AddRecipe(table, "recipe2");
        PageGroup newGroup = new(project);
        await Solve(newGroup, page);

        PageGroupJoin join = new(page, newGroup);

        Assert.Equal(LinkAlgorithm.AllowOverProduction, Assert.Single(join.linkedGoods, g => g.goods == GetGoods("ash")).algorithm);
    }

    [Fact]
    public async Task Create_ForAnIdlePage_ListsNoGoods() {
        (Project project, _, ProjectPage page, ProductionTable table) = CreateGroup();
        table.recipes[0].fixedBuildings = 0;
        _ = AddRecipe(table, "recipe2");
        PageGroup newGroup = new(project);
        await Solve(newGroup, page);

        Assert.Empty(new PageGroupJoin(page, newGroup).linkedGoods);
    }

    [Fact]
    public async Task Apply_MovesThePageAndAppliesTheChoices_AndUndoRestoresEverything() {
        (Project project, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash", algorithm: LinkAlgorithm.AllowOverProduction);
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 2f);
        ProductionLink dummy1 = CreateLink(table, "dummy_1", -PageDummy1);
        await Solve(group, page);
        project.undo.FlushPendingChanges();
        PageGroupJoin join = new(page, group);
        Assert.Single(join.desiredProducts, c => c.link == dummy1).groupGoal = 0f;
        Assert.Single(join.desiredProducts, c => c.link == dummy3).groupGoal = 1f;

        join.Apply();
        project.undo.FlushPendingChanges();

        Assert.Same(group, page.group);
        Assert.Empty(table.links);
        Assert.Null(group.GetSettings(dummy1.goods));
        // The algorithm of the removed ash link becomes the algorithm of the group, which had no settings for ash.
        Assert.Equal(LinkAlgorithm.AllowOverProduction, group.GetSettings(ash.goods)!.algorithm);
        Assert.Equal(1f, group.GetSettings(dummy3.goods)!.amount);

        project.undo.PerformUndo();

        Assert.Null(page.group);
        Assert.Equal(3, table.links.Count);
        Assert.Empty(group.goods);
    }

    [Fact]
    public async Task Apply_KeepsTheAlgorithmThatTheGroupAlreadyHas() {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash", algorithm: LinkAlgorithm.AllowOverProduction);
        group.SetSettings(ash.goods, LinkAlgorithm.AllowOverConsumption, 0f);
        await Solve(group, page);

        new PageGroupJoin(page, group).Apply();

        Assert.Equal(LinkAlgorithm.AllowOverConsumption, group.GetSettings(ash.goods)!.algorithm);
    }

    [Fact]
    public async Task Apply_KeepsTheRemovedLinksOfThePage_WithWhatItAddedToTheGroupGoal_AlsoAfterSaveAndLoad() {
        (Project project, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash");
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 2f);
        group.SetSettings(dummy3.goods, LinkAlgorithm.Match, 1f);
        await Solve(group, page);

        new PageGroupJoin(page, group).Apply();
        project.undo.FlushPendingChanges();

        Assert.Empty(table.links);
        Assert.Equal([ash, dummy3], table.linksOutsideGroup);
        Assert.Equal(1f + 2f, group.GetSettings(dummy3.goods)!.amount);

        (Project newProject, ErrorSeverity severity) = project.SaveAndLoad();

        Assert.Equal(ErrorSeverity.None, severity);
        ProductionTable newTable = (ProductionTable)newProject.pages.Single(p => p.guid == page.guid).content;
        Assert.Empty(newTable.links);
        ProductionLink newDummy3 = Assert.Single(newTable.linksOutsideGroup, l => l.goods.QualityName() == dummy3.goods.QualityName());
        Assert.Equal(2f, newDummy3.amount);
        Assert.Equal(2f, newDummy3.addedToGroupGoal);
    }

    // The page gets its desired product back, and the group no longer requests the 2 that the page added when it joined.
    [Theory]
    [InlineData(3f, 3f - 2f)]
    [InlineData(1.5f, null)]
    public async Task Leave_GivesThePageItsLinksBack_AndLowersTheGroupGoalByWhatThePageAdded(float groupGoal, float? expectedGroupGoal) {
        (Project project, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash");
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 2f);
        group.SetSettings(dummy3.goods, LinkAlgorithm.Match, 1f);
        await Solve(group, page);
        new PageGroupJoin(page, group).Apply();
        group.SetSettings(dummy3.goods, LinkAlgorithm.Match, groupGoal);
        project.undo.FlushPendingChanges();

        project.SetPageGroup(page, null);

        Assert.Equal([ash, dummy3], table.links);
        Assert.Empty(table.linksOutsideGroup);
        Assert.Equal(2f, dummy3.amount);
        Assert.Equal(0f, dummy3.addedToGroupGoal);
        Assert.Equal(expectedGroupGoal, group.GetSettings(dummy3.goods)?.amount);
    }

    [Fact]
    public async Task ForgetGroup_GivesACopyOfAPageItsLinksBack_AndKeepsTheGroup() {
        (Project project, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 2f);
        await Solve(group, page);
        new PageGroupJoin(page, group).Apply();
        float groupGoal = group.GetSettings(dummy3.goods)!.amount;
        ProjectPage copy = JsonUtils.Copy(page, project, new ErrorCollector())!;

        copy.ForgetGroup();

        Assert.Null(copy.group);
        ProductionTable copiedTable = (ProductionTable)copy.content;
        Assert.Equal(2f, Assert.Single(copiedTable.links, l => l.goods == dummy3.goods).amount);
        Assert.Empty(copiedTable.linksOutsideGroup);
        Assert.Equal(groupGoal, group.GetSettings(dummy3.goods)!.amount);
        Assert.Same(dummy3, Assert.Single(table.linksOutsideGroup));
    }

    // The last page takes over the desired products of the group as they are now, also those set while it was in the group.
    [Fact]
    public async Task Leave_OfTheLastPage_TakesOverTheDesiredProductsOfTheGroup() {
        (Project project, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash", algorithm: LinkAlgorithm.AllowOverProduction);
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 2f);
        ProductionLink dummy2 = CreateLink(table, "dummy_2", -1f);
        await Solve(group, page);
        new PageGroupJoin(page, group).Apply();
        group.SetSettings(dummy3.goods, LinkAlgorithm.AllowOverConsumption, 5f);
        group.SetSettings(dummy2.goods, LinkAlgorithm.Match, 0f);
        group.SetSettings(GetGoods("dummy_1"), LinkAlgorithm.Match, -1f);
        group.SetSettings(GetGoods("wood"), LinkAlgorithm.AllowOverConsumption, 0f); // Not a desired product.
        project.SetPageGroup(group.pages.Single(p => p != page), null);
        project.undo.FlushPendingChanges();

        project.SetPageGroup(page, null);

        Assert.Empty(project.pageGroups);
        Assert.Equal(["ash", "dummy_1", "dummy_2", "dummy_3"], table.links.Select(l => l.goods.target.name).Order());
        Assert.Equal(0f, dummy2.amount);
        Assert.Equal(LinkAlgorithm.AllowOverProduction, ash.algorithm); // The algorithm that the group took from the removed link.
        Assert.Equal(5f, dummy3.amount);
        Assert.Equal(LinkAlgorithm.AllowOverConsumption, dummy3.algorithm);
        Assert.Equal(-1f, Assert.Single(table.links, l => l.goods == GetGoods("dummy_1")).amount);
    }

    [Fact]
    public async Task Leave_KeepsALinkThatThePageGotInTheGroup_AndUndoRestoresTheGroup() {
        (Project project, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 2f);
        await Solve(group, page);
        new PageGroupJoin(page, group).Apply();
        ProductionLink newLink = CreateLink(table, "dummy_3");
        project.undo.FlushPendingChanges();

        project.SetPageGroup(page, null);
        project.undo.FlushPendingChanges();

        Assert.Same(newLink, Assert.Single(table.links));
        Assert.Empty(table.linksOutsideGroup);

        project.undo.PerformUndo();

        Assert.Same(group, page.group);
        Assert.Same(newLink, Assert.Single(table.links));
        Assert.Same(dummy3, Assert.Single(table.linksOutsideGroup));
        Assert.Equal(2f, dummy3.addedToGroupGoal);
    }

    /// <summary>
    /// Creates a group with a page that has <see cref="GroupBuildings"/> of "recipe2", and a page that is not in the group, with <see cref="PageBuildings"/>
    /// of "recipe".
    /// </summary>
    private static (Project project, PageGroup group, ProjectPage page, ProductionTable table) CreateGroup() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProductionTable groupTable, ProjectPage groupPage) = CreatePage(project);
        _ = AddRecipe(groupTable, "recipe2", GroupBuildings);
        PageGroup group = CreatePageGroup(groupPage);
        (ProductionTable table, ProjectPage page) = CreatePage(project);
        _ = AddRecipe(table, "recipe", PageBuildings);

        return (project, group, page, table);
    }

    private static async Task Solve(PageGroup group, params ProjectPage[] pagesOutsideGroup) {
        foreach (ProjectPage page in group.pages.Concat(pagesOutsideGroup)) {
            _ = await page.ExternalSolve();
        }
    }
}
