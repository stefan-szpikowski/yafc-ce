using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading.Tasks;

namespace Yafc.Model;

/// <summary>
/// A group of production pages that are solved together, as one model. Every flow of linkable goods that a page does not link itself goes to a
/// <see cref="GroupLink"/> of the group. A page is in at most one group (<see cref="ProjectPage.groupGuid"/>), and a group without pages is
/// removed.
/// </summary>
/// <remarks>
/// The group keeps the solve state of its pages: an edit of any page makes the whole group stale, and one solve updates all its pages.
/// </remarks>
public class PageGroup : ModelObject<Project> {
    /// <summary>
    /// A <see cref="GroupLink.excess"/> up to this amount per second, or up to this share of what the recipes make, is a rounding error.
    /// </summary>
    private const float ExcessTolerance = 1e-4f;

    private readonly Dictionary<IObjectWithQuality<Goods>, GroupLink> linkMap = [];

    public PageGroup(Project project, Guid guid = default) : base(project) {
        this.guid = guid == default ? Guid.NewGuid() : guid;
        solveState = new SolveState(project, () => pages.Any(p => p.active), Solve, ReportSolved);
        chestMode = new ChestModeState(() => rootTables, solveState.SetToRecalculate, ReportVisualChange);
    }

    internal SolveState solveState { get; }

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

    [SkipSerialization] public IEnumerable<ProjectPage> pages => owner.pages.Where(p => p.groupGuid == guid);

    [SkipSerialization] public IEnumerable<ProductionTable> rootTables => pages.Select(p => (ProductionTable)p.content);

    internal bool FindLink(IObjectWithQuality<Goods> goods, [MaybeNullWhen(false)] out IProductionLink link) {
        bool found = linkMap.TryGetValue(goods, out GroupLink? groupLink);
        link = groupLink;

        return found;
    }

    internal void ClearLinks() => linkMap.Clear();

    internal GroupLink AddLink(IObjectWithQuality<Goods> goods) {
        GroupLink link = new(this, goods, GetSettings(goods));
        linkMap.Add(goods, link);

        return link;
    }

    /// <summary>
    /// Returns the settings of <paramref name="goods"/> in this group, or <see langword="null"/> if it has none.
    /// </summary>
    public GroupGoods? GetSettings(IObjectWithQuality<Goods> goods) => this.goods.Find(g => g.goods == goods);

    /// <summary>
    /// Sets the algorithm and the goal of <paramref name="goods"/> in this group. The default settings (<see cref="LinkAlgorithm.Match"/> and no
    /// goal) are not stored. Existing settings are changed in place, so that a chest scenario keeps the chest of the goal.
    /// </summary>
    public void SetSettings(IObjectWithQuality<Goods> goods, LinkAlgorithm algorithm, float amount) {
        if (!float.IsFinite(amount)) {
            throw new ArgumentOutOfRangeException(nameof(amount), amount, "The goal of a group must be a finite number.");
        }

        _ = this.RecordUndo();
        GroupGoods? settings = GetSettings(goods);

        if (algorithm == LinkAlgorithm.Match && amount == 0) {
            if (settings != null) {
                _ = this.goods.Remove(settings);
            }
        }
        else if (settings != null) {
            _ = settings.RecordUndo();
            settings.algorithm = algorithm;
            settings.amount = amount;
        }
        else {
            this.goods.Add(new GroupGoods(this, goods) { algorithm = algorithm, amount = amount });
        }
    }

    protected internal override void ThisChanged(bool visualOnly) {
        if (!visualOnly) {
            solveState.ModelChanged(hierarchyVersion);
        }

        // Don't propagate group changes to the project, which would make all its pages stale.
    }

    /// <summary>Solves the group and stores the error of each page in its <see cref="ProjectPage.modelError"/>.</summary>
    private async Task Solve() {
        List<ProjectPage> solvedPages = [.. pages];
        List<ProductionTable> tables = [.. rootTables];
        SolverModel model = ProductionTable.BuildGroupSolverModel(this, tables);
        tables[0].UpdateRangeAnalysis(model, solvedPages[0]);
        ChestScenario? builtScenario = tables[0].AllowShownImbalances(model);

        await owner.modelThreadSwitcher.SwitchToBackground();

        SolverModel.Solution solution = model.Solve();

        await owner.modelThreadSwitcher.SwitchToForeground();

        // A page that left or joined the group during the solve made the group stale, so it is solved again.
        if (!solvedPages.SequenceEqual(pages)) {
            return;
        }

        bool solved = ProductionTable.ApplySolution(model, solution, builtScenario, out string? error);

        for (int i = 0; i < solvedPages.Count; i++) {
            solvedPages[i].modelError = solved ? tables[i].FinishSolve(error) : error;
        }

        if (solved) {
            SumPageFlows(tables);
            SetExcess(model, solution, tables[0]);
        }
    }

    /// <summary>
    /// Adds up what each of the solved <paramref name="tables"/> exchanges with the group, in <see cref="GroupLink.made"/> and
    /// <see cref="GroupLink.used"/>.
    /// </summary>
    private static void SumPageFlows(List<ProductionTable> tables) {
        foreach (ProductionTableFlow flow in tables.SelectMany(t => t.flow)) {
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

    /// <summary>
    /// Sets the <see cref="GroupLink.excess"/> of the links in <paramref name="model"/>. It does not use the flows of the pages, which are net
    /// amounts in float: if a page makes and uses much of the goods, their rounding error is large compared to the net amount.
    /// </summary>
    /// <param name="table">The root table of a page of the group, for the shown chest scenario.</param>
    private static void SetExcess(SolverModel model, SolverModel.Solution solution, ProductionTable table) {
        double[] net = new double[model.links.Count];
        double[] made = new double[model.links.Count];

        foreach ((int row, int column, float amount) in model.coefficients) {
            double flow = amount * solution.recipesPerSecond[column];
            net[row] += flow;
            made[row] += Math.Max(0, flow);
        }

        for (int i = 0; i < model.links.Count; i++) {
            if (model.links[i] is GroupLink { isConstraint: true } link) {
                // A full chest needs only its minimum, but takes up to its amount.
                double surplus = Math.Max(0, net[i] - link.amount);
                double shortage = Math.Max(0, table.ShownAmount(link) - net[i]);
                double excess = surplus - shortage;
                link.excess = Math.Abs(excess) > ExcessTolerance * Math.Max(1, made[i]) ? (float)excess : 0;
            }
        }
    }

    private void ReportSolved() {
        foreach (ProjectPage page in pages) {
            page.ReportSolved();
        }
    }

    private void ReportVisualChange() {
        foreach (ProjectPage page in pages) {
            page.ContentChanged(visualOnly: true);
        }
    }
}
