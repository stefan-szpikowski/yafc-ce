using System;
using System.Collections.Generic;
using System.Linq;
using Google.OrTools.LinearSolver;

namespace Yafc.Model;

/// <summary>What a good of a deadlock explanation lacks.</summary>
public enum ExplainedGoodKind {
    /// <summary>More of the good has nowhere to go: one more unit of room for it would make the imbalance of the root smaller.</summary>
    NoOutlet,
    /// <summary>The good is needed and cannot be had: one more unit of it would make the imbalance of the root smaller.</summary>
    NoSource,
}

/// <summary>The question that a section of an explained good answers.</summary>
public enum ExplanationQuestion {
    /// <summary>Why the recipes that use a good without an outlet cannot use more of it.</summary>
    NotUsedMore,
    /// <summary>Why the recipes that make a good without an outlet cannot make less of it.</summary>
    NotMadeLess,
    /// <summary>Why the recipes that make a needed good cannot make more of it.</summary>
    NotMadeMore,
    /// <summary>Why the recipes that use a needed good cannot use less of it.</summary>
    NotUsedLess,
}

/// <summary>The state of a recipe in the plan of a deadlock explanation.</summary>
public enum ExplainedRecipeState {
    /// <summary>The recipe runs below its limit (if it has one).</summary>
    Runs,
    /// <summary>The recipe does not run.</summary>
    Idle,
    /// <summary>The recipe runs at its fixed building count.</summary>
    AtFixedLimit,
}

/// <summary>What would happen to another good of a recipe if the recipe ran more or less to help the good that it is listed under.</summary>
public enum ExplainedEffect {
    /// <summary>The recipe would make more of the good (running more).</summary>
    MakesMore,
    /// <summary>The recipe would need more of the good (running more).</summary>
    NeedsMore,
    /// <summary>The recipe would make less of the good (running less).</summary>
    MakesLess,
    /// <summary>The recipe would use less of the good (running less).</summary>
    UsesLess,
}

/// <summary>
/// Explains why a deadlocked scenario cannot be balanced, starting from one link (the root): why more of its goods cannot go anywhere, or why
/// more of them cannot be had. See <see cref="Create"/> for the method.
/// </summary>
public sealed class DeadlockExplanation {
    /// <summary>A price below this (per unit of the root) is numerical noise: the good does not take part in the explanation.</summary>
    internal const double PriceNoise = 1e-9;
    /// <summary>A recipe rate (recipes per second) at or below this does not run.</summary>
    private const double IdleRate = 1e-12;
    /// <summary>A reduced cost (in units of the root per recipe per second) within this is zero.</summary>
    private const double ReducedCostNoise = 1e-6;

    private readonly Dictionary<int, ExplainedGood> goods = [];

    private DeadlockExplanation(RangeModel model, ChestState state, int rootRow, double imbalance, double[] prices, double[] recipesPerSecond) {
        this.model = model;
        this.state = state;
        this.prices = prices;
        this.recipesPerSecond = recipesPerSecond;
        rootImbalance = imbalance;
        rowActivity = new double[model.rowCount];
        rowProduction = new double[model.rowCount];
        rowConsumption = new double[model.rowCount];

        for (int column = 0; column < model.columnCount; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                double flow = amount * recipesPerSecond[column];
                rowActivity[row] += flow;

                if (flow > 0) {
                    rowProduction[row] += flow;
                }
                else {
                    rowConsumption[row] -= flow;
                }
            }
        }

        root = Good(rootRow);
    }

    internal RangeModel model { get; }
    internal ChestState state { get; }

    /// <summary>
    /// The price of each row, in units of the root per unit of the row's goods: by how much one more unit of room for the goods (an outlet that
    /// takes one more per second) would make the imbalance of the root smaller. Positive: the goods have no outlet; negative: they are needed.
    /// </summary>
    internal double[] prices { get; }

    /// <summary>The cheapest plan with the smallest imbalance of the root, all other links balanced.</summary>
    internal double[] recipesPerSecond { get; }

    /// <summary>The production minus the consumption of each row in <see cref="recipesPerSecond"/>.</summary>
    internal double[] rowActivity { get; }

    internal double[] rowProduction { get; }
    internal double[] rowConsumption { get; }

    /// <summary>The good of the root link.</summary>
    public ExplainedGood root { get; }

    /// <summary>
    /// The smallest imbalance of the root per second, with all other links balanced: positive for a surplus that has no outlet, negative for a
    /// shortage.
    /// </summary>
    public double rootImbalance { get; }

    /// <summary>
    /// Explains the deadlock of <paramref name="state"/> from the link in <paramref name="rootRow"/>. Returns <see langword="null"/> if the root
    /// cannot carry the imbalance alone (the scenario cannot be balanced even with any imbalance of the root) or if the solver fails.
    /// </summary>
    /// <remarks>
    /// The first linear program balances every link exactly, except the root, and finds its smallest imbalance s. Its dual values give each good
    /// a price: by how much one more unit of room for the good would make s smaller. Then for every recipe, the sum of the prices of what it makes
    /// minus what it uses (its reduced cost) is never negative if it does not run, zero if it runs freely and never positive at its fixed limit.
    /// So each recipe that would help a good (by running more or less) would hurt through other goods at least as much: these are its blockers,
    /// and they are explained in the same way. This is the proof that the scenario has no solution (Farkas' lemma), read as a tree. The second
    /// linear program finds the cheapest plan with the imbalance s, for the amounts that the explanation shows.
    /// </remarks>
    internal static DeadlockExplanation? Create(RangeModel model, ChestState state, int rootRow) {
        if (rootRow < 0 || rootRow >= model.rowCount || model.rowKinds[rootRow] == RangeRowKind.Free) {
            return null;
        }

        double[] chestAmounts = model.ChestAmounts(state);
        double[]? chestLimits = model.ChestLimits(state);

        if (Solve(model, chestAmounts, chestLimits, rootRow, null) is not { prices: double[] prices } first) {
            return null;
        }

        double imbalance = first.imbalance;

        if (Solve(model, chestAmounts, chestLimits, rootRow, imbalance) is not { plan: double[] plan }) {
            return null;
        }

        // The price of the root is 1 for a surplus (room for it makes the surplus smaller) and -1 for a shortage.
        if (imbalance != 0 && Math.Sign(prices[rootRow]) != Math.Sign(imbalance)) {
            for (int row = 0; row < prices.Length; row++) {
                prices[row] = -prices[row];
            }
        }

        return new DeadlockExplanation(model, state, rootRow, imbalance, prices, plan);
    }

    /// <summary>
    /// Solves the linear program with every link balanced except the root. Without <paramref name="fixedImbalance"/>: minimises the imbalance of
    /// the root, and returns it with the prices of the rows. With it: minimises the cost with at most that imbalance, and returns the plan.
    /// A failed solve is retried once in a fresh instance with the dual simplex.
    /// </summary>
    private static (double imbalance, double[]? prices, double[]? plan)? Solve(RangeModel model, double[] chestAmounts, double[]? chestLimits,
        int rootRow, double? fixedImbalance) {

        foreach (bool dualSimplex in new[] { false, true }) {
            using Solver solver = Phase1Lp.CreateGlop(dualSimplex, Phase1Lp.IterationLimit(model));
            Variable[] vars = new Variable[model.columnCount];

            for (int column = 0; column < vars.Length; column++) {
                vars[column] = solver.MakeNumVar(0, model.ColumnUpperBound(column, false), model.columnNames[column]);
            }

            Constraint?[] constraints = new Constraint?[model.rowCount];

            for (int row = 0; row < constraints.Length; row++) {
                if (model.rowKinds[row] != RangeRowKind.Free) {
                    var (min, max) = model.RowBounds(row, chestAmounts, chestLimits, false);
                    constraints[row] = solver.MakeConstraint(min, max, model.rowNames[row]);
                }
            }

            for (int column = 0; column < vars.Length; column++) {
                foreach (var (row, amount) in model.columnEntries[column]) {
                    constraints[row]!.SetCoefficient(vars[column], amount); // null-forgiving: entries are never on free rows.
                }
            }

            Variable surplus = solver.MakeNumVar(0, double.PositiveInfinity, "surplus");
            Variable shortage = solver.MakeNumVar(0, double.PositiveInfinity, "shortage");
            constraints[rootRow]!.SetCoefficient(surplus, -1); // null-forgiving: the caller checked that the root is not free.
            constraints[rootRow]!.SetCoefficient(shortage, 1);
            Objective objective = solver.Objective();
            objective.SetMinimization();

            if (fixedImbalance is double imbalance) {
                Constraint limit = solver.MakeConstraint(0, (Math.Abs(imbalance) * (1 + 1e-7)) + 1e-12, "imbalance");
                limit.SetCoefficient(surplus, 1);
                limit.SetCoefficient(shortage, 1);
                CostLp.SetObjective(objective, vars, model.columnCosts);
            }
            else {
                objective.SetCoefficient(surplus, 1);
                objective.SetCoefficient(shortage, 1);
            }

            if (solver.Solve() != Solver.ResultStatus.OPTIMAL) {
                continue;
            }

            double result = surplus.SolutionValue() - shortage.SolutionValue();

            if (fixedImbalance == null) {
                // The dual value is the change of the objective per unit of the bound; room for a good is a lower required balance.
                double[] prices = [.. constraints.Select(c => c == null ? 0 : -c.DualValue())];

                return (result, prices, null);
            }

            double[] plan = new double[vars.Length];

            for (int column = 0; column < vars.Length; column++) {
                plan[column] = Math.Clamp(vars[column].SolutionValue(), 0, model.ColumnUpperBound(column, false));
            }

            return (result, null, plan);
        }

        return null;
    }

    /// <summary>Returns the explained good of a row (one object per row).</summary>
    internal ExplainedGood Good(int row) {
        if (!goods.TryGetValue(row, out ExplainedGood? good)) {
            good = new ExplainedGood(this, row);
            goods[row] = good;
        }

        return good;
    }

    /// <summary>
    /// Returns the change of the imbalance of the root per recipe per second of <paramref name="column"/> (its reduced cost): never negative for
    /// an idle recipe, zero for a recipe that runs freely, never positive at the fixed limit (within the solver's precision).
    /// </summary>
    internal double ReducedCost(int column) => model.columnEntries[column].Sum(x => prices[x.row] * x.amount);

    /// <summary>
    /// Returns the state of the recipe in <paramref name="column"/>. The plan has the imbalance of the root within a relative 1e-7, so it may
    /// leave a recipe slightly off its bound; the reduced cost decides then: every plan with the smallest imbalance leaves a recipe with a
    /// positive reduced cost idle, and runs a recipe with a negative one at its limit.
    /// </summary>
    internal ExplainedRecipeState RecipeState(int column) {
        double reducedCost = ReducedCost(column);
        double limit = model.ColumnUpperBound(column, false);

        if (reducedCost > ReducedCostNoise) {
            return ExplainedRecipeState.Idle;
        }

        if (reducedCost < -ReducedCostNoise && double.IsFinite(limit)) {
            return ExplainedRecipeState.AtFixedLimit;
        }

        double rate = recipesPerSecond[column];

        if (rate <= IdleRate) {
            return ExplainedRecipeState.Idle;
        }

        return rate >= limit * (1 - 1e-6) ? ExplainedRecipeState.AtFixedLimit : ExplainedRecipeState.Runs;
    }
}

/// <summary>A good (a link) in a deadlock explanation.</summary>
public sealed class ExplainedGood {
    private readonly DeadlockExplanation explanation;
    private ExplanationSection[]? sections;

    internal ExplainedGood(DeadlockExplanation explanation, int row) {
        this.explanation = explanation;
        this.row = row;
        RangeModel model = explanation.model;
        double price = explanation.prices[row];
        kind = price >= 0 ? ExplainedGoodKind.NoOutlet : ExplainedGoodKind.NoSource;
        value = Math.Abs(price);
        int chest = model.chestOfRow[row];

        if (chest >= 0) {
            chestFull = !explanation.state.IsRequesting(chest);
        }
    }

    internal int row { get; }

    /// <summary>The link of the good, or <see langword="null"/> in a model without links (tests).</summary>
    public IProductionLink? link => explanation.model.rowLinks[row];

    /// <summary>The name of the link's row in the linear program.</summary>
    public string name => explanation.model.rowNames[row];

    public ExplainedGoodKind kind { get; }

    /// <summary>By how much one more unit of room for the good (or one more unit of it, if it is needed) makes the imbalance of the root smaller.</summary>
    public double value { get; }

    /// <summary>How much the plan of the explanation makes per second.</summary>
    public double production => explanation.rowProduction[row];

    /// <summary>How much the plan of the explanation uses per second.</summary>
    public double consumption => explanation.rowConsumption[row];

    /// <summary>
    /// <see langword="true"/> if the good is the desired product of a full chest, <see langword="false"/> if of a requesting chest, and
    /// <see langword="null"/> if it is not a chest.
    /// </summary>
    public bool? chestFull { get; }

    /// <summary>The amount of the chest of the good in the scenario (its minimum when full), if it is a chest.</summary>
    public double? chestAmount => chestFull == null ? null : explanation.rowActivity[row];

    /// <summary>The two questions about the good, each with the recipes that could help it, the most important ones first.</summary>
    public IReadOnlyList<ExplanationSection> Sections() {
        if (sections == null) {
            ExplanationQuestion[] questions = kind == ExplainedGoodKind.NoOutlet
                ? [ExplanationQuestion.NotMadeLess, ExplanationQuestion.NotUsedMore]
                : [ExplanationQuestion.NotUsedLess, ExplanationQuestion.NotMadeMore];
            sections = [.. questions.Select(q => new ExplanationSection(q, Recipes(q)))];
        }

        return sections;
    }

    /// <summary>
    /// Returns the recipes that would help this good if they could run more (<see cref="ExplanationQuestion.NotUsedMore"/>,
    /// <see cref="ExplanationQuestion.NotMadeMore"/>) or less: the running recipes by the amount of the good that they move, then the idle ones.
    /// </summary>
    private List<ExplainedRecipe> Recipes(ExplanationQuestion question) {
        RangeModel model = explanation.model;
        int direction = question is ExplanationQuestion.NotUsedMore or ExplanationQuestion.NotMadeMore ? 1 : -1;
        double sign = kind == ExplainedGoodKind.NoOutlet ? 1 : -1;
        List<ExplainedRecipe> recipes = [];

        if (value <= DeadlockExplanation.PriceNoise) {
            return recipes;
        }

        for (int column = 0; column < model.columnCount; column++) {
            double amount = 0;

            foreach (var (entryRow, entryAmount) in model.columnEntries[column]) {
                if (entryRow == row) {
                    amount += entryAmount;
                }
            }

            // Moving the recipe in the direction helps if it changes the imbalance of the root through this good the right way.
            if (amount == 0 || direction * sign * amount >= 0) {
                continue;
            }

            ExplainedRecipeState state = explanation.RecipeState(column);

            if (direction < 0 && state == ExplainedRecipeState.Idle) {
                continue; // It cannot run less.
            }

            recipes.Add(new ExplainedRecipe(explanation, this, column, direction, amount, state));
        }

        recipes.Sort((a, b) => a.state == ExplainedRecipeState.Idle != (b.state == ExplainedRecipeState.Idle)
            ? (a.state == ExplainedRecipeState.Idle ? 1 : -1)
            : b.flow != a.flow ? b.flow.CompareTo(a.flow) : b.help.CompareTo(a.help));

        return recipes;
    }
}

/// <summary>One question about a good, with the recipes that could help it.</summary>
public sealed class ExplanationSection {
    /// <summary>The running recipes that are shown at first cover this share of the good's flow in the section.</summary>
    private const double ShownFlowShare = 0.9;
    /// <summary>At most this many running recipes are shown at first.</summary>
    private const int ShownRunning = 3;
    /// <summary>At most this many idle recipes are shown at first.</summary>
    private const int ShownIdle = 2;

    internal ExplanationSection(ExplanationQuestion question, IReadOnlyList<ExplainedRecipe> recipes) {
        this.question = question;
        this.recipes = recipes;
    }

    public ExplanationQuestion question { get; }

    /// <summary>All recipes of the section: the running ones by the amount of the good that they move, then the idle ones.</summary>
    public IReadOnlyList<ExplainedRecipe> recipes { get; }

    /// <summary>
    /// Returns the recipes to show at first, without the recipe <paramref name="via"/> through which the reader came to this good (the same recipe
    /// listed under another good): running
    /// recipes that cover 90% of the flow (at most 3), and at most 2 idle recipes.
    /// </summary>
    public List<ExplainedRecipe> MainRecipes(ExplainedRecipe? via = null) {
        List<ExplainedRecipe> candidates = [.. recipes.Where(r => via == null || r.column != via.column)];
        List<ExplainedRecipe> running = [.. candidates.Where(r => r.state != ExplainedRecipeState.Idle)];
        double total = running.Sum(r => r.flow), covered = 0;
        List<ExplainedRecipe> shown = [];

        foreach (var recipe in running) {
            if (shown.Count >= ShownRunning || (shown.Count > 0 && covered >= ShownFlowShare * total)) {
                break;
            }

            shown.Add(recipe);
            covered += recipe.flow;
        }

        shown.AddRange(candidates.Where(r => r.state == ExplainedRecipeState.Idle).Take(ShownIdle));

        return shown;
    }
}

/// <summary>A recipe that would help a good, with what blocks it.</summary>
public sealed class ExplainedRecipe {
    /// <summary>The blockers that are shown at first have at least this share of the recipe's harm.</summary>
    private const double ShownHarmShare = 0.3;
    /// <summary>At most this many blockers are shown at first.</summary>
    private const int ShownBlockers = 2;

    internal ExplainedRecipe(DeadlockExplanation explanation, ExplainedGood good, int column, int direction, double amount,
        ExplainedRecipeState state) {

        this.column = column;
        this.state = state;
        RangeModel model = explanation.model;
        row = model.columnRows?[column];
        name = model.columnNames[column];
        runsMore = direction > 0;
        amountOfGood = amount;
        flow = state == ExplainedRecipeState.Idle ? 0 : Math.Abs(amount * explanation.recipesPerSecond[column]);
        help = Math.Abs(explanation.prices[good.row] * amount);
        List<ExplainedBlocker> list = [];

        foreach (var (entryRow, entryAmount) in model.columnEntries[column]) {
            double harm = direction * explanation.prices[entryRow] * entryAmount;

            if (entryRow == good.row || harm <= DeadlockExplanation.PriceNoise * Math.Abs(entryAmount)) {
                continue;
            }

            ExplainedEffect effect = (entryAmount > 0, direction > 0) switch {
                (true, true) => ExplainedEffect.MakesMore,
                (false, true) => ExplainedEffect.NeedsMore,
                (true, false) => ExplainedEffect.MakesLess,
                _ => ExplainedEffect.UsesLess,
            };
            list.Add(new ExplainedBlocker(explanation.Good(entryRow), effect, Math.Abs(entryAmount), harm));
        }

        list.Sort((a, b) => b.harm.CompareTo(a.harm));
        blockers = list;
    }

    internal int column { get; }

    /// <summary>The recipe row, or <see langword="null"/> in a model without rows (tests).</summary>
    public ISolverRow? row { get; }

    /// <summary>The name of the recipe's column in the linear program.</summary>
    public string name { get; }

    public ExplainedRecipeState state { get; }

    /// <summary><see langword="true"/> if the recipe would help by running more, <see langword="false"/> if by running less.</summary>
    public bool runsMore { get; }

    /// <summary>How much of the good one recipe makes (positive) or uses (negative).</summary>
    public double amountOfGood { get; }

    /// <summary>How much of the good the recipe makes or uses per second in the plan.</summary>
    public double flow { get; }

    /// <summary>By how much one recipe more (or less) would make the imbalance of the root smaller through the good.</summary>
    public double help { get; }

    /// <summary>
    /// The other goods through which one recipe more (or less) would make the imbalance of the root larger, the largest harm first. Their harm
    /// is at least the <see cref="help"/>, unless the recipe is at its fixed limit (within the solver's precision).
    /// </summary>
    public IReadOnlyList<ExplainedBlocker> blockers { get; }

    /// <summary>Returns the blockers to show at first: those with at least 30% of the total harm, at most 2.</summary>
    public List<ExplainedBlocker> MainBlockers() {
        double total = blockers.Sum(b => b.harm);

        return [.. blockers.Where(b => b.harm >= ShownHarmShare * total).Take(ShownBlockers)];
    }
}

/// <summary>A good through which a recipe that would help another good would make the imbalance of the root larger.</summary>
/// <param name="good">The good.</param>
/// <param name="effect">What the recipe would do with the good.</param>
/// <param name="amount">How much of the good one recipe makes or uses.</param>
/// <param name="harm">By how much one recipe more (or less) would make the imbalance of the root larger through this good.</param>
public sealed record ExplainedBlocker(ExplainedGood good, ExplainedEffect effect, double amount, double harm);
