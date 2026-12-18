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

            foreach (string warning in ProductionLink.NotMatchedWarnings(flags, notMatchedFlow)) {
                yield return warning;
            }
        }
    }

    ProductionLink.Flags IProductionLink.flags { get => flags; set => flags = value; }
    float IProductionLink.notMatchedFlow { get => notMatchedFlow; set => notMatchedFlow = value; }
    float IProductionLink.linkFlow { set { } }
    int IProductionLink.solverIndex { get; set; }
    ProductionTable? IProductionLink.owner => null;
    IProductionLink? IProductionLink.DisplayLink => this;
}
