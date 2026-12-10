using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Xunit;

namespace Yafc.Model.Tests;

public class ProjectPageTests {
    [Fact]
    public async Task ExternalSolve_DefaultThreadSwitcher_CompletesWithoutUiInitialization() {
        ProjectPage page = new(new Project(), typeof(Summary));

        var error = await page.ExternalSolve();

        Assert.Null(error);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public async Task ExternalSolve_UsesProjectThreadSwitcher() {
        Project project = new();
        CountingModelThreadSwitcher switcher = new();
        project.modelThreadSwitcher = switcher;
        ProjectPage page = new(project, typeof(Summary));

        _ = await page.ExternalSolve();

        Assert.Equal(0, switcher.backgroundSwitches);
        Assert.Equal(2, switcher.foregroundSwitches);
    }

    [Fact]
    public async Task ExternalSolve_ForegroundContinuationRunsInsideSwitcherDispatch() {
        Project project = new();
        GuardedModelThreadSwitcher switcher = new();
        project.modelThreadSwitcher = switcher;
        ProjectPage page = new(project, typeof(Summary));

        _ = await page.ExternalSolve();

        Assert.Equal(2, switcher.foregroundSwitches);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void SetActive_SolvesAStalePage() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        Assert.True(page.IsSolutionStale()); // A new page has not been solved yet.

        page.SetActive();

        Assert.Equal(1, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void Edit_OnTheActivePage_SolvesItAgain() {
        (Project project, ProjectPage page, ProductionTable table, HoldingModelThreadSwitcher switcher) = CreatePage();
        page.SetActive();

        Edit(project, table);

        Assert.Equal(2, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void Edit_OnAnInactivePage_MarksItStaleUntilItIsActive() {
        (Project project, ProjectPage page, ProductionTable table, HoldingModelThreadSwitcher switcher) = CreatePage();
        page.SetActive();
        page.SetInactive();

        Edit(project, table);

        Assert.Equal(1, switcher.solves);
        Assert.True(page.IsSolutionStale());

        page.SetActive();

        Assert.Equal(2, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void VisualEdit_ReportsTheChangeWithoutSolving() {
        (Project project, ProjectPage page, ProductionTable table, HoldingModelThreadSwitcher switcher) = CreatePage();
        page.SetActive();
        List<bool> changes = [];
        page.contentChanged += changes.Add;

        _ = table.RecordUndo(true);
        project.undo.FlushPendingChanges();

        Assert.Equal(1, switcher.solves);
        Assert.False(page.IsSolutionStale());
        Assert.Equal([true], changes);
    }

    [Fact]
    public void SetToRecalculate_SolvesTheActivePageAgain() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        page.SetActive();

        page.SetToRecalculate();

        Assert.Equal(2, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void SetToRecalculate_OnAnInactivePage_MarksItStale() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        page.SetActive();
        page.SetInactive();

        page.SetToRecalculate();

        Assert.Equal(1, switcher.solves);
        Assert.True(page.IsSolutionStale());
    }

    [Fact]
    public async Task SolvePage_SolvesAStaleInactivePageOnce() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();

        await page.SolvePage();
        await page.SolvePage();

        Assert.Equal(1, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void Edit_DuringASolve_SolvesAgainAfterIt() {
        (Project project, ProjectPage page, ProductionTable table, HoldingModelThreadSwitcher switcher) = CreatePage();
        switcher.hold = true;
        page.SetActive();

        Edit(project, table);

        Assert.Equal(1, switcher.solves); // A page does not start a second solve while it solves.
        Assert.False(page.IsSolutionStale());

        switcher.Release();

        Assert.Equal(2, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public void SetToRecalculate_DuringASolve_SolvesAgainAfterIt() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        switcher.hold = true;
        page.SetActive();

        page.SetToRecalculate();

        Assert.Equal(1, switcher.solves);

        switcher.Release();

        Assert.Equal(2, switcher.solves);
        Assert.False(page.IsSolutionStale());
    }

    [Fact]
    public async Task RunSolveJob_StoresTheResultAndReportsTheChange() {
        (_, ProjectPage page, _, _) = CreatePage();
        page.modelError = "old error";
        List<bool> changes = [];
        page.contentChanged += changes.Add;

        await page.RunSolveJob();

        Assert.Null(page.modelError);
        Assert.Equal([false], changes);
    }

    [Fact]
    public async Task ExternalSolve_OnASolvedPage_ReturnsTheErrorWithoutSolving() {
        (_, ProjectPage page, _, HoldingModelThreadSwitcher switcher) = CreatePage();
        await page.RunSolveJob();
        page.modelError = "error";

        string error = await page.ExternalSolve();

        Assert.Equal("error", error);
        Assert.Equal(1, switcher.solves);
    }

    private static (Project project, ProjectPage page, ProductionTable table, HoldingModelThreadSwitcher switcher) CreatePage() {
        HoldingModelThreadSwitcher switcher = new();
        Project project = new() { modelThreadSwitcher = switcher };
        ProjectPage page = new(project, typeof(ProductionTable));
        project.pages.Add(page);

        return (project, page, (ProductionTable)page.content, switcher);
    }

    private static void Edit(Project project, ProductionTable table) {
        _ = table.RecordUndo();
        project.undo.FlushPendingChanges();
    }

    /// <summary>
    /// Counts the solves of production tables, which switch to the background once each. While <see cref="hold"/> is set, a solve waits in the
    /// background until <see cref="Release"/>.
    /// </summary>
    private sealed class HoldingModelThreadSwitcher : IModelThreadSwitcher, IModelThreadSwitchAwaitable, IModelThreadSwitchAwaiter {
        private Action held;

        public int solves { get; private set; }
        public bool hold { get; set; }

        public ModelThreadSwitch SwitchToBackground() {
            solves++;
            return hold ? new ModelThreadSwitch(this) : default;
        }

        public ModelThreadSwitch SwitchToForeground() => default;

        public void Release() {
            Action continuation = held;
            held = null;
            hold = false;
            continuation();
        }

        IModelThreadSwitchAwaiter IModelThreadSwitchAwaitable.GetAwaiter() => this;
        bool IModelThreadSwitchAwaiter.IsCompleted => false;
        void IModelThreadSwitchAwaiter.GetResult() { }
        void INotifyCompletion.OnCompleted(Action continuation) => held = continuation;
    }

    private sealed class GuardedModelThreadSwitcher : IModelThreadSwitcher {
        private bool inForegroundDispatch;

        public int foregroundSwitches { get; private set; }

        public ModelThreadSwitch SwitchToBackground() => default;

        public ModelThreadSwitch SwitchToForeground() {
            foregroundSwitches++;
            return new ModelThreadSwitch(new GuardedAwaitable(this));
        }

        private sealed class GuardedAwaitable(GuardedModelThreadSwitcher owner) : IModelThreadSwitchAwaitable, IModelThreadSwitchAwaiter {
            public IModelThreadSwitchAwaiter GetAwaiter() => this;
            public bool IsCompleted => false;

            public void GetResult() {
                if (!owner.inForegroundDispatch) {
                    throw new InvalidOperationException("Continuation did not run inside the foreground dispatch.");
                }
            }

            public void OnCompleted(Action continuation) {
                owner.inForegroundDispatch = true;
                try {
                    continuation();
                }
                finally {
                    owner.inForegroundDispatch = false;
                }
            }
        }
    }
}
