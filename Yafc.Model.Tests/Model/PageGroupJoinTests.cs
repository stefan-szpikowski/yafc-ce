using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests <see cref="PageGroupJoin"/> with the recipes of ProductionTableTests.InfeasibleLink.lua: "recipe" makes 5 dummy_3 and 3 ash from 5 dummy_1
/// and 10 dummy_2, and "recipe2" makes 5 dummy_3 from 5 dummy_3 and 10 ash.
/// </summary>
/// <remarks>
/// The group has a page with "recipe2", which uses ash and dummy_3. The joining page has "recipe".
/// </remarks>
[Collection("LuaDependentTests")]
public class PageGroupJoinTests {
    private const string SheetLua = "Yafc.Model.Tests.Model.ProductionTableTests.InfeasibleLink.lua";

    [Fact]
    public void Create_ListsTheLinksOfGoodsThatOtherPagesUse() {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash", 0f);
        _ = CreateLink(table, "dummy_1", 0f); // Only this page uses dummy_1.
        Solve(group, page);

        PageGroupJoin join = new(page, group);

        PageGroupJoin.LinkChoice choice = Assert.Single(join.links);
        Assert.Same(ash, choice.link);
        Assert.True(choice.linkInGroup);
    }

    [Fact]
    public void Create_LinksInTheGroupTheDesiredProductsThatOtherPagesUse_AndMakesTheOthersGroupGoals() {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 2f);
        ProductionLink dummy1 = CreateLink(table, "dummy_1", -7.5f);
        group.SetGoods(Goods("dummy_1"), LinkAlgorithm.Match, -1f);
        Solve(group, page);

        PageGroupJoin join = new(page, group);

        PageGroupJoin.DesiredProductChoice used = Assert.Single(join.desiredProducts, c => c.link == dummy3);
        Assert.Equal(PageGroupJoin.DesiredProductAction.LinkInGroup, used.action);
        Assert.Equal(2.25f, used.groupAmount, 4); // 0.45 runs per second of "recipe2" use 2.25 dummy_3.
        Assert.Equal(0f, used.ungroupedAmount);
        Assert.Null(used.existingGroupGoal);
        PageGroupJoin.DesiredProductChoice notMade = Assert.Single(join.desiredProducts, c => c.link == dummy1);
        Assert.Equal(PageGroupJoin.DesiredProductAction.GroupGoal, notMade.action);
        Assert.Equal(-1f, notMade.existingGroupGoal);
        Assert.Equal(-8.5f, notMade.groupGoal); // The goal of the group and the amount of the page together.
    }

    // A page without a group may join the group later, so a goal that copies what it uses is linked in the group by default. A page of another
    // group cannot join, so what it uses does not count.
    [Theory]
    [InlineData(false, PageGroupJoin.DesiredProductAction.LinkInGroup, 2.25f)] // 0.45 runs per second of "recipe" use 2.25 dummy_1.
    [InlineData(true, PageGroupJoin.DesiredProductAction.GroupGoal, 0f)]
    public async Task Create_DesiredProductThatAPageOutsideTheGroupUses_IsLinkedInTheGroupIfThePageMayJoin(bool otherGroup,
        PageGroupJoin.DesiredProductAction expectedAction, float expectedUngroupedAmount) {

        (Project project, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink dummy1 = CreateLink(table, "dummy_1", 1f);
        (ProjectPage outsidePage, ProductionTable outsideTable) = CreatePage(project);
        _ = AddRecipe(outsideTable, "recipe", 3f);

        if (otherGroup) {
            project.SetPageGroup(outsidePage, new PageGroup(project));
        }

        Solve(group, page);
        _ = await outsidePage.ExternalSolve();

        PageGroupJoin join = new(page, group);

        PageGroupJoin.DesiredProductChoice choice = Assert.Single(join.desiredProducts, c => c.link == dummy1);
        Assert.Equal(expectedAction, choice.action);
        Assert.Equal(0f, choice.groupAmount); // The page of the group does not use dummy_1.
        Assert.Equal(expectedUngroupedAmount, choice.ungroupedAmount, 4);
    }

    [Fact]
    public void Apply_ChangesTheGoalThatTheGroupHasForGoodsThatBecomeLinked() {
        (_, PageGroup group, ProjectPage page, _) = CreateGroup();
        group.SetGoods(Goods("ash"), LinkAlgorithm.Match, 4.5f);
        Solve(group, page);
        PageGroupJoin join = new(page, group);
        PageGroupJoin.GoodsChoice ash = Assert.Single(join.linkedGoods, g => g.goods == Goods("ash"));
        Assert.Equal(4.5f, ash.existingGroupGoal);

        ash.groupGoal = 0;
        join.Apply();

        Assert.Null(group.GetGoods(Goods("ash")));
    }

    [Fact]
    public void Create_ListsTheUnlinkedGoodsThatBecomeLinked() {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        _ = AddRecipe(table, "recipe2", 1f);
        Solve(group, page);

        PageGroupJoin join = new(page, group);

        // Both pages make and use dummy_3, and both use ash, which only this page makes.
        Assert.False(Assert.Single(join.linkedGoods, g => g.goods == Goods("ash")).onlyThisPage);
        Assert.False(Assert.Single(join.linkedGoods, g => g.goods == Goods("dummy_3")).onlyThisPage);
        // Only this page uses dummy_1, and nothing makes it.
        Assert.DoesNotContain(join.linkedGoods, g => g.goods == Goods("dummy_1"));
    }

    [Fact]
    public void Create_ForANewGroup_ListsTheGoodsThatThePageMakesAndUses() {
        (Project project, _, ProjectPage page, ProductionTable table) = CreateGroup();
        _ = AddRecipe(table, "recipe2", 1f);
        PageGroup newGroup = new(project);
        Solve(newGroup, page);

        PageGroupJoin join = new(page, newGroup);

        Assert.True(Assert.Single(join.linkedGoods, g => g.goods == Goods("ash")).onlyThisPage);
        Assert.Equal(LinkAlgorithm.Match, Assert.Single(join.linkedGoods, g => g.goods == Goods("ash")).algorithm);
    }

    [Fact]
    public void Apply_MovesThePageAndAppliesTheChoices_AndUndoRestoresEverything() {
        (Project project, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash", 0f);
        ash.algorithm = LinkAlgorithm.AllowOverProduction;
        ProductionLink dummy3 = CreateLink(table, "dummy_3", 2f);
        ProductionLink dummy1 = CreateLink(table, "dummy_1", -7.5f);
        Solve(group, page);
        project.undo.FlushPendingChanges();
        PageGroupJoin join = new(page, group);
        Assert.Single(join.desiredProducts, c => c.link == dummy1).action = PageGroupJoin.DesiredProductAction.LinkInGroup;
        Assert.Single(join.desiredProducts, c => c.link == dummy3).action = PageGroupJoin.DesiredProductAction.GroupGoal;
        Assert.Single(join.desiredProducts, c => c.link == dummy3).groupGoal = 1f;

        join.Apply();
        project.undo.FlushPendingChanges();

        Assert.Same(group, page.group);
        Assert.Empty(table.links);
        Assert.Null(group.GetGoods(dummy1.goods));
        // The algorithm of the removed ash link becomes the algorithm of the group, which had no settings for ash.
        Assert.Equal(LinkAlgorithm.AllowOverProduction, group.GetGoods(ash.goods)!.algorithm);
        Assert.Equal(1f, group.GetGoods(dummy3.goods)!.amount);

        project.undo.PerformUndo();

        Assert.Null(page.group);
        Assert.Equal(3, table.links.Count);
        Assert.Empty(group.goods);
    }

    [Fact]
    public void Apply_KeepsTheAlgorithmThatTheGroupAlreadyHas() {
        (_, PageGroup group, ProjectPage page, ProductionTable table) = CreateGroup();
        ProductionLink ash = CreateLink(table, "ash", 0f);
        ash.algorithm = LinkAlgorithm.AllowOverProduction;
        group.SetGoods(ash.goods, LinkAlgorithm.AllowOverConsumption, 0f);
        Solve(group, page);

        new PageGroupJoin(page, group).Apply();

        Assert.Equal(LinkAlgorithm.AllowOverConsumption, group.GetGoods(ash.goods)!.algorithm);
    }

    /// <summary>
    /// Creates a group with a page that has 3 buildings of "recipe2", and a page that is not in the group, with 10 buildings of "recipe".
    /// </summary>
    private static (Project project, PageGroup group, ProjectPage page, ProductionTable table) CreateGroup() {
        Project project = LuaDependentTestHelper.GetProjectForLua(SheetLua);
        (ProjectPage groupPage, ProductionTable groupTable) = CreatePage(project);
        _ = AddRecipe(groupTable, "recipe2", 3f);
        PageGroup group = new(project);
        project.SetPageGroup(groupPage, group);
        (ProjectPage page, ProductionTable table) = CreatePage(project);
        _ = AddRecipe(table, "recipe", 10f);

        return (project, group, page, table);
    }

    private static void Solve(PageGroup group, ProjectPage page) {
        foreach (var groupPage in group.pages) {
            _ = groupPage.ExternalSolve().Result;
        }

        _ = page.ExternalSolve().Result;
    }

    private static IObjectWithQuality<Goods> Goods(string name) => Database.items.all.Single(g => g.name == name).With(Quality.Normal);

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

    private static ProductionLink CreateLink(ProductionTable table, string goodsName, float amount) {
        Assert.True(table.CreateLink(Goods(goodsName)));
        ProductionLink link = table.links.Single(l => l.goods == Goods(goodsName));
        link.amount = amount;

        return link;
    }
}
