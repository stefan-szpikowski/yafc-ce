using System.Collections.Generic;

namespace Yafc.Model;

public partial class ProductionTable {
    /// <summary>
    /// Prepares the root tables of the pages of <paramref name="group"/> for solving, and creates one <see cref="SolverModel"/> for all of them,
    /// with a <see cref="GroupLink"/> for each goods that a page makes or uses without linking it itself, and for each goal of the group.
    /// </summary>
    internal static SolverModel BuildGroupSolverModel(PageGroup group, List<ProductionTable> tables) {
        List<ISolverRow> allRecipes = [];
        List<IProductionLink> allLinks = [];
        Dictionary<(ProductionTable, IObjectWithQuality<Goods>), IProductionLink> extraLinks = [];
        // The links of the last solve must not be found while the pages are set up.
        group.ClearLinks();

        foreach (var table in tables) {
            _ = table.Setup(allRecipes, allLinks, extraLinks);
        }

        // The pages share the state of the output chest mode of the group, so any of them can handle it.
        ProductionTable lead = tables[0];
        lead.UpdateScenarios();

        foreach (var recipe in allRecipes) {
            foreach (var product in recipe.ProductsForSolver) {
                if (product.Amount > 0f) {
                    addGroupLink(product.Goods);
                }
            }

            foreach (var ingredient in recipe.IngredientsForSolver) {
                addGroupLink(ingredient.Goods);
            }

            if (recipe.fuel != null) {
                addGroupLink(recipe.fuel);
            }

            void addGroupLink(IObjectWithQuality<Goods> goods) {
                if (goods.target.isLinkable && !recipe.FindLink(goods, out _)) {
                    allLinks.Add(group.AddLink(goods));
                }
            }
        }

        // A goal without producers or consumers still gets a link, so the group shows that nothing makes or uses its goods. A link algorithm
        // alone stays in the settings without a link, because it has no effect then.
        foreach (var goods in group.goods) {
            if (goods.amount != 0 && !group.FindLink(goods.goods, out _)) {
                allLinks.Add(group.AddLink(goods.goods));
            }
        }

        SolverModel model = CreateSolverModel(allRecipes, allLinks, lead.rangeAnalysisEnabled, lead.ShownAmount);
        lead.AddChests(model);
        AddImportCosts(model);

        return model;
    }

    /// <summary>
    /// Adds the cost of the goods that the recipes import from outside the group to the costs of the recipes, so that a page that imports
    /// intermediate goods does not look cheaper than one that makes them. The goods of a link that does not constrain them, or of no link, are
    /// imported. A link that allows overconsumption imports what its producers do not make, so its producers save that cost.
    /// </summary>
    private static void AddImportCosts(SolverModel model) {
        for (int i = 0; i < model.recipes.Count; i++) {
            ISolverRow recipe = model.recipes[i];
            RecipeLinks links = recipe.links;

            foreach (var ingredient in recipe.IngredientsForSolver) {
                model.columnCosts[i] += ingredient.Amount * ImportPrice(ingredient.Goods, links.ingredients[ingredient.LinkIndex]);
            }

            float fuelAmount = recipe.parameters.fuelUsagePerSecondPerRecipe;

            if (recipe.fuel != null && fuelAmount > 0f && !PaysFlatEnergyPrice(recipe)) {
                model.columnCosts[i] += fuelAmount * ImportPrice(recipe.fuel, links.fuel);
            }

            foreach (var product in recipe.ProductsForSolver) {
                if (product.Amount > 0f && links.products[product.LinkIndex, product.Goods.quality] is IProductionLink link
                    && link.algorithm == LinkAlgorithm.AllowOverConsumption && IsConstraint(link)) {

                    model.columnCosts[i] -= product.Amount * Price(product.Goods);
                }
            }
        }

        static float ImportPrice(IObjectWithQuality<Goods> goods, IProductionLink? link)
            => link == null || !IsConstraint(link) || link.algorithm == LinkAlgorithm.AllowOverConsumption ? Price(goods) : 0;

        static bool IsConstraint(IProductionLink link) => link.flags.HasFlags(ProductionLink.Flags.HasProductionAndConsumption);

        // A negative cost would reward imports, so a recipe that voids imported goods could run without limit. Goods that cannot be
        // automated have an infinite cost.
        static float Price(IObjectWithQuality<Goods> goods) {
            float cost = goods.target.Cost();

            return float.IsFinite(cost) && cost > 0 ? cost : 0;
        }

        // The cost of a recipe that pays the flat price for its energy already includes the energy, so its fuel would be counted twice.
        static bool PaysFlatEnergyPrice(ISolverRow recipe)
            => recipe.RecipeRow?.recipe?.target is Recipe r && CostAnalysis.Instance.recipeCostBreakdown[r].EnergyCost > 0;
    }
}
