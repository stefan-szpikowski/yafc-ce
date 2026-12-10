using System.Collections.Generic;

namespace Yafc.Model;

public partial class ProductionTable {
    /// <summary>
    /// Prepares the root tables of the pages of <paramref name="group"/> for solving, and creates one <see cref="SolverModel"/> for all of them.
    /// This replaces the links of the group with a <see cref="GroupLink"/> for each of the linkable goods that a page makes or uses without linking
    /// them itself, and for the goods of each goal of the group.
    /// </summary>
    /// <param name="tables">The root tables of all pages of <paramref name="group"/>.</param>
    internal static SolverModel BuildGroupSolverModel(PageGroup group, List<ProductionTable> tables) {
        List<ISolverRow> allRecipes = [];
        List<IProductionLink> allLinks = [];
        Dictionary<(ProductionTable, IObjectWithQuality<Goods>), IProductionLink> extraLinks = [];
        // The links of the last solve must not be found while the pages are set up.
        group.ClearLinks();

        foreach (ProductionTable table in tables) {
            table.ownChestMode?.Reset(); // The analysis of the page alone ends when it joins the group.
            _ = table.Setup(allRecipes, allLinks, extraLinks);
        }

        // The pages share the state of the output chest mode of the group, so any of them can handle it.
        ProductionTable lead = tables[0];
        lead.UpdateScenarios();

        foreach (ISolverRow recipe in allRecipes) {
            foreach (SolverProduct product in recipe.ProductsForSolver) {
                if (product.Amount > 0f) {
                    addGroupLink(product.Goods);
                }
            }

            foreach (SolverIngredient ingredient in recipe.IngredientsForSolver) {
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
        // without a goal has no effect on such goods, so they get no link.
        foreach (GroupGoods settings in group.goods) {
            if (settings.amount != 0 && !group.FindLink(settings.goods, out _)) {
                allLinks.Add(group.AddLink(settings.goods));
            }
        }

        return lead.CreateSolverModel(allRecipes, allLinks);
    }
}
