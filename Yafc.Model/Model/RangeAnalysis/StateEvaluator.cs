using System;
using System.Linq;
using Google.OrTools.LinearSolver;

namespace Yafc.Model;

/// <summary>
/// The result of <see cref="StateEvaluator.Evaluate"/>.
/// </summary>
/// <param name="status">The classification of the state.</param>
/// <param name="recipesPerSecond">For <see cref="StateClass.Balanced"/>: the solution that sizes the state, within the bounds of the columns.</param>
/// <param name="phase1">The phase-1 solution, if the evaluation needed it; for <see cref="StateClass.Deadlock"/> it names the unbalanced links.</param>
internal sealed record StateResult(StateClass status, double[]? recipesPerSecond, StateSolution? phase1);

/// <summary>
/// Evaluates chest states for Stage B: classifies each state and returns the solution that sizes it.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>The normal linear program (minimum cost, the relaxed tolerance of the normal solve). If the imbalance of its solution, computed
/// directly, is within the threshold of the model, the state is balanced and that solution sizes it. A state in which some chests may take more
/// than their amounts is solved with the exact amounts first; only if that is not balanced, the normal LP and the next steps use the larger
/// amounts, so the cheapest plan does not put a surplus into a chest unless the factory needs it. The exception is a voluntary surplus
/// (<see cref="RangeModel.SurplusLimits"/>): the chests with a value take it from the first solve on, which minimises the cost less the value of
/// the surplus (<see cref="RangeModel.valuedColumnCosts"/>), and so do the next steps.</item>
/// <item>Otherwise the phase-1 LP gives the smallest imbalance Φ. Above the threshold, the state deadlocks; it is not sized.</item>
/// <item>Otherwise the normal LP failed only numerically (on the sample sheets this did not happen at their own scale). The state is sized by
/// the cheapest solution whose imbalance is at most Φ, or, if that LP fails too, by the phase-1 solution.</item>
/// </list>
/// Each LP is one instance that is reused for all states (warm start); a state only changes the bounds of the chest rows. The first state that
/// the normal LP solves is solved cold, exactly like the normal solve, so the nominal state gets the same solution as the sheet.
/// </remarks>
internal sealed class StateEvaluator : IDisposable {
    private readonly RangeModel model;
    private readonly CostLp cost;
    private readonly Phase1Lp phase1;
    private LimitedLp? limited;

    public StateEvaluator(RangeModel model) {
        this.model = model;
        cost = new CostLp(model);
        phase1 = new Phase1Lp(model, homogeneousCopy: false);
    }

    /// <summary>The phase-1 LP of the model, also for the minimisation of the deadlocks that the evaluator finds.</summary>
    public Phase1Lp phase1Lp => phase1;

    /// <summary>The number of solves of the normal linear program, which measures the work of the search.</summary>
    public int solveCount => cost.solveCount;

    /// <summary>
    /// Classifies the state with the given chest amounts and returns the solution that sizes it.
    /// </summary>
    /// <param name="chestLimits">The largest amounts of the chests (<see cref="RangeModel.ChestLimits"/>), or <see langword="null"/> for exact
    /// amounts.</param>
    /// <param name="surplusLimits">The largest amounts of the chests with a voluntary surplus (<see cref="RangeModel.SurplusLimits"/>), or
    /// <see langword="null"/> for none.</param>
    public StateResult Evaluate(double[] chestAmounts, double[]? chestLimits = null, double[]? surplusLimits = null) {
        bool valued = surplusLimits != null;

        if (cost.Solve(chestAmounts, surplusLimits, valued, surplusRows: false) is double[] normal
            && model.Imbalance(normal, chestAmounts, surplusLimits, false, surplusRows: false) <= model.threshold) {
            statistics.normal++;

            return new StateResult(StateClass.Balanced, normal, null);
        }

        if (chestLimits != null && cost.Solve(chestAmounts, chestLimits, valued) is double[] withSurplus
            && model.Imbalance(withSurplus, chestAmounts, chestLimits, false) <= model.threshold) {

            statistics.surplus++;

            return new StateResult(StateClass.Balanced, withSurplus, null);
        }

        StateSolution phase1Solution = phase1.Evaluate(chestAmounts, chestLimits);

        if (phase1Solution.status != StateClass.Balanced) {
            statistics.deadlocks += phase1Solution.status == StateClass.Deadlock ? 1 : 0;
            statistics.unknown += phase1Solution.status == StateClass.Unknown ? 1 : 0;

            return new StateResult(phase1Solution.status, null, phase1Solution);
        }

        // The state is balanced, but the normal LP failed: size it with the cheapest solution with the smallest imbalance, with a margin for the
        // solver.
        double budget = (Math.Max(phase1Solution.imbalance, 0) * (1 + 1e-6)) + (model.threshold * 1e-9);
        limited ??= new LimitedLp(model, LimitedObjective.RecipeCost, relaxedTolerance: true);

        if (limited.Solve(chestAmounts, budget, chestLimits, valued) is double[] sized
            && model.Imbalance(sized, chestAmounts, chestLimits, false) <= model.threshold) {
            statistics.limited++;

            return new StateResult(StateClass.Balanced, sized, phase1Solution);
        }

        // The phase-1 solution is balanced within the threshold (that is how it was classified), but it is not the cheapest one.
        statistics.phase1Fallback++;

        return new StateResult(StateClass.Balanced, phase1Solution.recipesPerSecond, phase1Solution);
    }

    /// <summary>
    /// How many evaluations ended in each step, for the log and the tests; <c>surplus</c> counts the states that the normal LP balanced only with
    /// a surplus into a chest.
    /// </summary>
    public (int normal, int surplus, int limited, int phase1Fallback, int deadlocks, int unknown) statistics;

    public void Dispose() {
        cost.Dispose();
        phase1.Dispose();
        limited?.Dispose();
    }
}

/// <summary>
/// The normal linear program of a sheet (minimum cost, the relaxed tolerance of the normal solve), built exactly like
/// <see cref="SolverModel.Solve"/> builds it, for the states of the chests. The columns with a limit may run between 0 and the limit.
/// </summary>
/// <remarks>
/// With <paramref name="allowOverflow"/>, the intermediate links (the rows that are not chests, with the kind <see cref="RangeRowKind.Equal"/>) may
/// overflow: their production may exceed their consumption at no cost, so an unavoidable surplus is discarded instead of forcing a disposal recipe.
/// It gives the plan of a chest "without what it needs only because the other chests are full" for the design values.
/// </remarks>
internal sealed class CostLp : IDisposable {
    private readonly RangeModel model;
    private readonly bool allowOverflow;
    private readonly Solver solver;
    private readonly Variable[] vars;
    private readonly Constraint[] constraints;

    public CostLp(RangeModel model, bool allowOverflow = false) {
        this.model = model;
        this.allowOverflow = allowOverflow;
        // The parameters of the normal solve (DataUtils.CreateSolver), with the iteration limit of the analysis.
        solver = Phase1Lp.CreateGlop(dualSimplex: false, Phase1Lp.IterationLimit(model), relaxedTolerance: true);
        Objective objective = solver.Objective();
        objective.SetMinimization();
        vars = new Variable[model.columnCount];

        for (int column = 0; column < vars.Length; column++) {
            Variable variable = solver.MakeNumVar(0f, double.PositiveInfinity, model.columnNames[column]);

            if (model.columnLimits[column] is double limit) {
                variable.SetBounds(0, limit);
            }

            vars[column] = variable;
        }

        constraints = new Constraint[model.rowCount];
        double[] nominal = model.ChestAmounts(ChestState.AllRequesting(model.chests.Length));

        for (int row = 0; row < constraints.Length; row++) {
            var (min, max) = RangeModel.Bounds(model.rowKinds[row], model.RowAmount(row, nominal, false));

            if (allowOverflow && model.rowKinds[row] == RangeRowKind.Equal && model.chestOfRow[row] < 0) {
                max = double.PositiveInfinity; // The surplus of an intermediate link overflows instead of forcing a disposal recipe.
            }

            constraints[row] = solver.MakeConstraint(min, max, model.rowNames[row]);
        }

        foreach (var (row, column, amount) in model.solverCoefficients) {
            constraints[row].SetCoefficient(vars[column], amount);
        }

        SetObjective(solver.Objective(), vars, model.columnCosts);
    }

    /// <summary>Sets the costs of the columns in the objective.</summary>
    internal static void SetObjective(Objective objective, Variable[] vars, double[] costs) {
        for (int column = 0; column < vars.Length; column++) {
            objective.SetCoefficient(vars[column], costs[column]);
        }
    }

    private bool valuedObjective;

    public int solveCount { get; private set; }

    /// <summary>
    /// Solves the state with the given chest amounts. Returns the solution, within the bounds of the columns, or <see langword="null"/> if the
    /// solver did not find one.
    /// </summary>
    /// <param name="chestLimits">The largest amounts of the chests, or <see langword="null"/> for exact amounts.</param>
    /// <param name="valued">Minimise <see cref="RangeModel.valuedColumnCosts"/> instead of the costs of the recipes.</param>
    /// <param name="surplusRows">See <see cref="RangeModel.RowBounds"/>.</param>
    public double[]? Solve(double[] chestAmounts, double[]? chestLimits = null, bool valued = false, bool surplusRows = true) {
        if (valued != valuedObjective) {
            valuedObjective = valued;
            SetObjective(solver.Objective(), vars, valued ? model.valuedColumnCosts : model.columnCosts);
        }

        foreach (int row in model.stateRows) {
            if (allowOverflow && model.chestOfRow[row] < 0) {
                continue; // The row overflows anyway (its upper bound is infinite).
            }

            var (min, max) = model.RowBounds(row, chestAmounts, chestLimits, false, surplusRows);
            constraints[row].SetBounds(min, max);
        }

        solveCount++;
        Solver.ResultStatus status = solver.Solve();

        if (status is not (Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE)) {
            return null;
        }

        double[] recipesPerSecond = new double[vars.Length];

        for (int column = 0; column < vars.Length; column++) {
            recipesPerSecond[column] = Math.Clamp(vars[column].SolutionValue(), 0, model.ColumnUpperBound(column, false));
        }

        return recipesPerSecond;
    }

    public void Dispose() => solver.Dispose();
}

/// <summary>
/// What <see cref="LimitedLp"/> minimises.
/// </summary>
internal enum LimitedObjective {
    /// <summary>The cost of the recipes, like the normal solve: the sizing of a state with a small imbalance.</summary>
    RecipeCost,
    /// <summary>The cost of the unbalanced goods: the cheapest description of a deadlock. Imbalances of the chests cost more than all
    /// others.</summary>
    ImbalanceCost,
}

/// <summary>
/// A linear program in which the rows of the sheet may be unbalanced, with a limit on the total imbalance:
/// minimise the objective such that each row ℓ of A r + s⁺ - s⁻ is within its bounds, Σ_ℓ (s⁺_ℓ + s⁻_ℓ) ≤ budget and r ≥ 0, with the
/// columns' limits. It uses the dual simplex (3 ms instead of 54 ms with the primal one); a failed solve is retried once in a fresh
/// instance with the primal simplex.
/// </summary>
internal sealed class LimitedLp : IDisposable {
    private readonly RangeModel model;
    private readonly LimitedObjective objectiveKind;
    private readonly bool relaxedTolerance;
    private readonly bool dualSimplex;
    private readonly Solver solver;
    private readonly Variable[] vars;
    private readonly Constraint?[] constraints;
    private readonly Constraint budget;

    /// <param name="relaxedTolerance">Use the relaxed tolerance of the normal solve, instead of the default (strict) tolerances of GLOP.</param>
    public LimitedLp(RangeModel model, LimitedObjective objective, bool relaxedTolerance, bool dualSimplex = true) {
        this.model = model;
        objectiveKind = objective;
        this.relaxedTolerance = relaxedTolerance;
        this.dualSimplex = dualSimplex;
        solver = Phase1Lp.CreateGlop(dualSimplex, Phase1Lp.IterationLimit(model), relaxedTolerance);
        Objective target = solver.Objective();
        target.SetMinimization();
        vars = new Variable[model.columnCount];

        for (int column = 0; column < vars.Length; column++) {
            vars[column] = solver.MakeNumVar(0, model.ColumnUpperBound(column, false) * model.solverFactor, model.columnNames[column]);

            if (objective == LimitedObjective.RecipeCost) {
                target.SetCoefficient(vars[column], model.columnCosts[column]);
            }
        }

        constraints = new Constraint?[model.rowCount];
        budget = solver.MakeConstraint(0, 0, "imbalance");
        // "A requesting chest does not get its amount" describes every deadlock, so it is only named if no other link can carry the imbalance.
        double chestCost = 1000 * (1 + model.rowCosts.DefaultIfEmpty().Max());

        for (int row = 0; row < constraints.Length; row++) {
            if (model.rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            var (min, max) = RangeModel.Bounds(model.rowKinds[row], model.RowAmount(row, new double[model.chests.Length], false));
            Constraint constraint = solver.MakeConstraint(min * model.solverFactor, max * model.solverFactor, model.rowNames[row]);
            Variable positive = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + row);
            Variable negative = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + row);
            constraint.SetCoefficient(positive, 1);
            constraint.SetCoefficient(negative, -1);
            budget.SetCoefficient(positive, 1);
            budget.SetCoefficient(negative, 1);

            if (objective == LimitedObjective.ImbalanceCost) {
                double cost = model.chestOfRow[row] >= 0 ? chestCost : model.rowCosts[row];
                target.SetCoefficient(positive, cost);
                target.SetCoefficient(negative, cost);
            }

            constraints[row] = constraint;
        }

        for (int column = 0; column < vars.Length; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                constraints[row]!.SetCoefficient(vars[column], amount); // null-forgiving: entries are never on free rows.
            }
        }
    }

    /// <summary>
    /// Solves the state with the given chest amounts and the limit on the imbalance. The LP is solved in the scale of
    /// <see cref="RangeModel.solverFactor"/>, like the phase-1 LP. Returns the solution, within the bounds of the
    /// columns, or <see langword="null"/> if the solver did not find the optimum, also after the retry.
    /// </summary>
    /// <param name="chestLimits">The largest amounts of the chests, or <see langword="null"/> for exact amounts.</param>
    /// <param name="valued">With <see cref="LimitedObjective.RecipeCost"/>: minimise <see cref="RangeModel.valuedColumnCosts"/> instead.</param>
    public double[]? Solve(double[] chestAmounts, double maximumImbalance, double[]? chestLimits = null, bool valued = false) {
        if (SolveOnce(chestAmounts, maximumImbalance, chestLimits, valued) is double[] solution) {
            return solution;
        }

        using LimitedLp retry = new(model, objectiveKind, relaxedTolerance, !dualSimplex);

        return retry.SolveOnce(chestAmounts, maximumImbalance, chestLimits, valued);
    }

    private bool valuedObjective;

    private double[]? SolveOnce(double[] chestAmounts, double maximumImbalance, double[]? chestLimits, bool valued) {
        if (objectiveKind == LimitedObjective.RecipeCost && valued != valuedObjective) {
            valuedObjective = valued;
            CostLp.SetObjective(solver.Objective(), vars, valued ? model.valuedColumnCosts : model.columnCosts);
        }

        foreach (int row in model.stateRows) {
            var (min, max) = model.RowBounds(row, chestAmounts, chestLimits, false);
            constraints[row]!.SetBounds(min * model.solverFactor, max * model.solverFactor); // null-forgiving: the rows of the chests and the surplus rows are never free.
        }

        budget.SetBounds(0, maximumImbalance * model.solverFactor);

        if (solver.Solve() != Solver.ResultStatus.OPTIMAL) {
            return null;
        }

        double[] recipesPerSecond = new double[vars.Length];

        for (int column = 0; column < vars.Length; column++) {
            recipesPerSecond[column] = Math.Clamp(vars[column].SolutionValue() / model.solverFactor, 0, model.ColumnUpperBound(column, false));
        }

        return recipesPerSecond;
    }

    public void Dispose() => solver.Dispose();
}
