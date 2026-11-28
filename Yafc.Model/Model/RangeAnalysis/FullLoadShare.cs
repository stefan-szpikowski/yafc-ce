using System;
using Google.OrTools.LinearSolver;

namespace Yafc.Model;

/// <summary>
/// The actual full-load speed of a sized sheet: with the worst-case recipes per second as capacities, the largest share λ of the
/// excess (the part of the range above the full-load amount) that every chest gets at the same time, when all chests request at once.
/// See Docs/FullLoadSpeedRFC.md.
/// </summary>
/// <remarks>
/// One linear program: maximise λ in [0, 1] such that each chest row gets g + λ (Max − g), where it may also take a surplus up to its maximum,
/// every column stays within its worst case found (and its limit), and the imbalance is within the threshold. The capacity
/// built for a chest alone at its maximum can let all chests together get more than their full-load amounts, mostly in the rows that serve few
/// chests. Like the other linear programs of the analysis, it is solved in the scale of <see cref="RangeModel.solverFactor"/>.
/// </remarks>
internal static class FullLoadShare {
    /// <summary>
    /// Returns λ, or <see langword="null"/> if the LP did not find the optimum (also after a retry with the other simplex).
    /// </summary>
    /// <param name="capacities">The largest recipes per second of each column, or <see langword="null"/> for a column that no state used.</param>
    public static double? Compute(RangeModel model, double?[] capacities) => Solve(model, capacities, true) ?? Solve(model, capacities, false);

    private static double? Solve(RangeModel model, double?[] capacities, bool dualSimplex) {
        using Solver solver = Phase1Lp.CreateGlop(dualSimplex, Phase1Lp.IterationLimit(model));
        double factor = model.solverFactor;
        Variable share = solver.MakeNumVar(0, 1, "share");
        Variable[] vars = new Variable[model.columnCount];

        for (int column = 0; column < vars.Length; column++) {
            // A small margin for the tolerances of the solves that found the worst cases.
            double capacity = capacities[column] is double maximum ? (Math.Max(maximum, 0) * (1 + 1e-6)) + 1e-9 : 0;
            vars[column] = solver.MakeNumVar(0, Math.Min(capacity, model.ColumnUpperBound(column, false)) * factor, model.columnNames[column]);
        }

        Constraint budget = solver.MakeConstraint(0, model.threshold * factor, "imbalance");
        Constraint?[] constraints = new Constraint?[model.rowCount];
        double[] amounts = model.ChestAmounts(ChestState.AllRequesting(model.chests.Length));

        for (int row = 0; row < constraints.Length; row++) {
            if (model.rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            var (min, max) = RangeModel.Bounds(model.rowKinds[row], model.RowAmount(row, amounts, false));
            Constraint constraint = solver.MakeConstraint(min * factor, max * factor, model.rowNames[row]);
            Variable positive = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + row);
            Variable negative = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + row);
            constraint.SetCoefficient(positive, 1);
            constraint.SetCoefficient(negative, -1);
            budget.SetCoefficient(positive, 1);
            budget.SetCoefficient(negative, 1);
            constraints[row] = constraint;
        }

        // The rows with an overproduction limit that are not chests may take a surplus up to that limit, like in the states with limits.
        foreach (int row in model.surplusRows) {
            constraints[row]!.SetUb(model.rowSurplusLimits[row] * factor); // null-forgiving: surplus rows are exact, never free.
        }

        foreach (RangeChest chest in model.chests) {
            Constraint constraint = constraints[chest.row]!; // null-forgiving: chest rows are never free.

            if (!chest.hasExcess) {
                if (chest.takesSurplus && model.rowKinds[chest.row] == RangeRowKind.Equal) {
                    constraint.SetUb(chest.surplusLimit * factor); // At its maximum, but with an overproduction limit.
                }

                continue;
            }

            // The row gets g + λ (Max - g) + t, where the surplus t ≥ 0 keeps the total at most the surplus limit S (Max, or the overproduction
            // limit): t + λ (Max - g) ≤ S - g.
            double excess = (chest.max - chest.fullLoad) * factor;
            constraint.SetCoefficient(share, -excess);

            if (model.rowKinds[chest.row] == RangeRowKind.Equal) {
                double room = (chest.surplusLimit - chest.fullLoad) * factor;
                Variable surplus = solver.MakeNumVar(0, room, "t" + chest.row);
                constraint.SetCoefficient(surplus, -1);
                Constraint limit = solver.MakeConstraint(double.NegativeInfinity, room, "limit" + chest.row);
                limit.SetCoefficient(surplus, 1);
                limit.SetCoefficient(share, excess);
            }
        }

        for (int column = 0; column < vars.Length; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                constraints[row]!.SetCoefficient(vars[column], amount); // null-forgiving: entries are never on free rows.
            }
        }

        Objective objective = solver.Objective();
        objective.SetCoefficient(share, 1);
        objective.SetMaximization();

        return solver.Solve() == Solver.ResultStatus.OPTIMAL ? Math.Clamp(share.SolutionValue(), 0, 1) : null;
    }
}
