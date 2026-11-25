using System;
using System.Collections.Generic;
using System.Linq;
using Yafc.Model;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// How a row (link) of the linear program constrains the production minus the consumption of its goods.
/// </summary>
internal enum RowKind {
    /// <summary>The row does not constrain the solution (the link has no producer or no consumer).</summary>
    Free,
    /// <summary><c>Match</c>: production minus consumption equals the bound.</summary>
    Equal,
    /// <summary><c>AllowOverProduction</c>: production minus consumption is at least the bound.</summary>
    AtLeast,
    /// <summary><c>AllowOverConsumption</c>: production minus consumption is at most the bound.</summary>
    AtMost,
}

/// <summary>
/// The kind of goods of a link, which selects its deadlock threshold.
/// </summary>
internal enum LinkType {
    Item,
    Fluid,
    /// <summary>Electricity and heat (in MW).</summary>
    Energy,
}

/// <summary>
/// A ranged desired product of the root table. Its state <c>z</c> selects the amount <c>min + z * (max - min)</c>.
/// </summary>
internal sealed record Chest(int row, string name, double min, double max, RowKind kind) {
    public double Amount(bool full) => full ? max : min;
}

/// <summary>
/// The data the range analysis needs about one page: the linear program of <see cref="SolverModel"/>, plus the chests, the recipe times and
/// the flows of all goods of each column (RFC §7.1). Everything is copied, so the analysis does not touch the Yafc model.
/// </summary>
internal sealed class BenchModel {
    public required string pageName { get; init; }
    public required string[] columnNames { get; init; }
    public required double[] columnCosts { get; init; }
    /// <summary>If not <see langword="null"/>, the column is fixed to this number of recipe runs per second (fixed buildings).</summary>
    public required double?[] fixedRecipesPerSecond { get; init; }
    /// <summary>Seconds per recipe run for one building: buildings = recipes per second * recipe time.</summary>
    public required double[] recipeTime { get; init; }
    public required string[] rowNames { get; init; }
    public required double[] rowMin { get; init; }
    public required double[] rowMax { get; init; }
    public required RowKind[] rowKinds { get; init; }
    public required LinkType[] rowTypes { get; init; }
    /// <summary>For each column, the summed non-zero coefficients (row, amount), in the same float arithmetic as <see cref="SolverModel.Solve"/>.</summary>
    public required (int row, double amount)[][] columnEntries { get; init; }
    public required Chest[] chests { get; init; }
    /// <summary>Desired products of the root table that are not chests, because their link does not constrain the solution.</summary>
    public required string[] excludedChests { get; init; }
    public required string[] goodsNames { get; init; }
    /// <summary>For each goods, whether it has a link anywhere on the page.</summary>
    public required bool[] linkedGoods { get; init; }
    /// <summary>For each column, the production (positive) and consumption (negative) of every goods by one recipe run, linked or not, fuel and electricity included.</summary>
    public required (int goods, double amount)[][] columnFlows { get; init; }
    /// <summary>The recipes per second that the normal Yafc solve found.</summary>
    public required double[] nominalRecipesPerSecond { get; init; }
    /// <summary>The goods of the root table's summary (<see cref="ProductionTable.flow"/>) that have no link on the page, with their net flow from the normal solve.</summary>
    public required (int goods, double amount)[] nominalUnlinkedFlow { get; init; }
    /// <summary>Links in nested tables with a non-zero amount. They stay constant in the analysis.</summary>
    public required int nestedLinksWithAmount { get; init; }

    public int columnCount => columnNames.Length;
    public int rowCount => rowNames.Length;
    public bool IsFixed(int column) => fixedRecipesPerSecond[column] != null;

    /// <summary>
    /// If <see langword="true"/>, the rows are weighted by 1 / (largest absolute coefficient of the row). Otherwise all weights are 1, so Φ is
    /// measured in the units of the links (per second), and the deadlock threshold can be given per hour.
    /// </summary>
    public bool scaleRows { get; init; }

    /// <summary>
    /// If not <see langword="null"/>, the weight of each row in Φ, instead of the weights selected by <see cref="scaleRows"/>.
    /// Used for the per-type thresholds: the weight 1 / θ of the row's <see cref="LinkType"/>, with the threshold 1.
    /// </summary>
    public double[]? rowWeights { get; init; }

    /// <summary>For a model made by <see cref="Restrict"/>, the index of each chest in the original model.</summary>
    public int[]? originalChests { get; init; }

    private double[]? rowScaleCache;

    /// <summary>
    /// The weight of each row in Φ (see <see cref="scaleRows"/> and <see cref="rowWeights"/>).
    /// </summary>
    public double[] rowScale => rowScaleCache ??= ComputeRowScale();

    private double[] ComputeRowScale() {
        if (rowWeights != null) {
            return rowWeights;
        }

        if (!scaleRows) {
            return Enumerable.Repeat(1d, rowCount).ToArray();
        }

        double[] largest = new double[rowCount];

        foreach (var entries in columnEntries) {
            foreach (var (row, amount) in entries) {
                largest[row] = Math.Max(largest[row], Math.Abs(amount));
            }
        }

        return [.. largest.Select(x => x > 0 ? 1 / x : 1)];
    }

    /// <summary>
    /// The bounds of a row when its amount is <paramref name="amount"/>.
    /// </summary>
    public static (double min, double max) Bounds(RowKind kind, double amount) => kind switch {
        RowKind.Equal => (amount, amount),
        RowKind.AtLeast => (amount, double.PositiveInfinity),
        RowKind.AtMost => (double.NegativeInfinity, amount),
        _ => (double.NegativeInfinity, double.PositiveInfinity),
    };

    /// <summary>
    /// The bounds of a chest row with the amount <paramref name="amount"/>; with <paramref name="upper"/>, an equality row becomes the range
    /// [amount, upper] (round 9).
    /// </summary>
    public static (double min, double max) ChestBounds(Chest chest, double amount, double? upper)
        => upper is double high && chest.kind == RowKind.Equal ? (amount, Math.Max(amount, high)) : Bounds(chest.kind, amount);

    /// <summary>
    /// The amounts of the chests in the state <paramref name="full"/>.
    /// </summary>
    public double[] Amounts(bool[] full) {
        double[] amounts = new double[chests.Length];

        for (int i = 0; i < chests.Length; i++) {
            amounts[i] = chests[i].Amount(full[i]);
        }

        return amounts;
    }

    /// <summary>
    /// A model with only the <paramref name="columns"/> and the rows in <paramref name="rows"/>. The other rows are removed, which is the same
    /// as making them free. Chests on removed rows are removed.
    /// </summary>
    public BenchModel Restrict(string name, IReadOnlyCollection<int> columns, ISet<int> rows, bool? scaleRows = null, double[]? rowWeights = null) {
        int[] rowList = [.. rows.Order()];
        Dictionary<int, int> rowIndex = rowList.Select((row, i) => (row, i)).ToDictionary(x => x.row, x => x.i);
        int[] columnList = [.. columns.Order()];
        int[] chestList = [.. Enumerable.Range(0, chests.Length).Where(i => rows.Contains(chests[i].row))];

        return new BenchModel {
            pageName = name,
            columnNames = [.. columnList.Select(c => columnNames[c])],
            columnCosts = [.. columnList.Select(c => columnCosts[c])],
            fixedRecipesPerSecond = [.. columnList.Select(c => fixedRecipesPerSecond[c])],
            recipeTime = [.. columnList.Select(c => recipeTime[c])],
            rowNames = [.. rowList.Select(r => rowNames[r])],
            rowMin = [.. rowList.Select(r => rowMin[r])],
            rowMax = [.. rowList.Select(r => rowMax[r])],
            rowKinds = [.. rowList.Select(r => rowKinds[r])],
            rowTypes = [.. rowList.Select(r => rowTypes[r])],
            columnEntries = [.. columnList.Select(c => columnEntries[c].Where(e => rowIndex.ContainsKey(e.row)).Select(e => (rowIndex[e.row], e.amount)).ToArray())],
            chests = [.. chestList.Select(i => chests[i] with { row = rowIndex[chests[i].row] })],
            excludedChests = [],
            goodsNames = goodsNames,
            linkedGoods = linkedGoods,
            columnFlows = [.. columnList.Select(c => columnFlows[c])],
            nominalRecipesPerSecond = [.. columnList.Select(c => nominalRecipesPerSecond[c])],
            nominalUnlinkedFlow = [],
            nestedLinksWithAmount = 0,
            scaleRows = scaleRows ?? this.scaleRows,
            rowWeights = rowWeights != null ? [.. rowList.Select(r => rowWeights[r])] : null,
            originalChests = [.. chestList.Select(i => originalChests?[i] ?? i)],
        };
    }

    /// <summary>
    /// Copies the data of the page. The page must have been solved, and <paramref name="model"/> must be built after that solve, so that the
    /// links and recipe parameters are up to date.
    /// </summary>
    public static BenchModel Create(ProjectPage page, ProductionTable table, SolverModel model, bool scaleRows) {
        int columns = model.recipes.Count;
        int rows = model.links.Count;

        RowKind[] kinds = new RowKind[rows];

        for (int i = 0; i < rows; i++) {
            kinds[i] = (double.IsInfinity(model.rowMin[i]), double.IsInfinity(model.rowMax[i])) switch {
                (true, true) => RowKind.Free,
                (false, true) => RowKind.AtLeast,
                (true, false) => RowKind.AtMost,
                _ => RowKind.Equal,
            };
        }

        // Sum the coefficients like SolverModel.Solve does (in float, in the same order).
        Dictionary<(int row, int column), float> sums = [];

        foreach (var (row, column, amount) in model.coefficients) {
            sums[(row, column)] = amount + sums.GetValueOrDefault((row, column));
        }

        var entries = new List<(int row, double amount)>[columns];

        for (int i = 0; i < columns; i++) {
            entries[i] = [];
        }

        foreach (var ((row, column), amount) in sums) {
            if (amount != 0) {
                entries[column].Add((row, amount));
            }
        }

        List<Chest> chests = [];
        List<string> excluded = [];

        foreach (var link in table.links) {
            if (link.amount <= 0) {
                continue;
            }

            int row = ((IProductionLink)link).solverIndex;
            string name = link.goods.QualityName();

            if (kinds[row] == RowKind.Free) {
                excluded.Add(name);
            }
            else {
                chests.Add(new Chest(row, name, 0, link.amount, kinds[row]));
            }
        }

        Dictionary<string, int> goodsIndex = [];
        List<string> goodsNames = [];

        int Goods(string name) {
            if (!goodsIndex.TryGetValue(name, out int index)) {
                index = goodsNames.Count;
                goodsIndex[name] = index;
                goodsNames.Add(name);
            }

            return index;
        }

        var flows = new (int goods, double amount)[columns][];
        double[] recipeTime = new double[columns];

        for (int i = 0; i < columns; i++) {
            ISolverRow recipe = model.recipes[i];
            Dictionary<int, double> flow = [];

            foreach (var product in recipe.ProductsForSolver) {
                if (product.Amount > 0) {
                    int goods = Goods(product.Goods.QualityName());
                    flow[goods] = flow.GetValueOrDefault(goods) + product.Amount;
                }
            }

            foreach (var ingredient in recipe.IngredientsForSolver) {
                int goods = Goods(ingredient.Goods.QualityName());
                flow[goods] = flow.GetValueOrDefault(goods) - ingredient.Amount;
            }

            if (recipe.fuel != null) {
                int goods = Goods(recipe.fuel.QualityName());
                flow[goods] = flow.GetValueOrDefault(goods) - recipe.parameters.fuelUsagePerSecondPerRecipe;
            }

            flows[i] = [.. flow.Where(x => x.Value != 0).Select(x => (x.Key, x.Value))];
            recipeTime[i] = recipe.parameters.recipeTime;
        }

        // Goods linked in a nested table can be unlinked in the root table, and then the summary does not show their full net flow.
        // Compare only goods that have no link anywhere on the page.
        HashSet<string> linkedGoods = [.. model.links.Select(l => l.goods.QualityName())];
        List<(int goods, double amount)> unlinkedFlow = [];

        foreach (var flow in table.flow) {
            if (flow.link == null && !linkedGoods.Contains(flow.goods.QualityName())) {
                unlinkedFlow.Add((Goods(flow.goods.QualityName()), flow.amount));
            }
        }

        int nestedLinks = table.GetAllRecipes()
            .Where(r => r.subgroup != null)
            .Sum(r => r.subgroup!.links.Count(l => l.amount != 0));

        return new BenchModel {
            pageName = page.name,
            columnNames = [.. model.columnNames],
            columnCosts = [.. model.columnCosts],
            fixedRecipesPerSecond = [.. model.fixedRecipesPerSecond],
            recipeTime = recipeTime,
            rowNames = [.. model.rowNames],
            rowMin = [.. model.rowMin],
            rowMax = [.. model.rowMax],
            rowKinds = kinds,
            rowTypes = [.. model.links.Select(l => l.goods.target switch {
                Fluid => LinkType.Fluid,
                Goods { isPower: true } => LinkType.Energy,
                _ => LinkType.Item,
            })],
            columnEntries = [.. entries.Select(e => e.ToArray())],
            chests = [.. chests],
            excludedChests = [.. excluded],
            goodsNames = [.. goodsNames],
            linkedGoods = [.. goodsNames.Select(linkedGoods.Contains)],
            columnFlows = flows,
            nominalRecipesPerSecond = [.. model.recipes.Select(r => r.RecipeRow?.recipesPerSecond ?? double.NaN)],
            nominalUnlinkedFlow = [.. unlinkedFlow],
            nestedLinksWithAmount = nestedLinks,
            scaleRows = scaleRows,
        };
    }
}
