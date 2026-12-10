using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

/// <summary>
/// What joining a page to a <see cref="PageGroup"/> changes, for the player to choose before the page joins: the links of the page that would
/// keep goods out of the group, its desired products, and the goods that become linked in the group.
/// </summary>
/// <remarks>
/// The flows come from the last solve of each page.
/// </remarks>
public sealed class PageGroupJoin {
    public enum DesiredProductAction {
        /// <summary>The desired product is removed, and its goods are linked in the group.</summary>
        LinkInGroup,
        /// <summary>The desired product is removed, and its amount becomes the goal of the group.</summary>
        GroupGoal,
        /// <summary>The desired product stays on the page, so its goods stay out of the group.</summary>
        Keep,
    }

    /// <summary>
    /// A link of the page, with an amount of 0, for goods that other pages of the group make or use.
    /// </summary>
    public sealed class LinkChoice(ProductionLink link) {
        public ProductionLink link { get; } = link;
        /// <summary>If <see langword="true"/>, the link is removed, and its goods are linked in the group.</summary>
        public bool linkInGroup { get; set; } = true;
    }

    /// <summary>
    /// A desired product (or desired ingredient) of the page.
    /// </summary>
    public sealed class DesiredProductChoice(ProductionLink link, DesiredProductAction action, float groupGoal, float? existingGroupGoal,
        float groupAmount, float ungroupedAmount) {

        public ProductionLink link { get; } = link;
        public DesiredProductAction action { get; set; } = action;
        /// <summary>The goal of the group for <see cref="DesiredProductAction.GroupGoal"/>.</summary>
        public float groupGoal { get; set; } = groupGoal;
        /// <summary>The goal that the group already has for these goods, or <see langword="null"/>.</summary>
        public float? existingGroupGoal { get; } = existingGroupGoal;
        /// <summary>How much the other pages of the group use (for a desired product) or make (for a desired ingredient).</summary>
        public float groupAmount { get; } = groupAmount;
        /// <summary>How much the pages without a group use (for a desired product) or make (for a desired ingredient). They may join the group
        /// later.</summary>
        public float ungroupedAmount { get; } = ungroupedAmount;
    }

    /// <summary>
    /// Goods that the page makes or uses without a link, and that become linked in the group.
    /// </summary>
    public sealed class GoodsChoice(IObjectWithQuality<Goods> goods, LinkAlgorithm algorithm, float? existingGroupGoal, bool onlyThisPage) {
        public IObjectWithQuality<Goods> goods { get; } = goods;
        public LinkAlgorithm algorithm { get; set; } = algorithm;
        /// <summary>
        /// The goal that the group already has for these goods, or <see langword="null"/>. Once the page uses or makes them in the group, the goal
        /// may no longer be needed.
        /// </summary>
        public float? existingGroupGoal { get; } = existingGroupGoal;
        /// <summary>The goal of the group, which the player may change if the group has one.</summary>
        public float groupGoal { get; set; } = existingGroupGoal ?? 0;
        /// <summary><see langword="true"/> if no other page of the group makes or uses these goods.</summary>
        public bool onlyThisPage { get; } = onlyThisPage;
    }

    public ProjectPage page { get; }
    public PageGroup group { get; }
    public IReadOnlyList<LinkChoice> links { get; }
    public IReadOnlyList<DesiredProductChoice> desiredProducts { get; }
    public IReadOnlyList<GoodsChoice> linkedGoods { get; }

    public PageGroupJoin(ProjectPage page, PageGroup group) {
        this.page = page;
        this.group = group;
        ProductionTable table = (ProductionTable)page.content;
        Dictionary<IObjectWithQuality<Goods>, (float made, float used)> ownFlows = [];
        Dictionary<IObjectWithQuality<Goods>, (float made, float used)> otherFlows = [];
        Dictionary<IObjectWithQuality<Goods>, (float made, float used)> ungroupedFlows = [];
        AddUnlinkedFlows(table, ownFlows);

        foreach (var other in page.owner.pages) {
            if (other != page && other.content is ProductionTable otherTable) {
                if (other.group == group) {
                    AddUnlinkedFlows(otherTable, otherFlows);
                }
                else if (other.group == null) {
                    AddUnlinkedFlows(otherTable, ungroupedFlows);
                }
            }
        }

        links = [.. table.links.Where(l => l.amount == 0 && otherFlows.ContainsKey(l.goods)).Select(l => new LinkChoice(l))];

        // A goal that copies what other pages use would request it twice once these pages are in the group, so it is linked in the group by
        // default. Pages without a group may join it later; the pages of other groups cannot.
        desiredProducts = [.. table.links.Where(l => l.amount != 0).Select(l => {
            float groupAmount = opposite(otherFlows, l);
            float ungroupedAmount = opposite(ungroupedFlows, l);
            float? existingGoal = ExistingGoal(l.goods);
            DesiredProductAction action = groupAmount + ungroupedAmount > 0 ? DesiredProductAction.LinkInGroup : DesiredProductAction.GroupGoal;

            return new DesiredProductChoice(l, action, (existingGoal ?? 0) + l.amount, existingGoal, groupAmount, ungroupedAmount);
        })];

        linkedGoods = [.. ownFlows.Where(f => {
            (float made, float used) = otherFlows.GetValueOrDefault(f.Key);

            return (f.Value.made > 0 || made > 0) && (f.Value.used > 0 || used > 0);
        }).Select(f => new GoodsChoice(f.Key, group.GetGoods(f.Key)?.algorithm ?? LinkAlgorithm.Match, ExistingGoal(f.Key), !otherFlows.ContainsKey(f.Key)))];

        // How much the pages use of a desired product, or make of a desired ingredient.
        static float opposite(Dictionary<IObjectWithQuality<Goods>, (float made, float used)> flows, ProductionLink link) {
            (float made, float used) = flows.GetValueOrDefault(link.goods);

            return link.amount > 0 ? used : made;
        }
    }

    private float? ExistingGoal(IObjectWithQuality<Goods> goods) => group.GetGoods(goods)?.amount is float goal && goal != 0 ? goal : null;

    /// <summary>
    /// Adds the flows of the goods that the recipes of <paramref name="table"/> make or use without a link of the page.
    /// </summary>
    private static void AddUnlinkedFlows(ProductionTable table, Dictionary<IObjectWithQuality<Goods>, (float made, float used)> flows) {
        foreach (var row in table.GetAllRecipes()) {
            if (!row.hierarchyEnabled || row.recipe == null) {
                continue;
            }

            foreach (var product in row.Products) {
                if (product.Goods != null && product.Amount > 0) {
                    add(row, product.Goods, product.Amount, 0);
                }
            }

            foreach (var ingredient in row.Ingredients) {
                if (ingredient.Goods != null && ingredient.Amount > 0) {
                    add(row, ingredient.Goods, 0, ingredient.Amount);
                }
            }

            if (row.fuel != null && row.FuelInformation.Amount > 0) {
                add(row, row.fuel, 0, row.FuelInformation.Amount);
            }
        }

        void add(RecipeRow row, IObjectWithQuality<Goods> goods, float made, float used) {
            if (goods.target.isLinkable && (!row.FindLink(goods, out var link) || link is GroupLink)) {
                (float oldMade, float oldUsed) = flows.GetValueOrDefault(goods);
                flows[goods] = (oldMade + made, oldUsed + used);
            }
        }
    }

    /// <summary>
    /// Moves the page to the group, and applies the choices.
    /// </summary>
    public void Apply() {
        page.owner.SetPageGroup(page, group);

        foreach (var choice in links) {
            if (choice.linkInGroup) {
                LinkInGroup(choice.link);
            }
        }

        foreach (var choice in desiredProducts) {
            if (choice.action == DesiredProductAction.GroupGoal) {
                group.SetGoods(choice.link.goods, group.GetGoods(choice.link.goods)?.algorithm ?? choice.link.algorithm, choice.groupGoal);

                // A new goal keeps the minimum of the output chest of the desired product.
                if (choice.existingGroupGoal == null && group.GetGoods(choice.link.goods) is GroupGoods goal) {
                    goal.amountMin = choice.link.amountMin;
                }

                _ = choice.link.Destroy();
            }
            else if (choice.action == DesiredProductAction.LinkInGroup) {
                LinkInGroup(choice.link);
            }
        }

        foreach (var choice in linkedGoods) {
            GroupGoods? settings = group.GetGoods(choice.goods);

            if (choice.algorithm != (settings?.algorithm ?? LinkAlgorithm.Match) || choice.groupGoal != (settings?.amount ?? 0)) {
                group.SetGoods(choice.goods, choice.algorithm, choice.groupGoal);
            }
        }
    }

    /// <summary>
    /// Removes <paramref name="link"/>. Its algorithm becomes the algorithm of the group for its goods, unless the group already has settings
    /// for them.
    /// </summary>
    private void LinkInGroup(ProductionLink link) {
        if (group.GetGoods(link.goods) == null && link.algorithm != LinkAlgorithm.Match) {
            group.SetGoods(link.goods, link.algorithm, 0);
        }

        _ = link.Destroy();
    }
}
