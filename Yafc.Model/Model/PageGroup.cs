using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;

namespace Yafc.Model;

/// <summary>
/// A group of production pages that are solved together, as one model. Every flow that a page does not link itself goes to a
/// <see cref="GroupLink"/> of the group. A page is in at most one group (<see cref="ProjectPage.groupGuid"/>), and a group without pages is
/// removed.
/// </summary>
/// <remarks>
/// The group keeps the solve state of its pages: an edit of any page makes the whole group stale, and one solve updates all its pages.
/// </remarks>
public class PageGroup : ModelObject<Project> {
    private readonly Dictionary<IObjectWithQuality<Goods>, GroupLink> linkMap = [];
    private uint lastSolvedVersion;
    private uint currentSolvingVersion;
    private uint actualVersion;

    public PageGroup(Project project, Guid guid = default) : base(project) {
        this.guid = guid == default ? Guid.NewGuid() : guid;
        actualVersion = project.projectVersion;
        chestMode = new ChestModeState(() => pages.Select(p => (ProductionTable)p.content), SetToRecalculate, () => {
            foreach (var page in pages) {
                page.ContentChanged(true);
            }
        });
    }

    /// <summary>
    /// The state of the output chest mode of the group: its pages switch it together, and one analysis covers all their chests.
    /// </summary>
    internal ChestModeState chestMode { get; }

    public Guid guid { get; }
    public string name { get; set; } = "";
    /// <summary>
    /// The goods that have an algorithm or a goal in this group.
    /// </summary>
    public List<GroupGoods> goods { get; } = [];

    /// <summary>
    /// Gets the links of the group, from its last solve.
    /// </summary>
    [SkipSerialization] public IReadOnlyCollection<GroupLink> links => linkMap.Values;

    /// <summary>
    /// Gets the pages of this group.
    /// </summary>
    [SkipSerialization] public IEnumerable<ProjectPage> pages => owner.GetGroupPages(this);

    internal bool FindLink(IObjectWithQuality<Goods> goods, [MaybeNullWhen(false)] out IProductionLink link) {
        bool found = linkMap.TryGetValue(goods, out var groupLink);
        link = groupLink;

        return found;
    }

    internal void ClearLinks() => linkMap.Clear();

    internal GroupLink AddLink(IObjectWithQuality<Goods> goods) {
        GroupLink link = new(this, goods, GetGoods(goods));
        linkMap.Add(goods, link);

        return link;
    }

    /// <summary>
    /// Returns the settings of <paramref name="goods"/> in this group, or <see langword="null"/> if it has none.
    /// </summary>
    public GroupGoods? GetGoods(IObjectWithQuality<Goods> goods) => this.goods.Find(g => g.goods == goods);

    /// <summary>
    /// Sets the algorithm and the goal of <paramref name="goods"/> in this group. The default settings (<see cref="LinkAlgorithm.Match"/> and no
    /// goal) are not stored. Existing settings are changed in place, so that a chest scenario keeps the chest of the goal.
    /// </summary>
    public void SetGoods(IObjectWithQuality<Goods> goods, LinkAlgorithm algorithm, float amount) {
        if (!float.IsFinite(amount)) {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "The goal of a group must be a finite number.");
        }

        _ = this.RecordUndo();
        GroupGoods? settings = GetGoods(goods);

        if (algorithm == LinkAlgorithm.Match && amount == 0) {
            if (settings != null) {
                _ = this.goods.Remove(settings);
            }
        }
        else if (settings != null) {
            settings.algorithm = algorithm;
            settings.amount = amount;
        }
        else {
            this.goods.Add(new GroupGoods(this, goods) { algorithm = algorithm, amount = amount });
        }
    }

    protected internal override void ThisChanged(bool visualOnly) {
        if (!visualOnly) {
            SetToRecalculate();
        }
    }

    internal bool IsSolutionStale() => actualVersion > lastSolvedVersion && currentSolvingVersion == 0;

    internal void PageChanged(uint version) {
        actualVersion = Math.Max(actualVersion, version);
        _ = CheckSolve();
    }

    internal void SetToRecalculate() {
        lastSolvedVersion = 0;

        if (currentSolvingVersion > 0) {
            currentSolvingVersion = 1;
        }
        else {
            _ = CheckSolve();
        }
    }

    /// <summary>
    /// Solves the group if it is stale and one of its pages is active.
    /// </summary>
    internal Task CheckSolve() => IsSolutionStale() && pages.Any(p => p.active) ? RunSolveJob() : Task.CompletedTask;

    /// <summary>
    /// Solves the group if it is stale, and stores the error of each page in its <see cref="ProjectPage.modelError"/>.
    /// </summary>
    internal async Task ExternalSolve() {
        if (!IsSolutionStale()) {
            return;
        }

        currentSolvingVersion = actualVersion;

        try {
            await Solve();
        }
        finally {
            await owner.modelThreadSwitcher.SwitchToForeground();
            lastSolvedVersion = currentSolvingVersion;
            currentSolvingVersion = 0;
        }
    }

    /// <summary>
    /// Solves the group if it is stale, reports the change to all its pages, and solves again if the group changed meanwhile.
    /// </summary>
    internal async Task RunSolveJob() {
        await ExternalSolve();

        foreach (var page in pages) {
            page.ReportSolved();
        }

        await CheckSolve();
    }

    private async Task Solve() {
        List<ProjectPage> solvedPages = [.. pages];
        List<ProductionTable> tables = [.. solvedPages.Select(p => (ProductionTable)p.content)];
        SolverModel model = ProductionTable.BuildGroupSolverModel(this, tables);
        tables[0].UpdateRangeAnalysis(model, solvedPages[0]);
        ChestScenario? builtScenario = tables[0].AllowShownImbalances(model);

        await owner.modelThreadSwitcher.SwitchToBackground();

        SolverModel.Solution solution = model.Solve();

        await owner.modelThreadSwitcher.SwitchToForeground();

        bool solved = ProductionTable.ApplySolution(model, solution, builtScenario, out string? error);

        for (int i = 0; i < solvedPages.Count; i++) {
            solvedPages[i].modelError = solved ? tables[i].FinishSolve(error) : error;
        }

        if (solved) {
            // The flows of a page are what it exchanges with the group.
            foreach (var flow in tables.SelectMany(t => t.flow)) {
                if (flow.link is GroupLink link) {
                    if (flow.amount > 0) {
                        link.made += flow.amount;
                    }
                    else {
                        link.used -= flow.amount;
                    }
                }
            }
        }
    }
}
