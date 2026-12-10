using System;
using System.Linq;
using Google.OrTools.LinearSolver;

namespace Yafc.Model;

/// <summary>
/// The result of <see cref="StateEvaluator.Evaluate"/>.
/// </summary>
/// <param name="status">The classification of the state.</param>
/// <param name="recipesPerSecond">For <see cref="StateClass.Balanced"/>: the solution that sizes the state.</param>
/// <param name="phase1">The phase-1 solution, if the evaluation needed it; for <see cref="StateClass.Unbalanced"/> it names the unbalanced links.</param>
internal sealed record StateResult(StateClass status, double[]? recipesPerSecond, StateSolution? phase1);

/// <summary>
/// Evaluates chest states for Stage B: classifies each state and returns the solution that sizes it.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>The normal linear program (minimum cost, the relaxed tolerance of the normal solve), without the presolve once GLOP failed with it or
/// gave a solution that is not balanced. If the imbalance of its solution, computed directly, is within the threshold of the model, the state is
/// balanced and that solution sizes it.</item>
/// <item>Otherwise the phase-1 LP gives the smallest imbalance Φ. Above the threshold, the state is unbalanced; it is not sized.</item>
/// <item>Otherwise the normal LP failed only numerically. If it gave a solution, only less exact than the threshold, that solution sizes the
/// state: it is the cheapest one, which the normal solve of the scenario shows too. Without a solution, the state is sized by the cheapest
/// solution whose imbalance is at most Φ, or, if that LP fails too, by the phase-1 solution.</item>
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
        phase1 = new Phase1Lp(model, RangeCopy.Real);
    }

    /// <summary>The number of solves of the normal linear program, which measures the work of the search.</summary>
    public int solveCount => cost.solveCount;

    /// <summary>
    /// Classifies the state with the given chest amounts and returns the solution that sizes it.
    /// </summary>
    public StateResult Evaluate(double[] chestAmounts) {
        double[]? normal = SolveNormal(chestAmounts, out bool balanced);

        if (balanced) {
            statistics.normal++;

            return new StateResult(StateClass.Balanced, normal, null);
        }

        StateSolution phase1Solution = phase1.Evaluate(chestAmounts);

        if (phase1Solution.status != StateClass.Balanced) {
            statistics.unbalanced += phase1Solution.status == StateClass.Unbalanced ? 1 : 0;
            statistics.unknown += phase1Solution.status == StateClass.Unknown ? 1 : 0;

            return new StateResult(phase1Solution.status, null, phase1Solution);
        }

        if (normal != null) {
            // The imbalance of the cheapest solution is only the noise of the solver; sizing by another solution would make the worst cases
            // differ from the normal solve of their scenarios.
            statistics.inexact++;

            return new StateResult(StateClass.Balanced, normal, phase1Solution);
        }

        // The state is balanced, but the normal LP failed: size it with the cheapest solution with the smallest imbalance, with a margin for the
        // solver.
        double budget = (Math.Max(phase1Solution.imbalance, 0) * (1 + 1e-6)) + (model.threshold * 1e-9);
        limited ??= new LimitedLp(model, LimitedObjective.RecipeCost, relaxedTolerance: true);

        if (limited.Solve(chestAmounts, budget) is double[] sized && model.Imbalance(sized, chestAmounts, RangeCopy.Real) <= model.threshold) {
            statistics.limited++;

            return new StateResult(StateClass.Balanced, sized, phase1Solution);
        }

        // The phase-1 solution is balanced within the threshold (that is how it was classified), but it is not the cheapest one.
        statistics.phase1Fallback++;

        return new StateResult(StateClass.Balanced, phase1Solution.recipesPerSecond, phase1Solution);
    }

    /// <summary>
    /// Returns the solution of the normal LP, or <see langword="null"/> if the solver did not find one. With the presolve, GLOP can return a
    /// solution that is less exact than the threshold, or none, for a balanced state; then the state is solved again without the presolve, and so
    /// are the next states.
    /// </summary>
    /// <param name="balanced">Receives <see langword="true"/> if the imbalance of the solution is within the threshold.</param>
    private double[]? SolveNormal(double[] chestAmounts, out bool balanced) {
        double[]? solution = cost.Solve(chestAmounts);

        if (!IsBalanced(solution) && cost.presolve) {
            cost.DisablePresolve();
            solution = cost.Solve(chestAmounts);
        }

        balanced = IsBalanced(solution);

        return solution;

        bool IsBalanced(double[]? s) => s != null && model.Imbalance(s, chestAmounts, RangeCopy.Real) <= model.threshold;
    }

    /// <summary>
    /// How many evaluations ended in each step, for the log and the tests; <c>inexact</c> counts the balanced states that the normal LP solved only
    /// less exactly than the threshold.
    /// </summary>
    public (int normal, int inexact, int limited, int phase1Fallback, int unbalanced, int unknown) statistics;

    public void Dispose() {
        cost.Dispose();
        phase1.Dispose();
        limited?.Dispose();
    }
}

/// <summary>
/// The normal linear program of a sheet (minimum cost, the relaxed tolerance of the normal solve), built exactly like
/// <see cref="SolverModel.Solve"/> builds it, for the states of the chests.
/// </summary>
internal sealed class CostLp : IDisposable {
    private readonly RangeModel model;
    private readonly Solver solver;
    private readonly Variable[] vars;
    private readonly Constraint[] constraints;

    public CostLp(RangeModel model) {
        this.model = model;
        // The parameters of the normal solve (DataUtils.CreateSolver), with the iteration limit of the analysis.
        solver = Phase1Lp.CreateGlop(dualSimplex: false, Phase1Lp.IterationLimit(model), relaxedTolerance: true);
        Objective objective = solver.Objective();
        objective.SetMinimization();
        vars = new Variable[model.columnCount];

        for (int column = 0; column < vars.Length; column++) {
            vars[column] = solver.MakeNumVar(0f, double.PositiveInfinity, model.columnNames[column]);
        }

        constraints = new Constraint[model.rowCount];
        double[] nominal = model.ChestAmounts([.. model.chests.Select(_ => true)]);

        for (int row = 0; row < constraints.Length; row++) {
            var (min, max) = model.RowBounds(row, nominal, RangeCopy.Real, -1);
            constraints[row] = solver.MakeConstraint(min, max, model.rowNames[row]);
        }

        foreach (var (row, column, amount) in model.solverCoefficients) {
            constraints[row].SetCoefficient(vars[column], amount);
        }

        for (int column = 0; column < vars.Length; column++) {
            objective.SetCoefficient(vars[column], model.columnCosts[column]);
        }
    }

    public int solveCount { get; private set; }

    /// <summary><see langword="true"/> while the solver uses the presolve.</summary>
    public bool presolve { get; private set; } = true;

    /// <summary>
    /// Solves the next states without the presolve. They would fail with it again on most sheets where it failed once, and the warm start is fast
    /// without it (on a sample sheet, 27 s instead of 242 s with the presolve tried for each state).
    /// </summary>
    public void DisablePresolve() {
        presolve = false;
        _ = solver.SetSolverSpecificParametersAsString(
            Phase1Lp.GlopParameters(dualSimplex: false, Phase1Lp.IterationLimit(model), relaxedTolerance: true, presolve: false));
    }

    /// <summary>
    /// Solves the state with the given chest amounts. Returns the solution, or <see langword="null"/> if the solver did not find one.
    /// </summary>
    public double[]? Solve(double[] chestAmounts) {
        foreach (var chest in model.chests) {
            var (min, max) = model.RowBounds(chest.row, chestAmounts, RangeCopy.Real, -1);
            constraints[chest.row].SetBounds(min, max);
        }

        solveCount++;
        Solver.ResultStatus status = solver.Solve();

        if (status == Solver.ResultStatus.ABNORMAL && presolve) {
            // GLOP's presolve can fail on a model that GLOP solves without it: the dual values that its postsolve computes can violate the
            // tolerance.
            DisablePresolve();
            status = solver.Solve();
        }

        if (status is not (Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE)) {
            return null;
        }

        double[] recipesPerSecond = new double[vars.Length];

        for (int column = 0; column < vars.Length; column++) {
            // The solution may be negative by the solver's tolerance; the direct check of the imbalance needs an exact solution.
            recipesPerSecond[column] = Math.Max(vars[column].SolutionValue(), 0);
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
    /// <summary>The cost of the unbalanced goods: the cheapest description of an unbalanced state. Imbalances of the chests cost more than all
    /// others.</summary>
    ImbalanceCost,
}

/// <summary>
/// A linear program in which the rows of the sheet may be unbalanced, with a limit on the total imbalance:
/// minimise the objective such that each row ℓ of A r + s⁺ - s⁻ is within its bounds, Σ_ℓ (s⁺_ℓ + s⁻_ℓ) ≤ budget and r ≥ 0.
/// It uses the dual simplex (3 ms instead of 54 ms with the primal one); a failed solve is retried once in a fresh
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
            vars[column] = solver.MakeNumVar(0, double.PositiveInfinity, model.columnNames[column]);

            if (objective == LimitedObjective.RecipeCost) {
                target.SetCoefficient(vars[column], model.columnCosts[column]);
            }
        }

        constraints = new Constraint?[model.rowCount];
        budget = solver.MakeConstraint(0, 0, "imbalance");
        // "A requesting chest does not get its amount" describes every unbalanced state, so it is only named if no other link can carry the imbalance.
        double chestCost = 1000 * (1 + model.rowCosts.DefaultIfEmpty().Max());

        for (int row = 0; row < constraints.Length; row++) {
            if (model.rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            var (min, max) = model.RowBounds(row, new double[model.chests.Length], RangeCopy.Real, -1);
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
    /// <see cref="RangeModel.solverFactor"/>, like the phase-1 LP. Returns the solution, or <see langword="null"/> if
    /// the solver did not find the optimum, also after the retry.
    /// </summary>
    public double[]? Solve(double[] chestAmounts, double maximumImbalance) {
        if (SolveOnce(chestAmounts, maximumImbalance) is double[] solution) {
            return solution;
        }

        using LimitedLp retry = new(model, objectiveKind, relaxedTolerance, !dualSimplex);

        return retry.SolveOnce(chestAmounts, maximumImbalance);
    }

    private double[]? SolveOnce(double[] chestAmounts, double maximumImbalance) {
        foreach (var chest in model.chests) {
            var (min, max) = model.RowBounds(chest.row, chestAmounts, RangeCopy.Real, -1);
            constraints[chest.row]!.SetBounds(min * model.solverFactor, max * model.solverFactor); // null-forgiving: chest rows are never free.
        }

        budget.SetBounds(0, maximumImbalance * model.solverFactor);

        if (solver.Solve() != Solver.ResultStatus.OPTIMAL) {
            return null;
        }

        double[] recipesPerSecond = new double[vars.Length];

        for (int column = 0; column < vars.Length; column++) {
            // The solution may be negative by the solver's tolerance; the direct check of the imbalance needs an exact solution.
            recipesPerSecond[column] = Math.Max(vars[column].SolutionValue() / model.solverFactor, 0);
        }

        return recipesPerSecond;
    }

    public void Dispose() => solver.Dispose();
}
