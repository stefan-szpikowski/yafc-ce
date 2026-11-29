using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

/// <summary>
/// How the quantities that the sheet shows depend on the recipes per second of the columns, for the sizing of the range analysis.
/// It is created on the model thread and never touches the sheet afterwards, so the analysis can evaluate it for any state in the background.
/// </summary>
/// <remarks>
/// The flows of the tables are linear in the recipes per second: the flow of a goods in a table (<see cref="ProductionTable.flow"/>) is the
/// production minus the consumption of the rows of the table and of its nested tables, without the nested tables that link the goods.
/// Like <see cref="ProductionTable"/>'s flow calculation, a link removes its goods from its table's flow when it is balanced: here, when it
/// is a constrained <see cref="LinkAlgorithm.Match"/> link without an overproduction limit, because the analysis balances those links in every
/// state that it sizes. A link that allows overproduction or overconsumption, or that has an overproduction limit, keeps its goods in the flow, so
/// its surplus is reported; in the range analysis mode the sheet keeps it too, also when the shown state balances the link.
/// </remarks>
internal sealed class RangeFlowLayout {
    private readonly Dictionary<(ProductionTable table, IObjectWithQuality<Goods> goods), int> entryIndex;
    private readonly Dictionary<RecipeRow, int> columnIndex;

    private RangeFlowLayout(RecipeRow?[] columnRows, (ProductionTable table, IObjectWithQuality<Goods> goods)[] entries,
        (int chest, double amount)[] entryLinkAmounts, (int entry, double amount)[][] columnFlows) {

        this.columnRows = columnRows;
        this.entries = entries;
        this.entryLinkAmounts = entryLinkAmounts;
        this.columnFlows = columnFlows;
        entryIndex = [];
        columnIndex = [];

        for (int i = 0; i < entries.Length; i++) {
            entryIndex[entries[i]] = i;
        }

        for (int column = 0; column < columnRows.Length; column++) {
            if (columnRows[column] is RecipeRow row) {
                columnIndex[row] = column;
            }
        }
    }

    /// <summary>Returns the column of a recipe row, or -1.</summary>
    public int Column(RecipeRow row) => columnIndex.TryGetValue(row, out int column) ? column : -1;

    /// <summary>The recipe row of each column, or <see langword="null"/> for the columns that are not recipe rows.</summary>
    public RecipeRow?[] columnRows { get; }

    /// <summary>The flows of the tables: each entry is one goods in the flow of one table.</summary>
    public (ProductionTable table, IObjectWithQuality<Goods> goods)[] entries { get; }

    /// <summary>
    /// For each entry, the amount of the link that the summary of the table subtracts from the production (the link that the table finds for the
    /// goods): the index of its chest, or -1 and its constant amount.
    /// </summary>
    public (int chest, double amount)[] entryLinkAmounts { get; }

    /// <summary>For each column, the change of the entries per recipe run (production positive, consumption negative).</summary>
    public (int entry, double amount)[][] columnFlows { get; }

    public int entryCount => entries.Length;

    /// <summary>Returns the index of the entry of a goods in the flow of a table, or -1.</summary>
    public int Entry(ProductionTable table, IObjectWithQuality<Goods> goods) => entryIndex.TryGetValue((table, goods), out int index) ? index : -1;

    /// <summary>
    /// Computes the flow of every entry for the given recipes per second.
    /// </summary>
    public void Evaluate(double[] recipesPerSecond, double[] flows) {
        Array.Clear(flows);

        for (int column = 0; column < columnFlows.Length; column++) {
            double value = recipesPerSecond[column];

            if (value == 0) {
                continue;
            }

            foreach (var (entry, amount) in columnFlows[column]) {
                flows[entry] += amount * value;
            }
        }
    }

    /// <summary>
    /// Returns a short description of the first difference from <paramref name="other"/>, for the log, or <see langword="null"/> if it describes
    /// the same flows of the same rows.
    /// </summary>
    public string? Difference(RangeFlowLayout other) {
        if (!entries.SequenceEqual(other.entries)) {
            return "flow entries";
        }

        if (!entryLinkAmounts.SequenceEqual(other.entryLinkAmounts)) {
            return "link amounts of the flows";
        }

        if (!columnRows.SequenceEqual(other.columnRows)) {
            return "rows";
        }

        for (int column = 0; column < columnFlows.Length; column++) {
            if (!columnFlows[column].SequenceEqual(other.columnFlows[column])) {
                return "flows of " + (columnRows[column]?.recipe?.QualityName() ?? column.ToString());
            }
        }

        return null;
    }

    /// <summary>
    /// Creates the layout of a sheet that was just built for its solve (the links have their flags, and the rows their parameters).
    /// </summary>
    /// <param name="root">The root table of the sheet.</param>
    /// <param name="model">The linear program of the sheet.</param>
    /// <param name="chests">The chests of the range analysis (without the desired products whose minimum equals their amount).</param>
    public static RangeFlowLayout Create(ProductionTable root, SolverModel model, RangeChest[] chests) {
        RecipeRow?[] columnRows = [.. model.recipes.Select(r => r.RecipeRow)];
        Dictionary<RecipeRow, int> columnOf = [];

        for (int column = 0; column < columnRows.Length; column++) {
            if (columnRows[column] is RecipeRow row) {
                columnOf[row] = column;
            }
        }

        Dictionary<ProductionLink, int> chestOf = [];

        for (int i = 0; i < chests.Length; i++) {
            if (chests[i].link is ProductionLink link) {
                chestOf[link] = i;
            }
        }

        List<(ProductionTable table, IObjectWithQuality<Goods> goods)> entries = [];
        List<(int chest, double amount)> linkAmounts = [];
        Dictionary<(ProductionTable, IObjectWithQuality<Goods>), int> entryIndex = [];
        Dictionary<int, double>[] flows = [.. columnRows.Select(_ => new Dictionary<int, double>())];

        int Entry(ProductionTable table, IObjectWithQuality<Goods> goods) {
            if (!entryIndex.TryGetValue((table, goods), out int index)) {
                index = entries.Count;
                entryIndex[(table, goods)] = index;
                entries.Add((table, goods));
                // Like the summary of the table (ProductionTable.SummaryAmount), which subtracts the amount of the link it finds: for a chest, the
                // amount of the chest in the state (RangeModel.SummaryAmounts), but the maximum of a chest with an overproduction limit.
                (int, double) linkAmount = !table.FindLink(goods, out IProductionLink? link) ? (-1, 0)
                    : link is ProductionLink { overproductionLimitInEffect: null } productionLink && chestOf.TryGetValue(productionLink, out int chest)
                    ? (chest, 0) : (-1, link.amount);
                linkAmounts.Add(linkAmount);
            }

            return index;
        }

        void AddRow(RecipeRow row, ProductionTable flowTable) {
            if (!columnOf.TryGetValue(row, out int column)) {
                return;
            }

            foreach (var (goods, amount) in PerRecipeFlow(row)) {
                // The flow of a nested table is added to its parent's flow, unless the table links the goods.
                for (ProductionTable? table = flowTable; table != null && !RemovesGoods(table, goods); table = (table.owner as RecipeRow)?.owner) {
                    int entry = Entry(table, goods);
                    flows[column][entry] = flows[column].GetValueOrDefault(entry) + amount;
                }
            }
        }

        void AddTable(ProductionTable table, RecipeRow? include) {
            if (include != null) {
                AddRow(include, table);
            }

            foreach (var recipe in table.recipes) {
                if (!recipe.enabled) {
                    continue;
                }

                if (recipe.subgroup != null) {
                    AddTable(recipe.subgroup, recipe);
                }
                else {
                    AddRow(recipe, table);
                }
            }
        }

        AddTable(root, null);

        return new RangeFlowLayout(columnRows, [.. entries], [.. linkAmounts],
            [.. flows.Select(f => f.Where(x => x.Value != 0).OrderBy(x => x.Key).Select(x => (x.Key, x.Value)).ToArray())]);
    }

    /// <summary>
    /// Returns <see langword="true"/> if the table has a balanced link of the goods, which removes the goods from the table's flow. A link with an
    /// overproduction limit keeps them, so that its surplus is reported.
    /// </summary>
    private static bool RemovesGoods(ProductionTable table, IObjectWithQuality<Goods> goods)
        => table.linkMap.TryGetValue(goods, out IProductionLink? link) && link.algorithm == LinkAlgorithm.Match
        && link is not ProductionLink { overproductionLimitInEffect: not null }
        && link.flags.HasFlags(ProductionLink.Flags.HasProductionAndConsumption) && !link.flags.HasFlagAny(ProductionLink.Flags.LinkNotMatched);

    /// <summary>
    /// Returns the production (positive) and consumption (negative) of one run of the row, like the flow calculation of
    /// <see cref="ProductionTable"/>: products, ingredients and fuel.
    /// </summary>
    private static IEnumerable<(IObjectWithQuality<Goods> goods, double amount)> PerRecipeFlow(RecipeRow row) {
        foreach (var product in row.ProductsAt(1)) {
            if (product.Goods != null) {
                yield return (product.Goods, product.Amount);
            }
        }

        foreach (var ingredient in row.IngredientsAt(1)) {
            if (ingredient.Goods != null) {
                yield return (ingredient.Goods, -ingredient.Amount);
            }
        }

        if (row.fuel != null && !float.IsNaN(row.parameters.fuelUsagePerSecondPerBuilding)) {
            yield return (row.fuel, -row.parameters.fuelUsagePerSecondPerRecipe);
        }
    }
}
