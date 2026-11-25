using System;
using System.Collections.Generic;
using System.Linq;
using Google.OrTools.LinearSolver;
using Yafc.Model;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// Creates the GLOP solvers of the benchmark, with optional extra parameters for experiments.
/// </summary>
internal static class Glop {
    /// <summary>Extra GLOP parameters in text format (for example "use_dual_simplex:true"), added to every solver created afterwards.</summary>
    public static string extraParameters { get; set; } = "";

    /// <param name="yafcParameters">Use the relaxed tolerance of <see cref="DataUtils.CreateSolver"/>, like the normal solve.</param>
    public static Solver Create(bool yafcParameters) {
        Solver solver = Solver.CreateSolver("GLOP_LINEAR_PROGRAMMING");
        string parameters = ((yafcParameters ? "solution_feasibility_tolerance:1e-1 " : "") + extraParameters).Trim();

        if (parameters != "" && !solver.SetSolverSpecificParametersAsString(parameters)) {
            throw new InvalidOperationException("GLOP did not accept the parameters " + parameters);
        }

        return solver;
    }
}

/// <summary>
/// One persistent GLOP instance of a page's linear program, in which only the chest rows change between solves (RFC §6.2, step 1).
/// With <c>withCosts</c> it is the normal Yafc problem (minimum cost). Without it, it only asks whether the state is feasible.
/// </summary>
internal sealed class StateLp : IDisposable {
    private readonly BenchModel model;
    private readonly Solver solver;
    private readonly Variable[] vars;
    private readonly Constraint[] constraints;

    public int solveCount { get; private set; }
    public TimeSpan solveTime { get; private set; }

    /// <param name="yafcParameters">Use the relaxed parameters of <see cref="DataUtils.CreateSolver"/>, like the normal solve. Otherwise use
    /// GLOP's default (strict) tolerances.</param>
    /// <param name="costs">Round 10: costs that replace <see cref="BenchModel.columnCosts"/> (with <paramref name="withCosts"/>).</param>
    public StateLp(BenchModel model, bool withCosts, bool yafcParameters, double[]? costs = null) {
        this.model = model;
        solver = Glop.Create(yafcParameters);
        vars = new Variable[model.columnCount];
        constraints = new Constraint[model.rowCount];
        var objective = solver.Objective();
        objective.SetMinimization();

        for (int i = 0; i < vars.Length; i++) {
            vars[i] = solver.MakeNumVar(0, double.PositiveInfinity, model.columnNames[i]);

            if (model.fixedRecipesPerSecond[i] is double fixedRps) {
                vars[i].SetBounds(fixedRps, fixedRps);
            }

            if (withCosts) {
                objective.SetCoefficient(vars[i], (costs ?? model.columnCosts)[i]);
            }
        }

        for (int i = 0; i < constraints.Length; i++) {
            constraints[i] = solver.MakeConstraint(model.rowMin[i], model.rowMax[i], model.rowNames[i]);
        }

        for (int column = 0; column < vars.Length; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                constraints[row].SetCoefficient(vars[column], amount);
            }
        }
    }

    /// <param name="upper">If not <see langword="null"/>, the largest amount of each chest row (round 9: a requesting chest takes up to Max).</param>
    public void SetChestAmounts(double[] amounts, double[]? upper = null) {
        for (int i = 0; i < amounts.Length; i++) {
            Chest chest = model.chests[i];
            var (min, max) = BenchModel.ChestBounds(chest, amounts[i], upper?[i]);
            constraints[chest.row].SetBounds(min, max);
        }
    }

    /// <summary>
    /// Solves for the current chest amounts. Returns the recipes per second, or <see langword="null"/> if there is no solution.
    /// </summary>
    public double[]? Solve(out Solver.ResultStatus status) {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        status = solver.Solve();
        solveTime += System.Diagnostics.Stopwatch.GetElapsedTime(start);
        solveCount++;

        if (status is not (Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE)) {
            return null;
        }

        double[] result = new double[vars.Length];

        for (int i = 0; i < vars.Length; i++) {
            result[i] = vars[i].SolutionValue();
        }

        return result;
    }

    public void Dispose() => solver.Dispose();
}

/// <summary>
/// The normal Yafc problem (minimum cost, Yafc's parameters) where the constrained rows may be unbalanced, in the units of the links.
/// Without a penalty, the total imbalance is limited by <see cref="Solve"/>: used to size the states whose smallest imbalance is above 0 but
/// below the deadlock threshold, after the phase-1 LP. With a penalty, each unit of imbalance costs <c>penalty</c>, so one solve gives both a
/// (nearly) smallest imbalance and the cheapest solution with it (<see cref="SolvePenalty"/>).
/// </summary>
internal sealed class SlackLp : IDisposable {
    private readonly BenchModel model;
    private readonly Solver solver;
    private readonly Variable[] vars;
    private readonly Constraint[] constraints;
    private readonly Constraint budget;

    public int solveCount { get; private set; }
    public TimeSpan solveTime { get; private set; }

    /// <param name="noChestShortage">A chest never gets less than its amount (it may get more, within the limit); the other links may be
    /// unbalanced either way.</param>
    /// <param name="yafcParameters">Use the relaxed tolerance of the normal solve (otherwise GLOP's strict defaults).</param>
    public SlackLp(BenchModel model, double? penalty = null, bool noChestShortage = false, bool yafcParameters = true) {
        HashSet<int> chestRows = noChestShortage ? [.. model.chests.Select(c => c.row)] : [];
        this.model = model;
        solver = Glop.Create(yafcParameters);
        var objective = solver.Objective();
        objective.SetMinimization();
        vars = new Variable[model.columnCount];

        for (int i = 0; i < vars.Length; i++) {
            vars[i] = solver.MakeNumVar(0, double.PositiveInfinity, model.columnNames[i]);

            if (model.fixedRecipesPerSecond[i] is double fixedRps) {
                vars[i].SetBounds(fixedRps, fixedRps);
            }

            objective.SetCoefficient(vars[i], model.columnCosts[i]);
        }

        constraints = new Constraint[model.rowCount];
        budget = solver.MakeConstraint(0, penalty == null ? 0 : double.PositiveInfinity, "imbalance");

        for (int i = 0; i < constraints.Length; i++) {
            constraints[i] = solver.MakeConstraint(model.rowMin[i], model.rowMax[i], model.rowNames[i]);

            if (model.rowKinds[i] != RowKind.Free) {
                // s+ covers a shortage of the row (its sum below the bounds); with noChestShortage a chest never gets less than its amount.
                Variable positive = solver.MakeNumVar(0, chestRows.Contains(i) ? 0 : double.PositiveInfinity, "s+" + i);
                Variable negative = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + i);
                constraints[i].SetCoefficient(positive, 1);
                constraints[i].SetCoefficient(negative, -1);
                // The rows are not scaled here; the budget weights the slacks like Φ.
                double weight = model.rowScale[i];
                budget.SetCoefficient(positive, weight);
                budget.SetCoefficient(negative, weight);

                if (penalty is double cost) {
                    objective.SetCoefficient(positive, cost * weight);
                    objective.SetCoefficient(negative, cost * weight);
                }
            }
        }

        for (int column = 0; column < vars.Length; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                constraints[row].SetCoefficient(vars[column], amount);
            }
        }
    }

    /// <summary>
    /// With a penalty: solves without a limit on the imbalance. Returns the recipes per second, or <see langword="null"/>.
    /// </summary>
    public double[]? SolvePenalty(out Solver.ResultStatus status) => Solve(double.PositiveInfinity, out status);

    /// <param name="upper">If not <see langword="null"/>, the largest amount of each chest row (round 9: a requesting chest takes up to Max).</param>
    public void SetChestAmounts(double[] amounts, double[]? upper = null) {
        for (int i = 0; i < amounts.Length; i++) {
            Chest chest = model.chests[i];
            var (min, max) = BenchModel.ChestBounds(chest, amounts[i], upper?[i]);
            constraints[chest.row].SetBounds(min, max);
        }
    }

    /// <summary>
    /// Solves with a total imbalance of at most <paramref name="maximumImbalance"/>. Returns the recipes per second, or <see langword="null"/>.
    /// </summary>
    public double[]? Solve(double maximumImbalance, out Solver.ResultStatus status) {
        budget.SetBounds(0, maximumImbalance);
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        status = solver.Solve();
        solveTime += System.Diagnostics.Stopwatch.GetElapsedTime(start);
        solveCount++;

        if (status is not (Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE)) {
            return null;
        }

        return [.. vars.Select(v => v.SolutionValue())];
    }

    public void Dispose() => solver.Dispose();
}

/// <summary>
/// The phase-1 problem of RFC §6.1: Φ(z) = min Σ (s⁺ + s⁻) over the weighted rows, where s⁺ and s⁻ are the violations of each constrained row.
/// Φ(z) &gt; 0 if and only if the state has no balanced factory. This is the brute-force reference for the deadlock MILP.
/// </summary>
internal sealed class Phase1Lp : IDisposable {
    private readonly BenchModel model;
    private readonly Solver solver;
    private readonly Constraint[] constraints;
    private readonly (Variable positive, Variable negative)?[] slacks;

    public int solveCount { get; private set; }
    public TimeSpan solveTime { get; private set; }

    public Phase1Lp(BenchModel model) {
        this.model = model;
        solver = Glop.Create(yafcParameters: false);
        var objective = solver.Objective();
        objective.SetMinimization();
        double[] scale = model.rowScale;
        Variable[] vars = new Variable[model.columnCount];

        for (int i = 0; i < vars.Length; i++) {
            vars[i] = solver.MakeNumVar(0, double.PositiveInfinity, model.columnNames[i]);

            if (model.fixedRecipesPerSecond[i] is double fixedRps) {
                vars[i].SetBounds(fixedRps, fixedRps);
            }
        }

        constraints = new Constraint[model.rowCount];
        slacks = new (Variable positive, Variable negative)?[model.rowCount];

        for (int i = 0; i < constraints.Length; i++) {
            constraints[i] = solver.MakeConstraint(model.rowMin[i] * scale[i], model.rowMax[i] * scale[i], model.rowNames[i]);

            if (model.rowKinds[i] != RowKind.Free) {
                Variable positive = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + i);
                Variable negative = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + i);
                constraints[i].SetCoefficient(positive, 1);
                constraints[i].SetCoefficient(negative, -1);
                objective.SetCoefficient(positive, 1);
                objective.SetCoefficient(negative, 1);
                slacks[i] = (positive, negative);
            }
        }

        for (int column = 0; column < vars.Length; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                constraints[row].SetCoefficient(vars[column], amount * scale[row]);
            }
        }
    }

    public void SetChestAmounts(double[] amounts, double[]? upper = null) {
        double[] scale = model.rowScale;

        for (int i = 0; i < amounts.Length; i++) {
            Chest chest = model.chests[i];
            var (min, max) = BenchModel.ChestBounds(chest, amounts[i], upper?[i]);
            constraints[chest.row].SetBounds(min * scale[chest.row], max * scale[chest.row]);
        }
    }

    /// <summary>
    /// Returns Φ for the current chest amounts, or NaN if GLOP did not find the optimum.
    /// </summary>
    public double Solve(out Solver.ResultStatus status) {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        status = solver.Solve();
        solveTime += System.Diagnostics.Stopwatch.GetElapsedTime(start);
        solveCount++;

        return status == Solver.ResultStatus.OPTIMAL ? solver.Objective().Value() : double.NaN;
    }

    /// <summary>
    /// After <see cref="Solve"/>: the rows that the best phase-1 solution violates, in the row's own units (per second). A positive value is
    /// production that nothing can consume (surplus); a negative value is consumption that nothing can supply (shortage).
    /// </summary>
    public List<(int row, double violation)> Violations() {
        List<(int row, double violation)> result = [];

        for (int i = 0; i < slacks.Length; i++) {
            if (slacks[i] is var (positive, negative)) {
                // Ar + s⁺ - s⁻ = b: s⁻ > 0 means Ar exceeds b (surplus), s⁺ > 0 means Ar is below b (shortage).
                double violation = (negative.SolutionValue() - positive.SolutionValue()) / model.rowScale[i];

                if (Math.Abs(violation) * model.rowScale[i] > 1e-9) {
                    result.Add((i, violation));
                }
            }
        }

        return result;
    }

    public void Dispose() => solver.Dispose();
}

/// <summary>
/// Round 10: the normal Yafc problem where each equality chest row may take a surplus t ≥ 0 up to its largest amount, and the other constrained
/// rows may be unbalanced (weighted slacks). Two budgets: the weighted imbalance and the total surplus. The objective is either the total
/// surplus or the cost, so two solves give the cheapest plan among those with the smallest surplus.
/// </summary>
internal sealed class SurplusLp : IDisposable {
    private readonly BenchModel model;
    private readonly Solver solver;
    private readonly Variable[] vars;
    private readonly Constraint[] constraints;
    private readonly Variable?[] surplus;
    private readonly Constraint imbalanceBudget;
    private readonly Constraint surplusBudget;

    public int solveCount { get; private set; }
    public TimeSpan solveTime { get; private set; }

    public SurplusLp(BenchModel model, bool yafcParameters = true) {
        this.model = model;
        solver = Glop.Create(yafcParameters);
        vars = new Variable[model.columnCount];

        for (int i = 0; i < vars.Length; i++) {
            vars[i] = solver.MakeNumVar(0, double.PositiveInfinity, model.columnNames[i]);

            if (model.fixedRecipesPerSecond[i] is double fixedRps) {
                vars[i].SetBounds(fixedRps, fixedRps);
            }
        }

        constraints = new Constraint[model.rowCount];
        imbalanceBudget = solver.MakeConstraint(0, 0, "imbalance");
        surplusBudget = solver.MakeConstraint(0, double.PositiveInfinity, "surplus");

        for (int i = 0; i < constraints.Length; i++) {
            constraints[i] = solver.MakeConstraint(model.rowMin[i], model.rowMax[i], model.rowNames[i]);

            if (model.rowKinds[i] != RowKind.Free) {
                Variable positive = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + i);
                Variable negative = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + i);
                constraints[i].SetCoefficient(positive, 1);
                constraints[i].SetCoefficient(negative, -1);
                imbalanceBudget.SetCoefficient(positive, model.rowScale[i]);
                imbalanceBudget.SetCoefficient(negative, model.rowScale[i]);
            }
        }

        surplus = new Variable?[model.chests.Length];

        for (int i = 0; i < model.chests.Length; i++) {
            if (model.chests[i].kind == RowKind.Equal) {
                Variable t = solver.MakeNumVar(0, 0, "t" + i);
                constraints[model.chests[i].row].SetCoefficient(t, -1);
                surplusBudget.SetCoefficient(t, 1);
                surplus[i] = t;
            }
        }

        for (int column = 0; column < vars.Length; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                constraints[row].SetCoefficient(vars[column], amount);
            }
        }
    }

    public void SetChestAmounts(double[] amounts, double[] upper) {
        for (int i = 0; i < amounts.Length; i++) {
            Chest chest = model.chests[i];
            var (min, max) = BenchModel.Bounds(chest.kind, amounts[i]);
            constraints[chest.row].SetBounds(min, max);
            surplus[i]?.SetBounds(0, Math.Max(0, upper[i] - amounts[i]));
        }
    }

    /// <summary>The smallest total surplus with the weighted imbalance at most <paramref name="maximumImbalance"/>, or NaN.</summary>
    public double MinimumSurplus(double maximumImbalance) {
        Objective objective = solver.Objective();
        objective.Clear();
        objective.SetMinimization();

        foreach (Variable? t in surplus) {
            if (t != null) {
                objective.SetCoefficient(t, 1);
            }
        }

        imbalanceBudget.SetBounds(0, maximumImbalance);
        surplusBudget.SetBounds(0, double.PositiveInfinity);
        var status = Solve();

        return status == Solver.ResultStatus.OPTIMAL ? objective.Value() : double.NaN;
    }

    /// <summary>The cheapest plan with both budgets, or <see langword="null"/>.</summary>
    public double[]? Cheapest(double maximumImbalance, double maximumSurplus) {
        Objective objective = solver.Objective();
        objective.Clear();
        objective.SetMinimization();

        for (int i = 0; i < vars.Length; i++) {
            objective.SetCoefficient(vars[i], model.columnCosts[i]);
        }

        imbalanceBudget.SetBounds(0, maximumImbalance);
        surplusBudget.SetBounds(0, maximumSurplus);

        return Solve() is Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE ? [.. vars.Select(v => v.SolutionValue())] : null;
    }

    private Solver.ResultStatus Solve() {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        var status = solver.Solve();
        solveTime += System.Diagnostics.Stopwatch.GetElapsedTime(start);
        solveCount++;
        return status;
    }

    public void Dispose() => solver.Dispose();
}
