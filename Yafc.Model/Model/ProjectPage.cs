using System;
using System.Threading.Tasks;
using Yafc.I18n;

namespace Yafc.Model;

public class ProjectPage : ModelObject<Project> {
    public FactorioObject? icon { get; set; }
    public string name { get; set; } = LSs.DefaultNewPageName;
    public Guid guid { get; private set; }
    public Type contentType { get; }
    public ProjectPageContents content { get; }
    public bool active { get; private set; }
    public bool visible { get; internal set; }
    public float? scroll { get; set; }
    [SkipSerialization] public string? modelError { get; set; }
    public bool deleted { get; private set; }
    [SkipSerialization]
    public bool canDelete => contentType != typeof(Summary);
    /// <summary>
    /// The <see cref="PageGroup.guid"/> of the group of this page, or <see langword="null"/>. Use <see cref="Project.SetPageGroup"/> to change it for
    /// a page of the project.
    /// </summary>
    public Guid? groupGuid { get; set; }
    /// <summary>
    /// Gets the group of this page, or <see langword="null"/> if it is not in a group.
    /// </summary>
    [SkipSerialization]
    public PageGroup? group => groupGuid is Guid guid ? owner.pageGroups.Find(g => g.guid == guid) : null;

    private uint lastSolvedVersion;
    private uint currentSolvingVersion;
    private uint actualVersion;
    public event Action<bool>? contentChanged;

    public ProjectPage(Project project, Type contentType, Guid guid = default) : base(project) {
        this.guid = guid == default ? Guid.NewGuid() : guid;
        actualVersion = project.projectVersion;
        this.contentType = contentType;
        content = Activator.CreateInstance(contentType, this) as ProjectPageContents
            ?? throw new ArgumentException($"{nameof(contentType)} must derive from {nameof(ProjectPageContents)}", nameof(contentType));
    }

    protected internal override void AfterDeserialize() {
        base.AfterDeserialize();
        deleted = false;
    }

    internal void MarkAsDeleted() => deleted = true;

    public void GenerateNewGuid() => guid = Guid.NewGuid();

    public void SetActive() {
        this.active = true;
        _ = CheckSolve();
    }

    public void SetInactive() {
        this.active = false;
    }

    public void SetToRecalculate() {
        if (group is PageGroup pageGroup) {
            pageGroup.SetToRecalculate();

            return;
        }

        lastSolvedVersion = 0;
        if (currentSolvingVersion > 0) {
            currentSolvingVersion = 1;
        }
        else {
            _ = CheckSolve();
        }
    }

    public void ContentChanged(bool visualOnly) {
        if (!visualOnly) {
            if (group is PageGroup pageGroup) {
                pageGroup.PageChanged(hierarchyVersion);
            }
            else {
                actualVersion = hierarchyVersion;
                _ = CheckSolve();
            }
        }
        contentChanged?.Invoke(visualOnly);
    }

    public Task SolvePage() {
        if (IsSolutionStale()) {
            return RunSolveJob();
        }
        return Task.CompletedTask;
    }

    private Task CheckSolve() {
        if (group is PageGroup pageGroup) {
            return pageGroup.CheckSolve();
        }

        if (active && IsSolutionStale()) {
            return RunSolveJob();
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Returns <see langword="true"/> if the page, or its <see cref="group"/>, changed since the last solve, and no solve is running.
    /// </summary>
    public bool IsSolutionStale() => group is PageGroup pageGroup ? pageGroup.IsSolutionStale()
        : content != null && actualVersion > lastSolvedVersion && currentSolvingVersion == 0;

    protected internal override void ThisChanged(bool visualOnly) {
        // Don't propagate page changes to project
    }

    public async Task<string?> ExternalSolve() {
        if (group is PageGroup pageGroup) {
            await pageGroup.ExternalSolve();

            return modelError;
        }

        if (!IsSolutionStale()) {
            return modelError;
        }

        currentSolvingVersion = actualVersion;
        try {
            string? error = await content.Solve(this);
            await owner.modelThreadSwitcher.SwitchToForeground();
            return error;
        }
        finally {
            await owner.modelThreadSwitcher.SwitchToForeground();
            lastSolvedVersion = currentSolvingVersion;
            currentSolvingVersion = 0;
        }
    }

    public async Task RunSolveJob() {
        if (group is PageGroup pageGroup) {
            await pageGroup.RunSolveJob();

            return;
        }

        modelError = await ExternalSolve();
        ReportSolved();
        await CheckSolve();
    }

    internal void ReportSolved() => contentChanged?.Invoke(false);
}

public abstract class ProjectPageContents(ModelObject page) : ModelObject<ModelObject>(page) {
    public virtual void InitNew() { }
    public abstract Task<string?> Solve(ProjectPage page);

    protected internal override void ThisChanged(bool visualOnly) {
        if (owner is ProjectPage page) {
            page.ContentChanged(visualOnly);
        }

        base.ThisChanged(visualOnly);
    }
}
