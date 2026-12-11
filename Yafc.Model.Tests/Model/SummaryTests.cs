using Xunit;

namespace Yafc.Model.Tests.Model;

[Collection("LuaDependentTests")]
public class SummaryTests {
    [Fact]
    public void SaveAndLoad_KeepsTheFilter() {
        (Project project, Summary summary) = CreateProject();
        summary.filter = SummaryFilter.Goals;

        (Project loaded, _) = project.SaveAndLoad();

        Assert.Equal(SummaryFilter.Goals, ((Summary)Assert.Single(loaded.pages).content).filter);
    }

    // Older versions saved only whether the summary shows only the issues.
    [Theory]
    [InlineData("true", SummaryFilter.Issues)]
    [InlineData("false", SummaryFilter.All)]
    public void Load_FileWithShowOnlyIssues_ReadsItAsTheFilter(string showOnlyIssues, SummaryFilter expected) {
        (Project project, _) = CreateProject();

        (Project loaded, _) = project.SaveAndLoad(json => {
            string filter = $"\"filter\": {(int)SummaryFilter.All}";
            Assert.Contains(filter, json);

            return json.Replace(filter, $"\"showOnlyIssues\": {showOnlyIssues}");
        });

        Assert.Equal(expected, ((Summary)Assert.Single(loaded.pages).content).filter);
    }

    private static (Project project, Summary summary) CreateProject() {
        Project project = LuaDependentTestHelper.GetProjectForLua("Yafc.Model.Tests.Model.ProductionTableContentTests.lua");
        ProjectPage page = new(project, typeof(Summary));
        project.pages.Add(page);

        return (project, (Summary)page.content);
    }
}
