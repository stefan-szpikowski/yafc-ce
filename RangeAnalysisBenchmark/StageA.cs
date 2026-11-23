using System;
using System.Collections.Generic;
using System.Diagnostics;
using Google.OrTools.LinearSolver;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// The result of the deadlock MILP.
/// </summary>
/// <param name="status">SCIP's status.</param>
/// <param name="value">max over the states of Φ(z) found (the incumbent). &gt; ε means a proven deadlock in <see cref="witness"/>.</param>
/// <param name="bound">SCIP's upper bound for the maximum. ≤ ε means proven: no state deadlocks.</param>
/// <param name="witness">The chest states of the incumbent (<see langword="true"/> = full, i.e. the amount is Max).</param>
/// <param name="involvedRows">The rows with a non-zero dual multiplier u, with the multiplier.</param>
internal sealed record StageAResult(Solver.ResultStatus status, double value, double bound, bool[] witness, List<(int row, double u)> involvedRows,
    TimeSpan time, long nodes);

/// <summary>
/// Stage A of RFC §6.1: one MILP that finds the chest state with the largest phase-1 violation Φ(z), by LP duality:
/// Φ(z) = max uᵀb(z) - Σ_fixed c_m (Aᵀu)_m, s.t. (Aᵀu)_m ≤ 0 for the columns that are not fixed, u in [-1, 1] (sign-restricted on the
/// one-sided rows), and p_i = u_ℓ(i) z_i linearised exactly with four inequalities.
/// Rows are weighted with <see cref="BenchModel.rowScale"/>, the same weights that <see cref="Phase1Lp"/> uses.
/// </summary>
internal static class StageA {
    /// <summary>
    /// A state deadlocks if Φ exceeds this value (in the units of the links per second when the rows are not scaled). Default: 1 per hour.
    /// </summary>
    public static double threshold { get; set; } = 1d / 3600;

    /// <param name="fixedStates">If not <see langword="null"/>, the chests with a non-null entry are fixed to that state, and only the others
    /// are searched. Used for the brute-force comparison on subsets.</param>
    /// <param name="stopAtFirstWitness">Instead of maximising Φ, require Φ ≥ ε and stop at the first such state. A deadlock needs only one
    /// witness; INFEASIBLE then proves that no state deadlocks.</param>
    /// <param name="minimumPhi">The Φ required by <paramref name="stopAtFirstWitness"/>; <see cref="threshold"/> by default.</param>
    /// <param name="absoluteGap">If set, stop maximising when the bound is within this distance of the incumbent. With ε, the search stops as
    /// soon as it is proven that no state has Φ &gt; incumbent + ε (for a sheet without deadlocks: Φ ≤ ε for all states).</param>
    /// <param name="chestBounds">Round 6: if not <see langword="null"/>, tighter valid bounds of u for each chest row (from
    /// <see cref="Round6.DualBounds"/>), used in the linearisation of p = u z instead of the box bounds.</param>
    /// <param name="caps">Round 6: if not <see langword="null"/>, an upper bound of the recipes per second of every column (the capacities to
    /// verify); adds v_m ≥ 0 with (Aᵀu)_m - v_m ≤ 0 and -cap_m v_m in the objective.</param>
    public static StageAResult Run(BenchModel model, TimeSpan timeLimit, bool?[]? fixedStates = null, bool stopAtFirstWitness = false,
        double? minimumPhi = null, double? absoluteGap = null, (double low, double high)[]? chestBounds = null, double[]? caps = null) {

        using Solver solver = Solver.CreateSolver("SCIP") ?? throw new InvalidOperationException("SCIP is not available.");
        solver.SetTimeLimit((long)timeLimit.TotalMilliseconds);
        double[] scale = model.rowScale;
        var objective = solver.Objective();
        objective.SetMaximization();

        Variable?[] u = new Variable?[model.rowCount];

        for (int row = 0; row < model.rowCount; row++) {
            (double low, double high) = model.rowKinds[row] switch {
                RowKind.Equal => (-1d, 1d),
                RowKind.AtLeast => (0d, 1d),
                RowKind.AtMost => (-1d, 0d),
                _ => (0d, 0d),
            };

            if (model.rowKinds[row] != RowKind.Free) {
                u[row] = solver.MakeNumVar(low, high, "u" + row);
            }
        }

        // The constant rows: u_ℓ * b_ℓ for the rows that are not chests.
        HashSet<int> chestRows = [];

        foreach (var chest in model.chests) {
            chestRows.Add(chest.row);
        }

        for (int row = 0; row < model.rowCount; row++) {
            if (u[row] is Variable variable && !chestRows.Contains(row)) {
                double bound = model.rowKinds[row] == RowKind.AtMost ? model.rowMax[row] : model.rowMin[row];

                if (bound != 0) {
                    objective.SetCoefficient(variable, objective.GetCoefficient(variable) + bound * scale[row]);
                }
            }
        }

        // Columns: (Aᵀu)_m ≤ 0 for free columns; -c_m (Aᵀu)_m in the objective for fixed columns.
        for (int column = 0; column < model.columnCount; column++) {
            if (model.fixedRecipesPerSecond[column] is double fixedRps) {
                foreach (var (row, amount) in model.columnEntries[column]) {
                    if (u[row] is Variable variable) {
                        objective.SetCoefficient(variable, objective.GetCoefficient(variable) - fixedRps * amount * scale[row]);
                    }
                }

                continue;
            }

            Constraint? constraint = null;

            foreach (var (row, amount) in model.columnEntries[column]) {
                if (u[row] is Variable variable) {
                    constraint ??= solver.MakeConstraint(double.NegativeInfinity, 0, "col" + column);
                    constraint.SetCoefficient(variable, amount * scale[row]);
                }
            }

            if (constraint != null && caps != null) {
                Variable v = solver.MakeNumVar(0, double.PositiveInfinity, "v" + column);
                constraint.SetCoefficient(v, -1);
                objective.SetCoefficient(v, -caps[column]);
            }
        }

        // Chests: u * (Min + z (Max - Min)) = u Min + (Max - Min) p, with p = u z.
        Variable[] z = new Variable[model.chests.Length];

        for (int i = 0; i < model.chests.Length; i++) {
            Chest chest = model.chests[i];
            Variable chestU = u[chest.row]!; // null-forgiving: chests are never free rows.
            double weight = scale[chest.row];

            if (chestBounds != null) {
                chestU.SetBounds(Math.Max(chestU.Lb(), chestBounds[i].low), Math.Min(chestU.Ub(), chestBounds[i].high));
            }

            double low = chestU.Lb(), high = chestU.Ub();
            z[i] = solver.MakeBoolVar("z" + i);

            if (fixedStates?[i] is bool state) {
                z[i].SetBounds(state ? 1 : 0, state ? 1 : 0);
            }

            Variable p = solver.MakeNumVar(Math.Min(low, 0), Math.Max(high, 0), "p" + i);
            objective.SetCoefficient(chestU, objective.GetCoefficient(chestU) + chest.min * weight);
            objective.SetCoefficient(p, (chest.max - chest.min) * weight);

            // p ≤ high z, p ≥ low z, p ≤ u - low (1 - z), p ≥ u - high (1 - z)
            Constraint c1 = solver.MakeConstraint(double.NegativeInfinity, 0);
            c1.SetCoefficient(p, 1);
            c1.SetCoefficient(z[i], -high);
            Constraint c2 = solver.MakeConstraint(0, double.PositiveInfinity);
            c2.SetCoefficient(p, 1);
            c2.SetCoefficient(z[i], -low);
            Constraint c3 = solver.MakeConstraint(double.NegativeInfinity, -low);
            c3.SetCoefficient(p, 1);
            c3.SetCoefficient(chestU, -1);
            c3.SetCoefficient(z[i], -low);
            Constraint c4 = solver.MakeConstraint(-high, double.PositiveInfinity);
            c4.SetCoefficient(p, 1);
            c4.SetCoefficient(chestU, -1);
            c4.SetCoefficient(z[i], -high);
        }

        if (stopAtFirstWitness) {
            Constraint phiConstraint = solver.MakeConstraint(minimumPhi ?? threshold, double.PositiveInfinity, "phi");

            foreach (Variable variable in solver.variables()) {
                double coefficient = objective.GetCoefficient(variable);

                if (coefficient != 0) {
                    phiConstraint.SetCoefficient(variable, coefficient);
                }
            }

            if (!solver.SetSolverSpecificParametersAsString("limits/solutions = 1\n")) {
                throw new InvalidOperationException("SCIP did not accept limits/solutions.");
            }
        }

        if (absoluteGap is double gap
            && !solver.SetSolverSpecificParametersAsString(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"limits/absgap = {gap}\n"))) {

            throw new InvalidOperationException("SCIP did not accept limits/absgap.");
        }

        Stopwatch time = Stopwatch.StartNew();
        var status = solver.Solve();
        time.Stop();

        bool hasSolution = status is Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE;
        bool[] witness = new bool[z.Length];
        List<(int row, double u)> involved = [];

        if (hasSolution) {
            for (int i = 0; i < z.Length; i++) {
                witness[i] = z[i].SolutionValue() > 0.5;
            }

            for (int row = 0; row < model.rowCount; row++) {
                if (u[row] is Variable variable && Math.Abs(variable.SolutionValue()) > 1e-6) {
                    involved.Add((row, variable.SolutionValue()));
                }
            }
        }

        return new StageAResult(status, hasSolution ? objective.Value() : double.NaN, objective.BestBound(), witness, involved, time.Elapsed,
            solver.Nodes());
    }
}
