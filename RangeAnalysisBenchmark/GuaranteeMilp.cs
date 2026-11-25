using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using Google.OrTools.LinearSolver;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// Round 10: the deadlock MILP of Stage A over the states of the guarantee model (each chest full or at g, at most one at Max), with exact chest
/// amounts or with the ranges of round 9 (a requesting chest takes from its state's amount up to Max, a full chest exactly Min).
/// </summary>
/// <remarks>
/// Φ(z, w) = max over the dual polytope of Σ_rows u b − Σ_fixed f (Aᵀu), with tight bounds of u on the chest rows (<see cref="Round6.DualBounds"/>).
/// Exact amounts: the chest term is u (Min + αΔ z + (1 − α)Δ w), with p = u z and q = u w linearised. Ranges: u = a − b with a, b ≥ 0, and the
/// term a L − b U with L = Min + αΔ z + (1 − α)Δ w, U = Min + Δ z, which needs the products a z, a w and b z.
/// </remarks>
internal static class GuaranteeMilp {
    internal sealed record Result(Solver.ResultStatus status, bool[] z, bool[] w, TimeSpan time, long nodes);

    public static void Run(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### Round 10: Stage A MILP over the guarantee states, exact chest amounts and ranges");
        double[] weights = [.. model.rowTypes.Select(t => t switch {
            LinkType.Fluid => 1d / 100,
            _ => 1d,
        })];
        BenchModel weighted = model.Restrict(model.pageName, [.. Enumerable.Range(0, model.columnCount)], new HashSet<int>(Enumerable.Range(0, model.rowCount)),
            rowWeights: weights);
        StageA.threshold = 1d / 3600;
        TimeSpan limit = settings.milpTime;

        foreach (double alpha in settings.alphas ?? [0.25]) {
            report.Line($"#### α = {alpha.ToString(CultureInfo.InvariantCulture)}");
            RunSheet(weighted, alpha, limit, report);

            if (settings.alwaysRequesting != null) {
                alwaysRequesting = [.. Enumerable.Range(0, weighted.chests.Length).Where(i => weighted.chests[i].name.StartsWith(settings.alwaysRequesting,
                    StringComparison.Ordinal))];
                report.Line($"Chests that never get full: {string.Join(", ", alwaysRequesting.Select(i => weighted.chests[i].name))}");
                RunSheet(weighted, alpha, limit, report);
                alwaysRequesting = [];
                continue;
            }

            BenchModel? variant = MakeRangedDeadlockFree(weighted, alpha, limit, report);

            if (variant != null) {
                report.Line($"Variant without deadlocks with the ranges:");
                RunSheet(variant, alpha, limit, report);
            }
        }

        report.Line("");
        StageA.threshold = settings.thresholdPerHour / 3600;
    }

    private static void RunSheet(BenchModel model, double alpha, TimeSpan limit, Report report) {
        var bounds = Round6.DualBounds(model, out TimeSpan boundsTime, out int failures);
        report.Line($"Bounds of u: {boundsTime.TotalSeconds:F2} s, failed LPs {failures}.");

        foreach (bool ranges in new[] { false, true }) {
            var (result, rejected, total) = Decide(model, alpha, ranges, bounds, limit, 30);
            string outcome = result.status switch {
                Solver.ResultStatus.INFEASIBLE => "proven: no deadlock",
                Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE =>
                    $"deadlock: {result.z.Count(x => !x)} full chests, at Max: {Array.IndexOf(result.w, true)}",
                _ => $"undecided ({result.status})",
            };
            report.Line($"- {(ranges ? "ranges" : "exact")}: {outcome}; last MILP {result.time.TotalSeconds:F3} s, nodes {result.nodes}; "
                + $"witnesses rejected by the phase-1 LP {rejected}; total {total.TotalSeconds:F2} s.");

            if (!ranges && result.status is Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE) {
                // The cheaper alternative for the ranges: the exact MILP, its witnesses checked with the ranges and excluded if balanced.
                var (checkedResult, excluded, checkedTime) = Decide(model, alpha, false, bounds, limit, 200, verifyWithRanges: true);
                string checkedOutcome = checkedResult.status switch {
                    Solver.ResultStatus.INFEASIBLE => "proven: no deadlock",
                    Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE => "deadlock confirmed with the ranges",
                    _ => $"undecided ({checkedResult.status})",
                };
                report.Line($"- exact MILP, witnesses checked with the ranges: {checkedOutcome}; excluded {excluded}; total {checkedTime.TotalSeconds:F2} s.");
            }
        }
    }

    /// <summary>
    /// Runs the MILP until a witness is confirmed by the phase-1 LP, the MILP is infeasible (proof), the time is up, or
    /// <paramref name="maxRejected"/> witnesses were rejected.
    /// </summary>
    private static (Result result, int rejected, TimeSpan time) Decide(BenchModel model, double alpha, bool ranges, (double low, double high)[] bounds,
        TimeSpan limit, int maxRejected, bool verifyWithRanges = false) {

        Stopwatch clock = Stopwatch.StartNew();
        List<(bool[] z, bool[] w)> excluded = [];
        using Phase1Lp phase1 = new(model);
        Result result = new(Solver.ResultStatus.NOT_SOLVED, [], [], TimeSpan.Zero, 0);

        while (excluded.Count <= maxRejected && clock.Elapsed < limit) {
            result = Solve(model, alpha, ranges, bounds, limit - clock.Elapsed, excluded);

            if (result.status is not (Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE)) {
                break;
            }

            var (amounts, upper) = State(model, alpha, result.z, result.w);
            phase1.SetChestAmounts(amounts, ranges || verifyWithRanges ? upper : null);
            double phi = phase1.Solve(out _);

            if (phi > StageA.threshold) {
                break;
            }

            excluded.Add((result.z, result.w));
        }

        return (result, excluded.Count, clock.Elapsed);
    }

    /// <summary>The chest amounts and the largest amounts (ranges) of a state.</summary>
    internal static (double[] amounts, double[] upper) State(BenchModel model, double alpha, bool[] z, bool[] w) {
        double[] amounts = new double[model.chests.Length];
        double[] upper = new double[model.chests.Length];

        for (int i = 0; i < amounts.Length; i++) {
            Chest chest = model.chests[i];
            double delta = chest.max - chest.min;
            amounts[i] = chest.min + (w[i] ? delta : z[i] ? alpha * delta : 0);
            upper[i] = z[i] || w[i] ? chest.max : chest.min;
        }

        return (amounts, upper);
    }

    /// <summary>Chests that never get full (z = 1), for the experiment in which only the states that the ranges balance remain.</summary>
    private static HashSet<int> alwaysRequesting = [];

    internal static Result Solve(BenchModel model, double alpha, bool ranges, (double low, double high)[] bounds, TimeSpan limit,
        List<(bool[] z, bool[] w)> excluded) {

        using Solver solver = Solver.CreateSolver("SCIP") ?? throw new InvalidOperationException("SCIP is not available.");
        solver.SetTimeLimit((long)Math.Max(1, limit.TotalMilliseconds));
        double[] scale = model.rowScale;
        Dictionary<Variable, double> objective = [];

        void Add(Variable variable, double value) => objective[variable] = objective.GetValueOrDefault(variable) + value;

        void Product(Variable product, Variable bounded, double low, double high, Variable binary) {
            // product = bounded · binary, bounded in [low, high]
            Constraint c1 = solver.MakeConstraint(double.NegativeInfinity, 0);
            c1.SetCoefficient(product, 1);
            c1.SetCoefficient(binary, -high);
            Constraint c2 = solver.MakeConstraint(0, double.PositiveInfinity);
            c2.SetCoefficient(product, 1);
            c2.SetCoefficient(binary, -low);
            Constraint c3 = solver.MakeConstraint(double.NegativeInfinity, -low);
            c3.SetCoefficient(product, 1);
            c3.SetCoefficient(bounded, -1);
            c3.SetCoefficient(binary, -low);
            Constraint c4 = solver.MakeConstraint(-high, double.PositiveInfinity);
            c4.SetCoefficient(product, 1);
            c4.SetCoefficient(bounded, -1);
            c4.SetCoefficient(binary, -high);
        }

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

        HashSet<int> chestRows = [.. model.chests.Select(c => c.row)];

        for (int row = 0; row < model.rowCount; row++) {
            if (u[row] is Variable variable && !chestRows.Contains(row)) {
                double bound = model.rowKinds[row] == RowKind.AtMost ? model.rowMax[row] : model.rowMin[row];

                if (bound != 0) {
                    Add(variable, bound * scale[row]);
                }
            }
        }

        for (int column = 0; column < model.columnCount; column++) {
            if (model.fixedRecipesPerSecond[column] is double fixedRps) {
                foreach (var (row, amount) in model.columnEntries[column]) {
                    if (u[row] is Variable variable) {
                        Add(variable, -fixedRps * amount * scale[row]);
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
        }

        int n = model.chests.Length;
        Variable[] z = new Variable[n];
        Variable[] w = new Variable[n];
        Constraint oneAtMax = solver.MakeConstraint(double.NegativeInfinity, 1, "one at Max");

        for (int i = 0; i < n; i++) {
            Chest chest = model.chests[i];
            Variable chestU = u[chest.row]!;
            double weight = scale[chest.row];
            double delta = chest.max - chest.min;
            chestU.SetBounds(Math.Max(chestU.Lb(), bounds[i].low), Math.Min(chestU.Ub(), bounds[i].high));
            double low = Math.Min(chestU.Lb(), chestU.Ub()), high = Math.Max(chestU.Lb(), chestU.Ub());
            z[i] = solver.MakeBoolVar("z" + i);
            w[i] = solver.MakeBoolVar("w" + i);

            if (alwaysRequesting.Contains(i)) {
                z[i].SetBounds(1, 1);
            }
            oneAtMax.SetCoefficient(w[i], 1);
            Constraint wz = solver.MakeConstraint(double.NegativeInfinity, 0);
            wz.SetCoefficient(w[i], 1);
            wz.SetCoefficient(z[i], -1);

            if (alpha >= 1) {
                w[i].SetBounds(0, 0);
            }

            if (!ranges || chest.kind != RowKind.Equal) {
                Variable p = solver.MakeNumVar(Math.Min(low, 0), Math.Max(high, 0), "p" + i);
                Variable q = solver.MakeNumVar(Math.Min(low, 0), Math.Max(high, 0), "q" + i);
                Product(p, chestU, low, high, z[i]);
                Product(q, chestU, low, high, w[i]);
                Add(chestU, chest.min * weight);
                Add(p, alpha * delta * weight);
                Add(q, (1 - alpha) * delta * weight);
                continue;
            }

            double highA = Math.Max(high, 0), highB = Math.Max(-low, 0);
            Variable a = solver.MakeNumVar(0, highA, "a" + i);
            Variable b = solver.MakeNumVar(0, highB, "b" + i);
            Constraint split = solver.MakeConstraint(0, 0);
            split.SetCoefficient(chestU, 1);
            split.SetCoefficient(a, -1);
            split.SetCoefficient(b, 1);
            Variable az = solver.MakeNumVar(0, highA, "az" + i);
            Variable aw = solver.MakeNumVar(0, highA, "aw" + i);
            Variable bz = solver.MakeNumVar(0, highB, "bz" + i);
            Product(az, a, 0, highA, z[i]);
            Product(aw, a, 0, highA, w[i]);
            Product(bz, b, 0, highB, z[i]);
            // a L − b U = (a − b) Min + αΔ a z + (1 − α)Δ a w − Δ b z
            Add(a, chest.min * weight);
            Add(b, -chest.min * weight);
            Add(az, alpha * delta * weight);
            Add(aw, (1 - alpha) * delta * weight);
            Add(bz, -delta * weight);
        }

        foreach (var (stateZ, stateW) in excluded) {
            Constraint cut = solver.MakeConstraint(1 - stateZ.Count(x => x) - stateW.Count(x => x), double.PositiveInfinity);

            for (int i = 0; i < n; i++) {
                cut.SetCoefficient(z[i], stateZ[i] ? -1 : 1);
                cut.SetCoefficient(w[i], stateW[i] ? -1 : 1);
            }
        }

        Objective goal = solver.Objective();
        goal.SetMaximization();
        Constraint phi = solver.MakeConstraint(StageA.threshold, double.PositiveInfinity, "phi");

        foreach (var (variable, value) in objective) {
            goal.SetCoefficient(variable, value);
            phi.SetCoefficient(variable, value);
        }

        if (!solver.SetSolverSpecificParametersAsString("limits/solutions = 1\n")) {
            throw new InvalidOperationException("SCIP did not accept limits/solutions.");
        }

        Stopwatch time = Stopwatch.StartNew();
        var status = solver.Solve();
        time.Stop();
        bool found = status is Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE;

        return new Result(status, [.. z.Select(v => found && v.SolutionValue() > 0.5)], [.. w.Select(v => found && v.SolutionValue() > 0.5)],
            time.Elapsed, solver.Nodes());
    }

    /// <summary>
    /// Like <see cref="Round6.MakeDeadlockFree"/>, but with the ranged MILP and the ranged phase-1 LP: relaxes the links of each witness until the
    /// MILP proves that no state deadlocks with the ranges.
    /// </summary>
    private static BenchModel? MakeRangedDeadlockFree(BenchModel model, double alpha, TimeSpan limit, Report report) {
        BenchModel variant = model.Restrict(model.pageName + " (no deadlocks with the ranges)", [.. Enumerable.Range(0, model.columnCount)],
            new HashSet<int>(Enumerable.Range(0, model.rowCount)), rowWeights: model.rowWeights);
        Dictionary<int, int> chestOfRow = Enumerable.Range(0, variant.chests.Length).ToDictionary(i => variant.chests[i].row, i => i);
        List<string> relaxed = [];
        Stopwatch clock = Stopwatch.StartNew();

        for (int iteration = 0; iteration < 300; iteration++) {
            var bounds = Round6.DualBounds(variant, out _, out _);
            Result witness = Solve(variant, alpha, true, bounds, limit, []);

            if (witness.status == Solver.ResultStatus.INFEASIBLE) {
                report.Line($"Variant without deadlocks with the ranges: {relaxed.Count} links relaxed in {iteration} iterations, "
                    + $"{clock.Elapsed.TotalSeconds:F1} s: {string.Join(", ", relaxed)}.");
                return variant;
            }

            if (witness.status is not (Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE)) {
                report.Line($"Variant without deadlocks with the ranges: the MILP ended with {witness.status} after {iteration} iterations.");
                return null;
            }

            using Phase1Lp phase1 = new(variant);
            var (amounts, upper) = State(variant, alpha, witness.z, witness.w);
            phase1.SetChestAmounts(amounts, upper);
            double phi = phase1.Solve(out _);

            if (!(phi > StageA.threshold)) {
                report.Line($"Variant without deadlocks with the ranges: witness of iteration {iteration} not confirmed (Φ {phi * 3600:G4}/h); stopped.");
                return null;
            }

            foreach (var (row, violation) in phase1.Violations()) {
                RowKind before = variant.rowKinds[row];
                RowKind after = (before, violation > 0) switch {
                    (RowKind.Equal, true) => RowKind.AtLeast,
                    (RowKind.Equal, false) => RowKind.AtMost,
                    (RowKind.AtMost, true) or (RowKind.AtLeast, false) => RowKind.Free,
                    _ => before,
                };

                if (after == before) {
                    continue;
                }

                variant.rowKinds[row] = after;
                variant.rowMin[row] = after is RowKind.AtMost or RowKind.Free ? double.NegativeInfinity : variant.rowMin[row];
                variant.rowMax[row] = after is RowKind.AtLeast or RowKind.Free ? double.PositiveInfinity : variant.rowMax[row];

                if (chestOfRow.TryGetValue(row, out int chest)) {
                    variant.chests[chest] = variant.chests[chest] with { kind = after };
                }

                relaxed.Add($"{variant.rowNames[row]} {(violation > 0 ? "may be over-produced" : "may be over-consumed")}");
            }
        }

        report.Line("Variant without deadlocks with the ranges: not reached in 300 iterations.");
        return null;
    }
}
