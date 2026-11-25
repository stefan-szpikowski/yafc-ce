using System;
using System.Collections.Generic;
using System.Globalization;
using Google.OrTools.LinearSolver;

namespace Yafc.Model;

/// <summary>
/// The classification of a chest state by the range analysis.
/// </summary>
internal enum StateClass {
    /// <summary>An explicit solution balances the state, up to the threshold of the model (the rounding errors).</summary>
    Balanced,
    /// <summary>The smallest imbalance of the state is above the threshold of the model.</summary>
    Deadlock,
    /// <summary>The solver did not find the optimum, even after a retry. This is never read as "balanced" nor as "deadlock".</summary>
    Unknown,
}

/// <summary>
/// The result of the phase-1 linear program for one state.
/// </summary>
/// <param name="status">The classification of the state.</param>
/// <param name="imbalance">The smallest imbalance Φ found by the solver (its objective value), or NaN if it did not find the optimum.</param>
/// <param name="residual">The imbalance of <paramref name="recipesPerSecond"/>, computed directly; at least Φ.</param>
/// <param name="recipesPerSecond">The solution, within the bounds of the columns, or <see langword="null"/>.</param>
/// <param name="chestAmounts">The chest amounts of the state.</param>
/// <param name="chestLimits">The largest amounts of the chests in the state, or <see langword="null"/> for exact amounts.</param>
internal sealed record StateSolution(StateClass status, double imbalance, double residual, double[]? recipesPerSecond, double[] chestAmounts,
    double[]? chestLimits = null);

/// <summary>
/// The phase-1 linear program: Φ = min Σ_ℓ (s⁺_ℓ + s⁻_ℓ) such that each row ℓ of A r + s⁺ - s⁻ is within its bounds and
/// r ≥ 0, with the columns' limits. Φ is the smallest imbalance of a state; the state deadlocks if Φ is above the threshold of the model.
/// </summary>
/// <remarks>
/// One instance is reused for many states (warm start): a state only changes the bounds of the chest rows. It can describe the real model or its
/// homogeneous copy, in which the rows that are not chests have the amount 0 and the columns with a limit are removed.
/// The LP is solved in the scale of <see cref="RangeModel.solverFactor"/>, and its results are scaled back. The default (strict) tolerances of
/// GLOP are used, not the relaxed ones of the normal solve.
/// </remarks>
internal sealed class Phase1Lp : IDisposable {
    private readonly RangeModel model;
    private readonly bool homogeneousCopy;
    private readonly bool dualSimplex;
    private readonly Solver solver;
    private readonly Variable[] vars;
    private readonly Constraint?[] constraints;

    /// <summary>
    /// For tests, on the current thread: the states whose chest amounts this returns <see langword="true"/> for are not solved, as if the solver
    /// failed, so they are <see cref="StateClass.Unknown"/>.
    /// </summary>
    [ThreadStatic] internal static Func<double[], bool>? simulatedFailure;

    /// <param name="homogeneousCopy">Describe the homogeneous copy of the model instead of the model.</param>
    /// <param name="dualSimplex">Use the dual simplex (the primal simplex returned ABNORMAL for some states in the benchmark). The retry
    /// of a failed solve uses the other simplex.</param>
    public Phase1Lp(RangeModel model, bool homogeneousCopy, bool dualSimplex = true) {
        this.model = model;
        this.homogeneousCopy = homogeneousCopy;
        this.dualSimplex = dualSimplex;
        solver = CreateGlop(dualSimplex, IterationLimit(model));
        Objective objective = solver.Objective();
        objective.SetMinimization();
        vars = new Variable[model.columnCount];

        for (int column = 0; column < vars.Length; column++) {
            vars[column] = solver.MakeNumVar(0, model.ColumnUpperBound(column, homogeneousCopy) * model.solverFactor, model.columnNames[column]);
        }

        constraints = new Constraint?[model.rowCount];
        double[] zeroChests = new double[model.chests.Length];

        for (int row = 0; row < constraints.Length; row++) {
            if (model.rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            Constraint constraint = solver.MakeConstraint(double.NegativeInfinity, double.PositiveInfinity, model.rowNames[row]);
            Variable positive = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + row);
            Variable negative = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + row);
            constraint.SetCoefficient(positive, 1);
            constraint.SetCoefficient(negative, -1);
            objective.SetCoefficient(positive, 1);
            objective.SetCoefficient(negative, 1);
            constraints[row] = constraint;
            SetRowBounds(row, zeroChests, null);
        }

        for (int column = 0; column < vars.Length; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                constraints[row]!.SetCoefficient(vars[column], amount); // null-forgiving: entries are never on free rows.
            }
        }
    }

    /// <summary>
    /// Creates a GLOP solver with its default (strict) tolerances, or with the relaxed tolerance of the normal solve
    /// (<see cref="DataUtils.CreateSolver"/>), which stops after <paramref name="iterationLimit"/> simplex iterations (<see cref="IterationLimit"/>).
    /// </summary>
    internal static Solver CreateGlop(bool dualSimplex, long iterationLimit, bool relaxedTolerance = false) {
        Solver solver = Solver.CreateSolver("GLOP_LINEAR_PROGRAMMING");
        string parameters = (relaxedTolerance ? "solution_feasibility_tolerance:1e-1 " : "") + (dualSimplex ? "use_dual_simplex:true " : "")
            + "max_number_of_iterations:" + iterationLimit.ToString(CultureInfo.InvariantCulture);
        _ = solver.SetSolverSpecificParametersAsString(parameters);

        return solver;
    }

    /// <summary>
    /// Returns the largest number of simplex iterations of one linear program of the range analysis of <paramref name="model"/>: ten times
    /// 3 × rows + columns (about the number of rows and columns of its largest linear programs, such as the phase-1 LP), and at least 10 000.
    /// On the sample sheets the linear programs needed at most about 1 iteration per row and column, also without a warm start, so the limit grows
    /// with the sheet and only stops a solver that stalls: GLOP once ran for minutes on one phase-1 LP. A stopped solve is handled like a failed
    /// one: it is retried with the other simplex or replaced by the next linear program of the evaluator, or the state is unknown.
    /// </summary>
    internal static long IterationLimit(RangeModel model) => Math.Max(10_000, 10L * ((3L * model.rowCount) + model.columnCount));

    private void SetRowBounds(int row, double[] chestAmounts, double[]? chestLimits) {
        var (min, max) = model.RowBounds(row, chestAmounts, chestLimits, homogeneousCopy);
        double factor = model.solverFactor;
        constraints[row]!.SetBounds(min * factor, max * factor); // null-forgiving: only called for rows that are not free.
    }

    /// <summary>
    /// Solves the state with the given chest amounts and classifies it. A result that is not optimal, or whose solution contradicts its
    /// objective value, is retried once in a fresh instance with the other simplex; if that fails too, the state is
    /// <see cref="StateClass.Unknown"/>.
    /// </summary>
    /// <param name="chestLimits">The largest amounts of the chests (<see cref="RangeModel.ChestLimits"/>), or <see langword="null"/> for exact
    /// amounts.</param>
    public StateSolution Evaluate(double[] chestAmounts, double[]? chestLimits = null) {
        StateSolution solution = SolveOnce(chestAmounts, chestLimits);

        if (solution.status != StateClass.Unknown) {
            return solution;
        }

        using Phase1Lp retry = new(model, homogeneousCopy, !dualSimplex);

        return retry.SolveOnce(chestAmounts, chestLimits);
    }

    private StateSolution SolveOnce(double[] chestAmounts, double[]? chestLimits) {
        foreach (var chest in model.chests) {
            SetRowBounds(chest.row, chestAmounts, chestLimits);
        }

        Solver.ResultStatus status = simulatedFailure?.Invoke(chestAmounts) == true ? Solver.ResultStatus.ABNORMAL : solver.Solve();

        if (status != Solver.ResultStatus.OPTIMAL) {
            return new StateSolution(StateClass.Unknown, double.NaN, double.NaN, null, chestAmounts, chestLimits);
        }

        double imbalance = solver.Objective().Value() / model.solverFactor;
        double[] recipesPerSecond = new double[vars.Length];

        for (int column = 0; column < vars.Length; column++) {
            // The solution may be outside the bounds by the solver's tolerance; the direct check of the imbalance needs an exact solution.
            recipesPerSecond[column] = Math.Clamp(vars[column].SolutionValue() / model.solverFactor, 0, model.ColumnUpperBound(column, homogeneousCopy));
        }

        double residual = model.Imbalance(recipesPerSecond, chestAmounts, chestLimits, homogeneousCopy);
        StateClass state = residual <= model.threshold ? StateClass.Balanced : imbalance > model.threshold ? StateClass.Deadlock : StateClass.Unknown;

        return new StateSolution(state, imbalance, residual, recipesPerSecond, chestAmounts, chestLimits);
    }

    /// <summary>
    /// Returns the rows that a solution leaves unbalanced, the largest first.
    /// </summary>
    public static List<RangeRowImbalance> Imbalances(RangeModel model, StateSolution solution, bool homogeneousCopy = false) {
        List<RangeRowImbalance> imbalances = [];

        if (solution.recipesPerSecond != null) {
            _ = model.Imbalance(solution.recipesPerSecond, solution.chestAmounts, solution.chestLimits, homogeneousCopy, imbalances);
        }

        imbalances.Sort((a, b) => Math.Abs(b.amount).CompareTo(Math.Abs(a.amount)));

        return imbalances;
    }

    public void Dispose() => solver.Dispose();
}
