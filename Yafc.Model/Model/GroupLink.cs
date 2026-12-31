using System;
using System.Collections.Generic;
using Yafc.I18n;

namespace Yafc.Model;

/// <summary>
/// Links the flows of goods that the pages of a <see cref="PageGroup"/> do not link themselves. The group creates these links for each solve;
/// they are not saved.
/// </summary>
public sealed class GroupLink : IProductionLink {
    internal GroupLink(PageGroup group, IObjectWithQuality<Goods> goods, GroupGoods? settings) {
        this.group = group;
        this.goods = goods;
        algorithm = settings?.algorithm ?? LinkAlgorithm.Match;
        amount = settings?.amount ?? 0;
    }

    public PageGroup group { get; }
    public IObjectWithQuality<Goods> goods { get; }
    public LinkAlgorithm algorithm { get; }
    /// <summary>
    /// The goal of the group for these goods (see <see cref="GroupGoods.amount"/>).
    /// </summary>
    public float amount { get; }
    /// <summary>How much of these goods the pages give to the group after their own use, from the last solve.</summary>
    public float made { get; internal set; }
    /// <summary>How much of these goods the pages take from the group after their own production, from the last solve.</summary>
    public float used { get; internal set; }
    /// <summary>
    /// What the group has beyond its goal, from the last solve: a surplus that goes out unused (positive), or a shortage that comes from outside
    /// the group (negative). 0 within the rounding error, and for goods that the group imports or exports freely.
    /// </summary>
    public float excess { get; internal set; }
    /// <summary>
    /// <see langword="true"/> if the group both makes and uses these goods (counting the goal), so this link constrains the solution.
    /// Otherwise the group imports or exports the goods freely.
    /// </summary>
    public bool isConstraint => flags.HasFlags(ProductionLink.Flags.HasProductionAndConsumption);
    /// <summary>
    /// <see langword="true"/> if the goal has no effect, because nothing in the group makes the goods that a positive goal requests, or uses the
    /// goods that a negative goal imports.
    /// </summary>
    public bool goalHasNoEffect => amount != 0 && !isConstraint;
    /// <summary>
    /// <see langword="true"/> if the group has no goal for these goods and only imports or exports them, like goods without a link.
    /// </summary>
    public bool isImportOrExport => amount == 0 && !isConstraint;
    public ProductionLink.Flags flags { get; internal set; }
    public float notMatchedFlow { get; internal set; }
    public HashSet<ISolverRow> capturedRecipes { get; } = [];
    public IEnumerable<string> LinkWarnings {
        get {
            if (goalHasNoEffect) {
                yield return flags.HasFlags(ProductionLink.Flags.HasProduction) ? LSs.LinkWarningNoConsumption : LSs.LinkWarningNoProduction;
            }

            foreach (string warning in ProductionLink.NotMatchedWarnings(flags, notMatchedFlow, LSs.LinkWarningUnmatchedPageLink)) {
                yield return warning;
            }
        }
    }

    /// <summary>
    /// Returns up to how much of the <see cref="excess"/> comes from a page that gives <paramref name="pageFlow"/> to the group (or takes it, if
    /// negative): how much less the page could give or take while the group still had enough. Every page is counted as the last one to give or
    /// take, so the amounts of the pages may add up to more than the excess.
    /// </summary>
    public float PageExcess(float pageFlow) => excess > 0 ? Math.Clamp(pageFlow, 0, excess) : -Math.Clamp(-pageFlow, 0, -excess);

    ProductionLink.Flags IProductionLink.flags { get => flags; set => flags = value; }
    float IProductionLink.notMatchedFlow { get => notMatchedFlow; set => notMatchedFlow = value; }
    float IProductionLink.linkFlow { set { } }
    int IProductionLink.solverIndex { get; set; }
    ProductionTable? IProductionLink.owner => null;
    IProductionLink? IProductionLink.DisplayLink => this;
}
