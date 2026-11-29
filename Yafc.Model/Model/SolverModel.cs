using System;
using System.Collections.Generic;
using Google.OrTools.LinearSolver;
using Serilog;
using Yafc.Core;

namespace Yafc.Model;

/// <summary>
/// Describes the linear program that <see cref="ProductionTable.Solve"/> asks the solver to solve. It has one column (variable) for each
/// <see cref="ISolverRow"/>, which is the number of recipe runs per second, and one row (constraint) for each <see cref="IProductionLink"/>,
/// which constrains the production minus the consumption of the linked goods. The columns and rows are numbered in the order of
/// <see cref="recipes"/> and <see cref="links"/>.
/// </summary>
/// <remarks>
/// This is not an immutable snapshot: <see cref="recipes"/> and <see cref="links"/> are the live objects of the production table, and the
/// infeasibility diagnostics of <see cref="Solve"/> read them, and the costs in the <see cref="CostAnalysis"/>. So <see cref="Solve"/> must only run
/// where the model that built this object may be read. Background work that outlasts changes of the model has to copy the numbers it needs first.
/// </remarks>
internal sealed class SolverModel(List<ISolverRow> recipes, List<IProductionLink> links) {
    private static readonly ILogger logger = Logging.GetLogger<SolverModel>();

    /// <summary>
    /// One entry of the constraint matrix: one run of the recipe in <see cref="column"/> produces <paramref name="amount"/> (consumes,
    /// if negative) of the goods of the link in <see cref="row"/>, in total.
    /// </summary>
    internal readonly record struct Coefficient(int row, int column, float amount);

    /// <summary>
    /// A desired product of the root table in the range analysis mode: its chest is full at <paramref name="min"/>, requests
    /// <paramref name="fullLoad"/>, and requests <paramref name="max"/> when it is alone at its maximum, with all other chests full.
    /// </summary>
    /// <param name="row">The row of the desired product's link.</param>
    /// <param name="overproductionLimit">The largest amount that the chest takes while it is not full, if the factory cannot avoid a surplus
    /// (<see cref="ProductionLink.overproductionLimitInEffect"/>), or <see langword="null"/>.</param>
    internal readonly record struct Chest(int row, double min, double fullLoad, double max, ProductionLink link, double? overproductionLimit = null);

    internal sealed class Solution(Solver.ResultStatus status, bool diagnosticsRan) {
        /// <summary>
        /// The status reported by the last solver run. If <see cref="diagnosticsRan"/> is <see langword="true"/>, this is the status of the
        /// run that included the slack variables.
        /// </summary>
        public Solver.ResultStatus status { get; } = status;
        /// <summary>
        /// <see langword="true"/> if the model without slack variables had no solution, and the model was solved again with the slack variables.
        /// </summary>
        public bool diagnosticsRan { get; } = diagnosticsRan;
        /// <summary>
        /// <see langword="true"/> if <see cref="status"/> is a status that provides values for the other properties.
        /// </summary>
        public bool hasSolution => status is Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE;
        /// <summary>
        /// The value of each column. Only valid if <see cref="hasSolution"/> is <see langword="true"/>.
        /// </summary>
        public double[] recipesPerSecond { get; init; } = [];
        /// <summary>
        /// The basis status of each row. Only valid if <see cref="hasSolution"/> is <see langword="true"/>.
        /// </summary>
        public Solver.BasisStatus[] rowBasisStatus { get; init; } = [];
        /// <summary>
        /// For each row, the value of the slack variable that lets the row have unneeded production, or <see langword="null"/> if the row has no
        /// such slack variable or the variable is at its lower bound. Only valid if <see cref="diagnosticsRan"/> and <see cref="hasSolution"/>.
        /// </summary>
        public double?[] positiveSlack { get; init; } = [];
        /// <summary>
        /// For each row, the value of the slack variable that lets the row have unmet consumption, or <see langword="null"/> if the row has no
        /// such slack variable or the variable is at its lower bound. Only valid if <see cref="diagnosticsRan"/> and <see cref="hasSolution"/>.
        /// </summary>
        public double?[] negativeSlack { get; init; } = [];
    }

    /// <summary>
    /// The recipe rows of the columns. These are the live rows of the model, not copies.
    /// </summary>
    public List<ISolverRow> recipes { get; } = recipes;
    /// <summary>
    /// The links of the rows. These are the live links of the model, not copies.
    /// </summary>
    public List<IProductionLink> links { get; } = links;

    /// <summary>
    /// The name of each column, for the solver's logs.
    /// </summary>
    public string[] columnNames { get; } = new string[recipes.Count];
    /// <summary>
    /// The objective coefficient (cost per recipe run per second) of each column.
    /// </summary>
    public double[] columnCosts { get; } = new double[recipes.Count];
    /// <summary>
    /// If not <see langword="null"/>, the column is fixed to this number of recipe runs per second, or limited to it if
    /// <see cref="fixedRecipesAreLimits"/> is <see langword="true"/>.
    /// </summary>
    public double?[] fixedRecipesPerSecond { get; } = new double?[recipes.Count];
    /// <summary>
    /// If <see langword="true"/>, the columns with <see cref="fixedRecipesPerSecond"/> may run between 0 and that value, instead of exactly at it.
    /// This is the case in the range analysis mode (see <see cref="ProductionTable.rangeAnalysisEnabled"/>).
    /// </summary>
    public bool fixedRecipesAreLimits { get; set; }
    /// <summary>
    /// In the range analysis mode, the desired products of the root table, with the amounts of their chests. Empty otherwise.
    /// </summary>
    public List<Chest> chests { get; } = [];
    /// <summary>
    /// The name of each row, for the solver's logs.
    /// </summary>
    public string[] rowNames { get; } = new string[links.Count];
    /// <summary>
    /// The lower bound of each row. Rows that should not constrain the solution have infinite bounds.
    /// </summary>
    public double[] rowMin { get; } = new double[links.Count];
    /// <summary>
    /// The upper bound of each row. Rows that should not constrain the solution have infinite bounds.
    /// </summary>
    public double[] rowMax { get; } = new double[links.Count];
    /// <summary>
    /// For each row, an imbalance that the solve allows in addition to <see cref="rowMin"/> and <see cref="rowMax"/>: a positive value raises the
    /// upper bound (a surplus), a negative value lowers the lower bound (a shortage). In a deadlocked scenario of the range analysis, these are
    /// the imbalances that the analysis found, with a small margin (<see cref="ChestScenario.solveImbalances"/>), so the sheet shows the same
    /// imbalance as the banner. They are not part of the problem that the range analysis analyses.
    /// </summary>
    public double[] rowAllowedImbalance { get; } = new double[links.Count];
    /// <summary>
    /// For each row, NaN, or a larger upper bound that the solve uses only if the model has no solution with <see cref="rowMax"/>. This way a
    /// desired product takes a surplus up to its overproduction limit, and in the range analysis mode a requesting chest takes a surplus up to
    /// its maximum, but only when the factory cannot avoid it.
    /// </summary>
    public double[] rowRelaxedMax { get; } = CreateFilledArray(links.Count, double.NaN);
    /// <summary>
    /// For each row, NaN, or the overproduction limit of its desired product (<see cref="ProductionLink.overproductionLimitInEffect"/>). Unlike
    /// <see cref="rowRelaxedMax"/>, this does not depend on the shown scenario, so the range analysis reads it.
    /// </summary>
    public double[] rowOverproductionLimit { get; } = CreateFilledArray(links.Count, double.NaN);
    /// <summary>
    /// The objective, if it is not <see cref="columnCosts"/>: in a scenario of the range analysis with a voluntary surplus, the costs less the
    /// value of the surplus (<see cref="RangeModel.valuedColumnCosts"/>).
    /// </summary>
    public double[]? objectiveCosts { get; set; }
    /// <summary>
    /// The entries of the constraint matrix, with one entry for each row and column, in the order in which <see cref="AddCoefficient"/> first
    /// received the row and column. An entry can be 0, if the amounts for its row and column cancel each other.
    /// </summary>
    public IReadOnlyList<Coefficient> coefficients => coefficientList;
    private readonly List<Coefficient> coefficientList = [];
    private readonly Dictionary<(int row, int column), int> coefficientIndices = [];

    /// <summary>
    /// Adds <paramref name="amount"/> to the entry of the constraint matrix for <paramref name="row"/> and <paramref name="column"/>.
    /// The amounts are added in <see langword="float"/>, in the order they are added: the sum depends on the order, and the solver also stores floats.
    /// </summary>
    public void AddCoefficient(int row, int column, float amount) {
        if (coefficientIndices.TryGetValue((row, column), out int index)) {
            coefficientList[index] = new Coefficient(row, column, amount + coefficientList[index].amount);
        }
        else {
            coefficientIndices.Add((row, column), coefficientList.Count);
            coefficientList.Add(new Coefficient(row, column, amount));
        }
    }

    private static double[] CreateFilledArray(int length, double value) {
        double[] result = new double[length];
        Array.Fill(result, value);
        return result;
    }

    /// <summary>
    /// Raises the upper bounds of the rows to their <see cref="rowRelaxedMax"/>. Returns <see langword="true"/> if a bound changed.
    /// </summary>
    private bool RelaxRows(Constraint[] constraints) {
        bool relaxed = false;

        for (int i = 0; i < constraints.Length; i++) {
            if (rowRelaxedMax[i] > rowMax[i]) {
                constraints[i].SetUb(rowRelaxedMax[i] + Math.Max(rowAllowedImbalance[i], 0));
                relaxed = true;
            }
        }

        return relaxed;
    }

    /// <summary>
    /// Solves this model. If it has no solution, this reports the likely cause by solving it again, with slack variables added to the rows that
    /// could be the reason (see <see cref="ProductionTable.GetInfeasibilityCandidates"/>).
    /// </summary>
    public Solution Solve() {
        using var solver = DataUtils.CreateSolver();
        var objective = solver.Objective();
        objective.SetMinimization();
        Variable[] vars = new Variable[recipes.Count];

        for (int i = 0; i < vars.Length; i++) {
            var variable = solver.MakeNumVar(0f, double.PositiveInfinity, columnNames[i]);

            if (fixedRecipesPerSecond[i] is double fixedRps) {
                variable.SetBounds(fixedRecipesAreLimits ? 0 : fixedRps, fixedRps);
            }

            vars[i] = variable;
        }

        Constraint[] constraints = new Constraint[links.Count];

        for (int i = 0; i < constraints.Length; i++) {
            double allowed = rowAllowedImbalance[i];
            constraints[i] = solver.MakeConstraint(rowMin[i] + Math.Min(allowed, 0), rowMax[i] + Math.Max(allowed, 0), rowNames[i]);
        }

        foreach (var (row, column, amount) in coefficients) {
            constraints[row].SetCoefficient(vars[column], amount);
        }

        for (int i = 0; i < vars.Length; i++) {
            objective.SetCoefficient(vars[i], (objectiveCosts ?? columnCosts)[i]);
        }

        var result = solver.Solve();

        if (result is not Solver.ResultStatus.FEASIBLE and not Solver.ResultStatus.OPTIMAL && RelaxRows(constraints)) {
            result = solver.Solve();
        }

        bool diagnosticsRan = false;
        (Variable? positive, Variable? negative)[] slackVars = new (Variable? positive, Variable? negative)[links.Count];

        if (result is not Solver.ResultStatus.FEASIBLE and not Solver.ResultStatus.OPTIMAL) {
            diagnosticsRan = true;
            objective.Clear();
            var (deadlocks, splits) = ProductionTable.GetInfeasibilityCandidates(recipes);

            // Solution does not exist. Adding slack variables to find the reason
            foreach (var link in deadlocks) {
                // Adding negative slack to possible deadlocks (loops)
                var constraint = constraints[link.solverIndex];
                float cost = MathF.Abs(link.goods.target.Cost());
                var negativeSlack = solver.MakeNumVar(0d, double.PositiveInfinity, "negative-slack." + link.goods.QualityName());
                constraint.SetCoefficient(negativeSlack, cost);
                objective.SetCoefficient(negativeSlack, 1f);
                slackVars[link.solverIndex].negative = negativeSlack;
            }

            foreach (var link in splits) {
                // Adding positive slack to splits
                float cost = MathF.Abs(link.goods.target.Cost());
                var constraint = constraints[link.solverIndex];
                var positiveSlack = solver.MakeNumVar(0d, double.PositiveInfinity, "positive-slack." + link.goods.QualityName());
                constraint.SetCoefficient(positiveSlack, -cost);
                objective.SetCoefficient(positiveSlack, 1f);
                slackVars[link.solverIndex].positive = positiveSlack;
            }

            result = solver.Solve();

            logger.Information("Solver finished with result {result}", result);
        }

        if (result is not Solver.ResultStatus.FEASIBLE and not Solver.ResultStatus.OPTIMAL) {
            return new Solution(result, diagnosticsRan);
        }

        double?[] positiveSlackValues = new double?[links.Count];
        double?[] negativeSlackValues = new double?[links.Count];

        if (diagnosticsRan) {
            for (int i = 0; i < slackVars.Length; i++) {
                var (posSlack, negSlack) = slackVars[i];

                if (posSlack is not null && posSlack.BasisStatus() != Solver.BasisStatus.AT_LOWER_BOUND) {
                    positiveSlackValues[i] = posSlack.SolutionValue();
                }

                if (negSlack is not null && negSlack.BasisStatus() != Solver.BasisStatus.AT_LOWER_BOUND) {
                    negativeSlackValues[i] = negSlack.SolutionValue();
                }
            }
        }

        double[] recipesPerSecond = new double[vars.Length];

        for (int i = 0; i < vars.Length; i++) {
            recipesPerSecond[i] = vars[i].SolutionValue();
        }

        Solver.BasisStatus[] rowBasisStatus = new Solver.BasisStatus[constraints.Length];

        for (int i = 0; i < constraints.Length; i++) {
            rowBasisStatus[i] = constraints[i].BasisStatus();
        }

        return new Solution(result, diagnosticsRan) {
            recipesPerSecond = recipesPerSecond,
            rowBasisStatus = rowBasisStatus,
            positiveSlack = positiveSlackValues,
            negativeSlack = negativeSlackValues,
        };
    }
}
