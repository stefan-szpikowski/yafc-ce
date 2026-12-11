using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace Yafc.Model.Tests.Model;

[Collection("LuaDependentTests")]
public class SummaryTests {
    [Fact]
    public void SaveAndLoad_KeepsTheFilter() {
        (Project project, ProjectPage page) = CreateProject();
        ((Summary)page.content).filter = SummaryFilter.Goals;

        Project loaded = Project.Read(Save(project), new());

        Assert.Equal(SummaryFilter.Goals, ((Summary)loaded.pages.Single(p => p.guid == page.guid).content).filter);
    }

    // Older versions saved only whether the summary shows only the issues.
    [Theory]
    [InlineData(true, SummaryFilter.Issues)]
    [InlineData(false, SummaryFilter.All)]
    public void Load_FileWithShowOnlyIssues_ReadsItAsTheFilter(bool showOnlyIssues, SummaryFilter expected) {
        (Project project, ProjectPage page) = CreateProject();
        string json = Encoding.UTF8.GetString(Save(project));
        string oldJson = Regex.Replace(json, "\"filter\": [^,\n}]+", "\"showOnlyIssues\": " + (showOnlyIssues ? "true" : "false"));
        Assert.NotEqual(json, oldJson);

        Project loaded = Project.Read(Encoding.UTF8.GetBytes(oldJson), new());

        Assert.Equal(expected, ((Summary)loaded.pages.Single(p => p.guid == page.guid).content).filter);
    }

    private static (Project project, ProjectPage page) CreateProject() {
        Project project = LuaDependentTestHelper.GetProjectForLua("Yafc.Model.Tests.Model.ProductionTableContentTests.lua");
        ProjectPage page = new(project, typeof(Summary));
        project.pages.Add(page);

        return (project, page);
    }

    private static byte[] Save(Project project) {
        using MemoryStream stream = new();
        project.Save(stream);

        return stream.ToArray();
    }
}
