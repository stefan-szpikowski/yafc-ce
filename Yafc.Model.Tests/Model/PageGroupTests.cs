using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Yafc.Model.Tests.Model;

[Collection("LuaDependentTests")]
public class PageGroupTests {
    [Fact]
    public void SetPageGroup_AddsANewGroupWithThePage() {
        (Project project, ProjectPage first, ProjectPage second) = CreateProject();
        PageGroup group = new(project);

        project.SetPageGroup(first, group);
        project.SetPageGroup(second, group);

        Assert.Same(group, Assert.Single(project.pageGroups));
        Assert.Same(group, first.group);
        Assert.Equal([first, second], project.GetGroupPages(group));
    }

    [Fact]
    public void SetPageGroup_KeepsTheOldGroupWhilePagesAreLeft() {
        (Project project, ProjectPage first, ProjectPage second) = CreateProject();
        PageGroup group = new(project);
        project.SetPageGroup(first, group);
        project.SetPageGroup(second, group);

        project.SetPageGroup(first, null);

        Assert.Null(first.group);
        Assert.Same(group, Assert.Single(project.pageGroups));
        Assert.Equal([second], project.GetGroupPages(group));
    }

    [Fact]
    public void SetPageGroup_RemovesTheGroupWithoutPages_AndUndoRestoresIt() {
        (Project project, ProjectPage first, ProjectPage second) = CreateProject();
        PageGroup group = new(project);
        project.SetPageGroup(first, group);
        project.undo.FlushPendingChanges();
        PageGroup other = new(project);

        project.SetPageGroup(first, other);
        project.undo.FlushPendingChanges();

        Assert.Same(other, Assert.Single(project.pageGroups));
        Assert.Same(other, first.group);

        project.undo.PerformUndo();

        Assert.Same(group, Assert.Single(project.pageGroups));
        Assert.Same(group, first.group);
        Assert.Null(second.group);
    }

    [Fact]
    public void RemovePage_OfTheLastPageOfAGroup_RemovesTheGroup_AndUndoRestoresIt() {
        (Project project, ProjectPage first, _) = CreateProject();
        PageGroup group = new(project);
        project.SetPageGroup(first, group);
        project.undo.FlushPendingChanges();

        project.RemovePage(first);
        project.undo.FlushPendingChanges();

        Assert.Empty(project.pageGroups);

        project.undo.PerformUndo();

        Assert.Same(group, Assert.Single(project.pageGroups));
        Assert.Same(group, first.group);
    }

    [Fact]
    public void SetPageGroup_OfAPageThatIsNotAProductionPage_Throws() {
        (Project project, _, _) = CreateProject();
        ProjectPage summary = new(project, typeof(Summary));
        project.pages.Add(summary);

        _ = Assert.Throws<ArgumentException>(() => project.SetPageGroup(summary, new PageGroup(project)));
    }

    [Fact]
    public void SaveAndLoad_KeepsTheGroupsOfThePages() {
        (Project project, ProjectPage first, ProjectPage second) = CreateProject();
        PageGroup group = new(project) { name = "Nauvis" };
        project.SetPageGroup(first, group);

        ErrorCollector collector = new();
        using MemoryStream stream = new();
        project.Save(stream);
        Project newProject = Project.Read(stream.ToArray(), collector);

        Assert.Equal(ErrorSeverity.None, collector.severity);
        PageGroup newGroup = Assert.Single(newProject.pageGroups);
        Assert.Equal(group.guid, newGroup.guid);
        Assert.Equal("Nauvis", newGroup.name);
        Assert.Same(newGroup, newProject.pages.Single(p => p.guid == first.guid).group);
        Assert.Null(newProject.pages.Single(p => p.guid == second.guid).group);
    }

    private static (Project project, ProjectPage first, ProjectPage second) CreateProject() {
        Project project = LuaDependentTestHelper.GetProjectForLua("Yafc.Model.Tests.Model.ProductionTableContentTests.lua");
        ProjectPage first = new(project, typeof(ProductionTable));
        ProjectPage second = new(project, typeof(ProductionTable));
        project.pages.Add(first);
        project.pages.Add(second);

        return (project, first, second);
    }
}
