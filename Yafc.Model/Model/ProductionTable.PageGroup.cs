using System.Collections.Generic;

namespace Yafc.Model;

public partial class ProductionTable {
    /// <summary>
    /// Prepares the root tables of the pages of <paramref name="group"/> for solving, and creates one <see cref="SolverModel"/> for all of them,
    /// with a <see cref="GroupLink"/> for each goods that a page makes or uses without linking it itself, and for each goods with group settings.
    /// </summary>
    internal static SolverModel BuildGroupSolverModel(PageGroup group, List<ProductionTable> tables) {
        List<ISolverRow> allRecipes = [];
        List<IProductionLink> allLinks = [];
        Dictionary<(ProductionTable, IObjectWithQuality<Goods>), IProductionLink> extraLinks = [];
        // The links of the last solve must not be found while the pages are set up.
        group.ClearLinks();

        foreach (var table in tables) {
            table.LeaveRangeAnalysis();
            _ = table.Setup(allRecipes, allLinks, extraLinks);
        }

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

        // A goal without producers or consumers still gets a link, so the group shows that nothing makes or uses its goods.
        foreach (var goods in group.goods) {
            if (!group.FindLink(goods.goods, out _)) {
                allLinks.Add(group.AddLink(goods.goods));
            }
        }

        return CreateSolverModel(allRecipes, allLinks, false, link => link.amount);
    }

    /// <summary>
    /// Stops the range analysis of this root table and forgets its scenarios: a group is solved without the output chest mode.
    /// </summary>
    private void LeaveRangeAnalysis() {
        rangeAnalysis?.Stop();
        scenario = null;
        history.Clear();
    }
}
