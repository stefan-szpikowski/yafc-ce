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
        hasSettings = settings != null;
    }

    public PageGroup group { get; }
    public IObjectWithQuality<Goods> goods { get; }
    public LinkAlgorithm algorithm { get; }
    /// <summary>
    /// The goal of the group for these goods (see <see cref="GroupGoods.amount"/>).
    /// </summary>
    public float amount { get; }
    /// <summary>How much the pages of the group make of these goods, from the last solve.</summary>
    public float made { get; internal set; }
    /// <summary>How much the pages of the group use of these goods, from the last solve.</summary>
    public float used { get; internal set; }
    /// <summary>
    /// <see langword="true"/> if the group has settings (<see cref="GroupGoods"/>) for these goods.
    /// </summary>
    public bool hasSettings { get; }
    /// <summary>
    /// <see langword="true"/> if the group both makes and uses these goods (counting the goal), so this link constrains the solution.
    /// Otherwise the group imports or exports the goods freely.
    /// </summary>
    public bool isConstraint => flags.HasFlags(ProductionLink.Flags.HasProductionAndConsumption);
    /// <summary>
    /// <see langword="true"/> if the goods have settings in the group, but nothing in the group makes or uses them, so the settings have no effect.
    /// </summary>
    public bool lostProducerOrConsumer => hasSettings && !isConstraint;
    public ProductionLink.Flags flags { get; internal set; }
    public float notMatchedFlow { get; internal set; }
    public HashSet<ISolverRow> capturedRecipes { get; } = [];
    public IEnumerable<string> LinkWarnings {
        get {
            if (lostProducerOrConsumer) {
                yield return flags.HasFlags(ProductionLink.Flags.HasProduction) ? LSs.LinkWarningNoConsumption : LSs.LinkWarningNoProduction;
            }

            if (flags.HasFlags(ProductionLink.Flags.ChildNotMatched)) {
                yield return LSs.LinkWarningUnmatchedNestedLink;
            }

            if (flags.HasFlags(ProductionLink.Flags.LinkRecursiveNotMatched)) {
                yield return notMatchedFlow <= 0f ? LSs.LinkWarningNegativeFeedback : LSs.LinkWarningNeedsOverproduction;
            }
        }
    }

    ProductionLink.Flags IProductionLink.flags { get => flags; set => flags = value; }
    float IProductionLink.notMatchedFlow { get => notMatchedFlow; set => notMatchedFlow = value; }
    float IProductionLink.linkFlow { set { } }
    int IProductionLink.solverIndex { get; set; }
    ProductionTable? IProductionLink.owner => null;
    ProductionLink? IProductionLink.DisplayLink => null;
}
