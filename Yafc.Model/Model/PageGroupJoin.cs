using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

/// <summary>
/// What joining a page to a <see cref="PageGroup"/> changes, for the player to choose before the page joins: the links of the page that would
/// keep goods out of the group, its desired products, and the goods that become linked in the group.
/// </summary>
/// <remarks>
/// The flows come from the last solve of each page. The amounts that a page uses or makes are what it uses beyond what it makes itself, and the
/// other way round.
/// </remarks>
public sealed class PageGroupJoin {
    /// <summary>
    /// The share of an amount below which a difference is treated as noise of the solves or of amounts copied from other pages.
    /// </summary>
    private const float Tolerance = 0.01f;

    /// <summary>
    /// The share of a desired product above which the part that no other page uses stays a goal of the group by default. A smaller part is more
    /// likely left over from copying what other pages used than a demand of its own.
    /// </summary>
    private const float UnusedShareKept = 0.5f;

    /// <summary>
    /// A link of the page, with an amount of 0, for goods that other pages of the group make or use, or that the group has a goal for.
    /// </summary>
    public sealed class LinkChoice(ProductionLink link) {
        public ProductionLink link { get; } = link;
        /// <summary>If <see langword="true"/>, the link is removed, and its goods are linked in the group.</summary>
        public bool linkInGroup { get; set; } = true;
    }

    /// <summary>
    /// A desired product (or desired ingredient) of the page. The page drops it, its goods are linked in the group, and the group gets the goal
    /// <see cref="groupGoal"/>.
    /// </summary>
    /// <remarks>
    /// By default, the goal of the group grows by what the pages without a group use (they may join later, which lowers the goal again, see
    /// <see cref="GoodsChoice"/>), and by the part that no other page uses, if it is large enough (see <see cref="UnusedShareKept"/>). What the
    /// other pages of the group use is linked in the group.
    /// </remarks>
    public sealed class DesiredProductChoice {
        internal DesiredProductChoice(ProductionLink link, GroupGoods? settings, float groupAmount, float ungroupedAmount) {
            this.link = link;
            this.groupAmount = groupAmount;
            this.ungroupedAmount = ungroupedAmount;
            algorithm = settings?.algorithm ?? link.algorithm;
            existingGroupGoal = ExistingGoal(settings);
            float amount = Math.Abs(link.amount);
            float notInGroup = Math.Max(0, amount - groupAmount);
            float ungroupedPart = Math.Min(notInGroup, ungroupedAmount);
            unusedAmount = notInGroup - ungroupedPart;
            float added = unusedAmount > UnusedShareKept * amount ? notInGroup : ungroupedPart;

            if (added <= Tolerance * amount) {
                added = 0;
            }

            groupGoal = (existingGroupGoal ?? 0) + (Math.Sign(link.amount) * added);
        }

        public ProductionLink link { get; }
        /// <summary>The algorithm of the group for the goods.</summary>
        public LinkAlgorithm algorithm { get; set; }
        /// <summary>The goal of the group after the page joins, including the <see cref="existingGroupGoal"/>.</summary>
        public float groupGoal { get; set; }
        /// <summary>The goal that the group already has for these goods, or <see langword="null"/>.</summary>
        public float? existingGroupGoal { get; }
        /// <summary>How much the other pages of the group use (for a desired product) or make (for a desired ingredient).</summary>
        public float groupAmount { get; }
        /// <summary>How much the pages without a group use (for a desired product) or make (for a desired ingredient).</summary>
        public float ungroupedAmount { get; }
        /// <summary>The part of the desired product that no other page uses (or of the desired ingredient that no other page makes).</summary>
        public float unusedAmount { get; }

        /// <summary>
        /// How much of the desired product (or ingredient) that the group does not use (or make) itself the <see cref="groupGoal"/> no longer
        /// requests, or 0.
        /// </summary>
        public float droppedAmount {
            get {
                float amount = Math.Abs(link.amount);
                float added = Math.Sign(link.amount) * (groupGoal - (existingGroupGoal ?? 0));
                float dropped = Math.Max(0, amount - groupAmount) - added;

                return dropped > Tolerance * amount ? dropped : 0;
            }
        }
    }

    /// <summary>
    /// Goods that the page makes or uses without a link, and that become linked in the group.
    /// </summary>
    /// <remarks>
    /// Without settings of the group, the link type keeps the plans of the pages possible: the group imports what its pages use beyond what they
    /// make, and leaves over what they make beyond what they use, as without a link.
    /// </remarks>
    public sealed class GoodsChoice {
        internal GoodsChoice(IObjectWithQuality<Goods> goods, GroupGoods? settings, bool onlyThisPage, Flows pageFlows, Flows groupFlows) {
            this.goods = goods;
            this.onlyThisPage = onlyThisPage;
            algorithm = settings?.algorithm ?? DefaultAlgorithm(groupFlows);
            existingGroupGoal = ExistingGoal(settings);

            if (existingGroupGoal is float existing) {
                pageAmount = existing > 0 ? pageFlows.net.used : pageFlows.net.made;
                float rest = Math.Max(0, Math.Abs(existing) - pageAmount);
                groupGoal = rest > Tolerance * Math.Abs(existing) ? Math.Sign(existing) * rest : 0;
            }
        }

        public IObjectWithQuality<Goods> goods { get; }
        public LinkAlgorithm algorithm { get; set; }
        /// <summary>
        /// The goal that the group already has for these goods, or <see langword="null"/>. Once the page uses or makes them in the group, the goal
        /// may no longer be needed.
        /// </summary>
        public float? existingGroupGoal { get; }
        /// <summary>
        /// How much of the goods the page uses (if the <see cref="existingGroupGoal"/> is positive) or makes (if it is negative). The group goal
        /// is lowered by this amount by default, because the page brings this demand (or supply) into the group. 0 without a group goal.
        /// </summary>
        public float pageAmount { get; }
        /// <summary>The goal of the group after the page joins, which the player may change if the group has one.</summary>
        public float groupGoal { get; set; }
        /// <summary><see langword="true"/> if no other page of the group makes or uses these goods, and the group has no goal for them.</summary>
        public bool onlyThisPage { get; }

        private static LinkAlgorithm DefaultAlgorithm(Flows flows) {
            float difference = flows.used - flows.made;

            if (Math.Abs(difference) <= Tolerance * Math.Max(flows.made, flows.used)) {
                return LinkAlgorithm.Match;
            }

            return difference > 0 ? LinkAlgorithm.AllowOverConsumption : LinkAlgorithm.AllowOverProduction;
        }
    }

    /// <summary>
    /// How much of some goods the recipes of pages make and use. <see cref="makes"/> and <see cref="uses"/> also count the recipes that do not
    /// run, because the group links goods by its recipes.
    /// </summary>
    internal readonly record struct Flows(float made, float used, bool makes, bool uses) {
        /// <summary>The same flows, with only what the pages make beyond what they use, or the other way round.</summary>
        public Flows net => this with { made = Math.Max(0, made - used), used = Math.Max(0, used - made) };

        public static Flows operator +(Flows a, Flows b) => new(a.made + b.made, a.used + b.used, a.makes || b.makes, a.uses || b.uses);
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
        Dictionary<IObjectWithQuality<Goods>, Flows> ownFlows = UnlinkedFlows(table);
        // What the rest of the group makes and uses: its other pages and its goals.
        Dictionary<IObjectWithQuality<Goods>, Flows> otherFlows = [];
        Dictionary<IObjectWithQuality<Goods>, Flows> groupNetFlows = [];
        Dictionary<IObjectWithQuality<Goods>, Flows> ungroupedNetFlows = [];

        foreach (ProjectPage other in page.owner.pages) {
            if (other != page && other.content is ProductionTable otherTable) {
                if (other.group == group) {
                    foreach ((IObjectWithQuality<Goods> goods, Flows flows) in UnlinkedFlows(otherTable)) {
                        AddFlows(otherFlows, goods, flows);
                        AddFlows(groupNetFlows, goods, flows.net);
                    }
                }
                else if (other.group == null) {
                    // A page without a group may join the group later; the pages of other groups cannot.
                    foreach ((IObjectWithQuality<Goods> goods, Flows flows) in UnlinkedFlows(otherTable)) {
                        AddFlows(ungroupedNetFlows, goods, flows.net);
                    }
                }
            }
        }

        foreach (GroupGoods goal in group.goods.Where(g => g.amount != 0)) {
            AddFlows(otherFlows, goal.goods, GoalFlows(goal));
        }

        links = [.. table.links.Where(l => l.amount == 0 && otherFlows.ContainsKey(l.goods)).Select(l => new LinkChoice(l))];

        desiredProducts = [.. table.links.Where(l => l.amount != 0)
            .Select(l => new DesiredProductChoice(l, group.GetSettings(l.goods), opposite(groupNetFlows, l), opposite(ungroupedNetFlows, l)))];

        // The goods that the group links, and that run through the link: a link without flows changes nothing.
        linkedGoods = [.. ownFlows.Select(f => (f.Key, own: f.Value, all: f.Value + otherFlows.GetValueOrDefault(f.Key)))
            .Where(f => f.all.makes && f.all.uses && (f.all.made > 0 || f.all.used > 0))
            .Select(f => new GoodsChoice(f.Key, group.GetSettings(f.Key), !otherFlows.ContainsKey(f.Key), f.own, f.all))];

        // How much the pages use of a desired product, or make of a desired ingredient.
        static float opposite(Dictionary<IObjectWithQuality<Goods>, Flows> flows, ProductionLink link) {
            Flows flow = flows.GetValueOrDefault(link.goods);

            return link.amount > 0 ? flow.used : flow.made;
        }
    }

    private static float? ExistingGoal(GroupGoods? settings) => settings?.amount is float goal && goal != 0 ? goal : null;

    /// <summary>
    /// Returns the flows of the goods that the recipes of <paramref name="table"/> make or use without a link of the page.
    /// </summary>
    private static Dictionary<IObjectWithQuality<Goods>, Flows> UnlinkedFlows(ProductionTable table) {
        Dictionary<IObjectWithQuality<Goods>, Flows> flows = [];

        foreach (RecipeRow row in table.GetAllRecipes()) {
            if (!row.hierarchyEnabled) {
                continue;
            }

            foreach (RecipeRowProduct product in row.Products) {
                if (product.Goods != null) {
                    add(row, product.Goods, new(Math.Max(0, product.Amount), 0, makes: true, uses: false));
                }
            }

            foreach (RecipeRowIngredient ingredient in row.Ingredients) {
                if (ingredient.Goods != null) {
                    add(row, ingredient.Goods, new(0, Math.Max(0, ingredient.Amount), makes: false, uses: true));
                }
            }

            foreach (RecipeRowIngredient fuel in row.FuelsInformation) {
                if (fuel.Goods != null) {
                    add(row, fuel.Goods, new(0, Math.Max(0, fuel.Amount), makes: false, uses: true));
                }
            }
        }

        return flows;

        void add(RecipeRow row, IObjectWithQuality<Goods> goods, Flows flow) {
            if (goods.target.isLinkable && (!row.FindLink(goods, out IProductionLink? link) || link is GroupLink)) {
                AddFlows(flows, goods, flow);
            }
        }
    }

    /// <summary>
    /// Returns the flows outside the group that <paramref name="goal"/> stands for: a positive goal uses the goods, and a negative goal makes them.
    /// </summary>
    private static Flows GoalFlows(GroupGoods goal)
        => goal.amount > 0 ? new(0, goal.amount, makes: false, uses: true) : new(-goal.amount, 0, makes: true, uses: false);

    private static void AddFlows(Dictionary<IObjectWithQuality<Goods>, Flows> total, IObjectWithQuality<Goods> goods, Flows flows)
        => total[goods] = total.GetValueOrDefault(goods) + flows;

    /// <summary>
    /// Moves the page to the group, and applies the choices.
    /// </summary>
    public void Apply() {
        page.owner.SetPageGroup(page, group);

        foreach (LinkChoice choice in links) {
            if (choice.linkInGroup) {
                LinkInGroup(choice.link);
            }
        }

        foreach (DesiredProductChoice choice in desiredProducts) {
            SetSettings(choice.link.goods, choice.algorithm, choice.groupGoal);

            // The minimum of the output chest is an amount of the desired product, so it is only valid for a goal that is the whole desired product.
            bool isWholeProduct = choice.existingGroupGoal == null && choice.groupGoal == choice.link.amount;

            if (isWholeProduct && group.GetSettings(choice.link.goods) is GroupGoods goal) {
                goal.amountMin = choice.link.amountMin;
            }

            SetAside(choice.link, choice.groupGoal - (choice.existingGroupGoal ?? 0));
        }

        foreach (GoodsChoice choice in linkedGoods) {
            SetSettings(choice.goods, choice.algorithm, choice.groupGoal);
        }
    }

    /// <summary>
    /// Sets the settings of the group for <paramref name="goods"/>, if they change.
    /// </summary>
    private void SetSettings(IObjectWithQuality<Goods> goods, LinkAlgorithm algorithm, float goal) {
        GroupGoods? settings = group.GetSettings(goods);

        if (algorithm != (settings?.algorithm ?? LinkAlgorithm.Match) || goal != (settings?.amount ?? 0)) {
            group.SetSettings(goods, algorithm, goal);
        }
    }

    /// <summary>
    /// Removes <paramref name="link"/> from the page. Its algorithm becomes the algorithm of the group for its goods, unless the group already has
    /// settings for them.
    /// </summary>
    private void LinkInGroup(ProductionLink link) {
        if (group.GetSettings(link.goods) == null && link.algorithm != LinkAlgorithm.Match) {
            group.SetSettings(link.goods, link.algorithm, 0);
        }

        SetAside(link, 0);
    }

    /// <summary>
    /// Moves <paramref name="link"/> to the <see cref="ProductionTable.linksOutsideGroup"/> of the page, which it gets back when it leaves the
    /// group.
    /// </summary>
    /// <param name="addedToGroupGoal">How much the page adds to the desired product of the group for the goods of the link.</param>
    private static void SetAside(ProductionLink link, float addedToGroupGoal) {
        link.RecordUndo().addedToGroupGoal = addedToGroupGoal;
        ProductionTable table = link.owner.RecordUndo();
        _ = table.links.Remove(link);
        table.linksOutsideGroup.Add(link);
        table.RebuildLinkMap();
    }
}
