using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Google.OrTools.LinearSolver;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// Round 6 (review of the design): checks ideas that could make Stage A provable and Stage B verifiable.
/// <list type="number">
/// <item>Tighter bounds of the dual variables u of the chest rows (optimisation-based bound tightening, 2 LPs per chest) and the cheap
/// upper bound Φ(base) + Σ_i Δ_i max(0, max u_i) of the largest Φ, which needs no MILP.</item>
/// <item>The Stage A MILP with these bounds against the box bounds, on the same chest subsets as round 5.</item>
/// <item>Witness minimisation for the banner (greedy, one phase-1 LP per chest).</item>
/// <item>A variant of the sheet without deadlocks (every unbalanced link of a witness may be over-produced / over-consumed, as if the player
/// had added a void or an input), and the full proof on it.</item>
/// <item>Capacity check on that variant: the Stage A MILP with the worst-case recipes per second of Stage B as caps finds states that need
/// more buildings (each one raises a maximum), or proves that the capacities suffice for every state.</item>
/// </list>
/// </summary>
internal static class Round6 {
    public static void Run(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### Round 6: tighter Stage A, cheap upper bound, proof without deadlocks, capacity check, witness minimisation");
        (string name, double fluidPerHour)[] configurations = [
            ("equal thresholds: items, fluids 1/h, energy 1 MJ/h", 1),
            ("default thresholds: items 1/h, fluids 100/h, energy 1 MJ/h", 100),
        ];
        HashSet<int> allRows = [.. Enumerable.Range(0, model.rowCount)];
        int[] allColumns = [.. Enumerable.Range(0, model.columnCount)];
        string previousParameters = Glop.extraParameters;
        Glop.extraParameters = "use_dual_simplex:true";

        for (int configuration = 0; configuration < configurations.Length; configuration++) {
            if (settings.configurations != null && !settings.configurations.Contains(configuration)) {
                continue;
            }

            var (name, fluidPerHour) = configurations[configuration];
            double itemPerHour = settings.thresholdPerHour;
            double[] weights = [.. model.rowTypes.Select(t => t == LinkType.Fluid ? itemPerHour / fluidPerHour : 1d)];
            BenchModel weighted = model.Restrict(model.pageName, allColumns, allRows, rowWeights: weights);
            StageA.threshold = itemPerHour / 3600;
            report.Line($"#### {name} (relative weights, deadlock: Φ > {StageA.threshold:G4})");
            RunConfiguration(weighted, settings, report);
        }

        Glop.extraParameters = previousParameters;
        StageA.threshold = settings.thresholdPerHour / 3600;
    }

    private static string PerHour(double phi) => $"{phi * 3600:G4}/h";

    private static void RunConfiguration(BenchModel model, BenchmarkSettings settings, Report report) {
        double threshold = StageA.threshold;
        int n = model.chests.Length;

        // 1. Bounds of u and the cheap upper bound on the sheet as it is.
        var bounds = DualBounds(model, out TimeSpan boundsTime, out int failures);
        ReportBounds(model, bounds, boundsTime, failures, report);
        ReportSeparableBounds(model, bounds, null, report);

        // 2. Witness minimisation.
        MinimiseWitness(model, bounds, settings, report);

        // 3. Largest Φ on all chests within a time limit, box bounds vs tight bounds.
        TimeSpan maxTime = TimeSpan.FromSeconds(Math.Min(60, settings.milpTime.TotalSeconds));

        foreach (bool tight in new[] { false, true }) {
            StageAResult max = StageA.Run(model, maxTime, chestBounds: tight ? bounds : null);
            report.Line($"Max Φ, all chests, {(tight ? "tight" : "box")} bounds ({maxTime.TotalSeconds:F0} s limit): {max.status}, "
                + $"Φ {PerHour(max.value)}, bound {PerHour(max.bound)}, {max.time.TotalSeconds:F3} s, nodes {max.nodes}.");
        }

        // 4. Proof on the subsets of round 5 (10 and 20 chests, then 30 and 40), the others at Max.
        Random random = new(settings.seed + 100);

        for (int size = 10; size < n; size += 10) {
            int[] subset = Analysis.RandomSubset(model, size, random);
            bool?[] fixedStates = [.. Enumerable.Range(0, n).Select(i => subset.Contains(i) ? (bool?)null : true)];
            ReportSeparableBounds(model, bounds, fixedStates, report);

            foreach (bool tight in new[] { false, true }) {
                StageAResult proof = StageA.Run(model, settings.milpTime, fixedStates, absoluteGap: threshold, chestBounds: tight ? bounds : null);
                bool proven = !double.IsNaN(proof.value) && proof.bound - proof.value <= threshold * 1.001;
                string outcome = proof.value > threshold ? (proven ? "deadlock, max Φ proven" : "deadlock found, max not proven")
                    : proven ? "PROVEN: no deadlock" : "no deadlock found, NOT proven";
                report.Line($"  Proof, {subset.Length} chests, {(tight ? "tight" : "box")} bounds: {outcome}; {proof.status}, Φ {PerHour(proof.value)}, "
                    + $"bound {PerHour(proof.bound)}, {proof.time.TotalSeconds:F3} s, nodes {proof.nodes}.");
            }
        }

        // 5. A variant without deadlocks, and the full proof on it.
        BenchModel? variant = MakeDeadlockFree(model, settings, report);

        if (variant == null) {
            return;
        }

        var variantBounds = DualBounds(variant, out boundsTime, out failures);
        ReportBounds(variant, variantBounds, boundsTime, failures, report);
        ReportSeparableBounds(variant, variantBounds, null, report);

        foreach (bool tight in new[] { false, true }) {
            StageAResult proof = StageA.Run(variant, settings.milpTime, stopAtFirstWitness: true, chestBounds: tight ? variantBounds : null);
            report.Line($"  Full proof on the variant (49 chests, witness form), {(tight ? "tight" : "box")} bounds: {proof.status} "
                + $"({(proof.status == Solver.ResultStatus.INFEASIBLE ? "PROVEN: no deadlock" : "not proven")}), "
                + $"{proof.time.TotalSeconds:F3} s, nodes {proof.nodes}.");
        }

        foreach (bool tight in new[] { false, true }) {
            StageAResult max = StageA.Run(variant, maxTime, chestBounds: tight ? variantBounds : null);
            report.Line($"  Max Φ on the variant, {(tight ? "tight" : "box")} bounds ({maxTime.TotalSeconds:F0} s limit): {max.status}, "
                + $"Φ {PerHour(max.value)}, bound {PerHour(max.bound)}, {max.time.TotalSeconds:F3} s, nodes {max.nodes}.");
        }

        // 6. Capacity check on the variant.
        CheckCapacities(variant, settings, report);
    }

    /// <summary>
    /// For each chest, the smallest and largest value of its dual variable u over the dual polytope of Stage A without the objective
    /// (Aᵀu ≤ 0 for the columns that are not fixed, the box bounds of u). Both are valid bounds for every state, so they can replace the box
    /// bounds in the linearisation of p = u z. A small margin keeps them valid despite GLOP's tolerances; a failed LP keeps the box bound.
    /// By LP duality, max u_i is the smallest imbalance of producing one unit of chest i alone (Φ of the state "only chest i, nothing else").
    /// </summary>
    public static (double low, double high)[] DualBounds(BenchModel model, out TimeSpan time, out int failures) {
        Stopwatch clock = Stopwatch.StartNew();
        using Solver solver = Glop.Create(yafcParameters: false);
        Variable?[] u = BuildDualPolytope(model, solver);
        Solver? fallback = null;
        Variable?[]? fallbackU = null;
        const double margin = 1e-6;
        int failed = 0;
        var result = new (double low, double high)[model.chests.Length];

        // Solves max (or min) u_row; on failure retries once in a fresh GLOP with the primal simplex. NaN if both fail.
        double Optimise(int row, bool maximise) {
            foreach (bool retry in new[] { false, true }) {
                Solver current = solver;
                Variable variable = u[row]!;

                if (retry) {
                    lastFailures.Add(lastStatus);
                    fallback ??= Solver.CreateSolver("GLOP_LINEAR_PROGRAMMING");
                    fallbackU ??= BuildDualPolytope(model, fallback);
                    current = fallback;
                    variable = fallbackU[row]!;
                }

                Objective objective = current.Objective();
                objective.Clear();
                objective.SetCoefficient(variable, 1);
                objective.SetOptimizationDirection(maximise);
                lastStatus = current.Solve();

                if (lastStatus == Solver.ResultStatus.OPTIMAL) {
                    return objective.Value();
                }
            }

            failed++;
            return double.NaN;
        }

        lastFailures.Clear();

        for (int i = 0; i < model.chests.Length; i++) {
            int row = model.chests[i].row;
            double low = u[row]!.Lb(), high = u[row]!.Ub();
            double maximum = Optimise(row, true), minimum = Optimise(row, false);
            result[i] = (double.IsNaN(minimum) ? low : Math.Max(low, minimum - margin), double.IsNaN(maximum) ? high : Math.Min(high, maximum + margin));
        }

        fallback?.Dispose();
        failures = failed;
        time = clock.Elapsed;
        return result;
    }

    private static Solver.ResultStatus lastStatus;

    /// <summary>The statuses of the first attempts that failed in the last <see cref="DualBounds"/> (retried with the primal simplex).</summary>
    public static List<Solver.ResultStatus> lastFailures { get; } = [];

    private static Variable?[] BuildDualPolytope(BenchModel model, Solver solver) {
        double[] scale = model.rowScale;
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

        for (int column = 0; column < model.columnCount; column++) {
            if (model.IsFixed(column)) {
                continue;
            }

            Constraint? constraint = null;

            foreach (var (row, amount) in model.columnEntries[column]) {
                if (u[row] is Variable variable) {
                    constraint ??= solver.MakeConstraint(double.NegativeInfinity, 0);
                    constraint.SetCoefficient(variable, amount * scale[row]);
                }
            }
        }

        return u;
    }

    private static void ReportBounds(BenchModel model, (double low, double high)[] bounds, TimeSpan time, int failures, Report report) {
        int highZero = bounds.Count(b => b.high <= 1e-5);
        int lowZero = bounds.Count(b => b.low >= -1e-5);
        int binaries = bounds.Count(b => b.high > 1e-5 && b.low < -1e-5);
        string retried = lastFailures.Count == 0 ? "" : $" (first attempts that failed and were retried with the primal simplex: "
            + string.Join(", ", lastFailures.GroupBy(s => s).Select(g => $"{g.Key} {g.Count()}")) + ")";
        report.Line($"Bounds of u for {model.chests.Length} chests: {time.TotalSeconds:F3} s, failed LPs {failures}{retried}; max u ≤ 0 (the chest alone "
            + $"is balanced; z can be fixed to Min) for {highZero}; min u ≥ 0 for {lowZero}; chests that still need a binary: {binaries}. "
            + $"Largest max u {bounds.Max(b => b.high):G3}, median {Median(bounds.Select(b => b.high)):G3}; smallest min u {bounds.Min(b => b.low):G3}.");
    }

    private static double Median(IEnumerable<double> values) {
        double[] sorted = [.. values.Order()];
        return sorted.Length == 0 ? double.NaN : sorted[sorted.Length / 2];
    }

    /// <summary>
    /// The cheap upper bounds of max over the states of Φ: from the base state with the searched chests at Min,
    /// Φ(base) + Σ_i Δ_i w_i max(0, max u_i); from the base state with the searched chests at Max, Φ(base) + Σ_i Δ_i w_i max(0, -min u_i).
    /// Both follow from max_u [uᵀb + Σ Δ_i w_i u_i z_i] ≤ max_u uᵀb + Σ_i max_u Δ_i w_i max(0, u_i). With Min = 0, no fixed columns and no
    /// other non-zero rows, the first one is the sum of the Φ of the states "only chest i at Max".
    /// </summary>
    private static void ReportSeparableBounds(BenchModel model, (double low, double high)[] bounds, bool?[]? fixedStates, Report report) {
        using Phase1Lp phase1 = new(model);
        double[] scale = model.rowScale;
        int n = model.chests.Length;
        string text = "";

        foreach (bool searchedAtMax in new[] { false, true }) {
            bool[] state = [.. Enumerable.Range(0, n).Select(i => fixedStates?[i] ?? searchedAtMax)];
            phase1.SetChestAmounts(model.Amounts(state));
            double phi = phase1.Solve(out var status);
            double sum = 0;

            for (int i = 0; i < n; i++) {
                if (fixedStates?[i] != null) {
                    continue;
                }

                Chest chest = model.chests[i];
                double delta = (chest.max - chest.min) * scale[chest.row];
                sum += delta * Math.Max(0, searchedAtMax ? -bounds[i].low : bounds[i].high);
            }

            text += $"{(searchedAtMax ? "; from all searched at Max" : "from all searched at Min")}: Φ(base) {PerHour(phi)} ({status}) + {PerHour(sum)} = "
                + PerHour(phi + sum);
        }

        int searched = fixedStates?.Count(s => s == null) ?? n;
        report.Line($"  Cheap upper bound of max Φ, {searched} chests searched, {text} (threshold {PerHour(StageA.threshold)}).");
    }

    /// <summary>
    /// Finds a witness and makes it smaller for the banner, greedily, with one phase-1 LP per chest: (a) move chests back to Max (nominal) while
    /// the state still deadlocks, so that the banner lists few full chests; (b) independently, move chests to Min while it still deadlocks,
    /// so that it lists few requesting chests.
    /// </summary>
    private static void MinimiseWitness(BenchModel model, (double low, double high)[] bounds, BenchmarkSettings settings, Report report) {
        double threshold = StageA.threshold;
        StageAResult first = StageA.Run(model, settings.milpTime, stopAtFirstWitness: true, chestBounds: bounds);

        if (double.IsNaN(first.value)) {
            report.Line($"Witness minimisation: no witness ({first.status}, {first.time.TotalSeconds:F3} s).");
            return;
        }

        using Phase1Lp phase1 = new(model);
        phase1.SetChestAmounts(model.Amounts(first.witness));
        double phi = phase1.Solve(out _);
        int full = first.witness.Count(x => !x);
        report.Line($"Witness (tight bounds): {first.status} in {first.time.TotalSeconds:F3} s, nodes {first.nodes}; Φ {PerHour(phi)}; "
            + $"chests at Min (full) {full}, at Max {first.witness.Length - full}.");

        foreach (bool towardsMax in new[] { true, false }) {
            Stopwatch clock = Stopwatch.StartNew();
            bool[] state = (bool[])first.witness.Clone();
            double statePhI = phi;

            for (int i = 0; i < state.Length; i++) {
                if (state[i] == towardsMax) {
                    continue;
                }

                state[i] = towardsMax;
                phase1.SetChestAmounts(model.Amounts(state));
                double candidate = phase1.Solve(out _);

                if (candidate > threshold) {
                    statePhI = candidate;
                }
                else {
                    state[i] = !towardsMax; // NaN or not a deadlock: keep the chest as it was.
                }
            }

            clock.Stop();
            phase1.SetChestAmounts(model.Amounts(state));
            phase1.Solve(out _);
            int changed = state.Count(x => x != towardsMax);
            string chests = string.Join(", ", Enumerable.Range(0, state.Length).Where(i => state[i] != towardsMax).Select(i => model.chests[i].name));
            report.Line($"  Minimised towards {(towardsMax ? "all Max: chests at Min (full)" : "all Min: chests at Max (requesting)")}: {changed} "
                + $"[{chests}], Φ {PerHour(statePhI)}, {clock.Elapsed.TotalSeconds:F3} s.");
            Analysis.ReportViolations(model, phase1, report);
        }
    }

    /// <summary>
    /// Makes a copy of the sheet without deadlocks: while the Stage A MILP finds a witness, every link that the witness's phase-1 solution
    /// leaves unbalanced may from now on be over-produced (surplus) or over-consumed (shortage), as if the player had added a void recipe or
    /// an input for it. Returns <see langword="null"/> if this does not end.
    /// </summary>
    internal static BenchModel? MakeDeadlockFree(BenchModel model, BenchmarkSettings settings, Report report) {
        double threshold = StageA.threshold;
        BenchModel variant = model.Restrict(model.pageName + " (no deadlocks)", [.. Enumerable.Range(0, model.columnCount)],
            new HashSet<int>(Enumerable.Range(0, model.rowCount)), rowWeights: model.rowWeights);
        Dictionary<int, int> chestOfRow = Enumerable.Range(0, variant.chests.Length).ToDictionary(i => variant.chests[i].row, i => i);
        List<string> relaxed = [];
        Stopwatch clock = Stopwatch.StartNew();
        TimeSpan witnessTime = TimeSpan.FromSeconds(30);

        for (int iteration = 0; iteration < 300; iteration++) {
            var bounds = DualBounds(variant, out _, out _);
            StageAResult witness = StageA.Run(variant, witnessTime, stopAtFirstWitness: true, chestBounds: bounds);

            if (witness.status == Solver.ResultStatus.INFEASIBLE) {
                report.Line($"Variant without deadlocks: {relaxed.Count} links relaxed in {iteration} iterations, {clock.Elapsed.TotalSeconds:F1} s "
                    + $"(last proof {witness.time.TotalSeconds:F3} s, nodes {witness.nodes}): {string.Join(", ", relaxed)}.");
                return variant;
            }

            if (double.IsNaN(witness.value)) {
                report.Line($"Variant without deadlocks: stopped after {iteration} iterations, {relaxed.Count} links relaxed; the MILP ended with "
                    + $"{witness.status} after {witness.time.TotalSeconds:F1} s (not decided).");
                return null;
            }

            using Phase1Lp phase1 = new(variant);
            phase1.SetChestAmounts(variant.Amounts(witness.witness));
            double phi = phase1.Solve(out var status);

            if (!(phi > threshold)) {
                report.Line($"Variant without deadlocks: the MILP witness of iteration {iteration} is not confirmed by the phase-1 LP "
                    + $"(Φ {PerHour(phi)}, {status}); stopped.");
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

        report.Line("Variant without deadlocks: not reached in 300 iterations.");
        return null;
    }

    /// <summary>
    /// Runs Stage B (simple states and the Jacobian search), then repeatedly asks the Stage A MILP with the worst-case recipes per second as
    /// caps for a state that cannot be balanced within the threshold with these capacities. Such a state needs more of some recipe than
    /// found so far (its own sized solution exceeds a cap), so it is evaluated by Stage B and the caps are raised. INFEASIBLE proves that
    /// the capacities suffice for every chest state.
    /// </summary>
    private static void CheckCapacities(BenchModel model, BenchmarkSettings settings, Report report) {
        int n = model.chests.Length;
        using StageB search = new(model, [.. Enumerable.Range(0, n)], new bool[n], CheckMode.Residual);
        Stopwatch clock = Stopwatch.StartNew();
        search.RunSimpleStates(2);
        search.RunJacobianSearch(settings.maxSolves);
        TimeSpan stageBTime = clock.Elapsed;
        double[] stageBMax = [.. search.max.Select(x => double.IsNegativeInfinity(x) ? 0 : x)];
        report.Line($"  Stage B on the variant: {search.cornerCount} states in {stageBTime.TotalSeconds:F1} s; deadlocks {search.deadlockCount}; "
            + $"sized below the threshold {search.subThresholdSized}.");

        const double relativeMargin = 1e-3, absoluteMargin = 1e-9;
        static double Cap(double x) => (x * (1 + relativeMargin)) + absoluteMargin;
        double[] caps = [.. stageBMax.Select(Cap)];
        Stopwatch loop = Stopwatch.StartNew();
        TimeSpan budget = settings.milpTime * 3;
        string end = "budget exhausted";
        int iterations = 0;

        while (loop.Elapsed < budget) {
            TimeSpan left = budget - loop.Elapsed;
            StageAResult witness = StageA.Run(model, left < settings.milpTime ? left : settings.milpTime, stopAtFirstWitness: true, caps: caps);

            if (witness.status == Solver.ResultStatus.INFEASIBLE) {
                end = $"PROVEN: the capacities suffice for every state (last MILP {witness.time.TotalSeconds:F3} s, nodes {witness.nodes})";
                break;
            }

            if (double.IsNaN(witness.value)) {
                end = $"not decided: the MILP ended with {witness.status} after {witness.time.TotalSeconds:F1} s";
                break;
            }

            iterations++;
            bool seen = search.checkedImbalance.ContainsKey(new string([.. witness.witness.Select(x => x ? '1' : '0')]));
            double[]? solution = search.Evaluate(witness.witness);

            if (solution == null) {
                report.Line($"    Iteration {iterations}: witness in {witness.time.TotalSeconds:F3} s is a deadlock or failed in Stage B.");
                continue;
            }

            int raised = 0;
            double largest = 0;

            for (int m = 0; m < caps.Length; m++) {
                if (solution[m] > caps[m]) {
                    raised++;
                    largest = Math.Max(largest, caps[m] > 1e-9 ? solution[m] / caps[m] - 1 : double.PositiveInfinity);
                    caps[m] = Cap(solution[m]);
                }
            }

            report.Line($"    Iteration {iterations}: witness in {witness.time.TotalSeconds:F3} s (nodes {witness.nodes}){(seen ? ", ALREADY EVALUATED" : "")}; "
                + $"columns above their cap {raised}, largest relative increase {largest:G3}.");

            if (raised == 0) {
                end = "stopped: a witness did not raise any cap (numerical)";
                break;
            }
        }

        int improved = Enumerable.Range(0, caps.Length).Count(m => search.max[m] > Cap(stageBMax[m]));
        double worst = Enumerable.Range(0, caps.Length).Where(m => stageBMax[m] > 1e-9).Select(m => search.max[m] / stageBMax[m] - 1).DefaultIfEmpty(0).Max();
        report.Line($"  Capacity check: {iterations} witnesses in {loop.Elapsed.TotalSeconds:F1} s; {end}. Columns whose maximum rose above the "
            + $"Stage B result: {improved}; largest relative increase {worst:G3}.");
        ReportAdditiveCapacities(model, search, report);
    }

    /// <summary>
    /// With Min = 0 and nothing else fixed, the sum of the solutions of the states "only chest i at Max" solves every corner (the sum over the
    /// chests at Max) with an imbalance of at most the sum of their Φ, so it is a capacity that is sufficient by construction. Compares it with
    /// the worst case found and the nominal solution, in buildings.
    /// </summary>
    private static void ReportAdditiveCapacities(BenchModel model, StageB search, Report report) {
        int n = model.chests.Length;
        double[]? allMin = search.Evaluate(new bool[n]);

        if (allMin == null || allMin.Any(x => Math.Abs(x) > 1e-9) || model.chests.Any(c => c.min != 0)) {
            report.Line("  Additive capacities: not applicable (the state with all chests at Min is not the zero solution).");
            return;
        }

        double[] additive = new double[model.columnCount];

        for (int i = 0; i < n; i++) {
            if (search.Evaluate([.. Enumerable.Range(0, n).Select(j => j == i)]) is not double[] single) {
                report.Line($"  Additive capacities: the state with only {model.chests[i].name} at Max has no solution.");
                return;
            }

            for (int m = 0; m < additive.Length; m++) {
                additive[m] += single[m];
            }
        }

        double Buildings(Func<int, double> rps) => Enumerable.Range(0, model.columnCount).Sum(m => rps(m) * model.recipeTime[m]);
        double[] found = [.. search.max.Select(x => double.IsNegativeInfinity(x) ? 0 : x)];
        int below = Enumerable.Range(0, model.columnCount).Count(m => additive[m] < found[m] * (1 - 1e-6) - 1e-9);
        int above = Enumerable.Range(0, model.columnCount).Count(m => additive[m] > found[m] * (1 + 1e-6) + 1e-9);
        double[] nominal = search.Evaluate([.. Enumerable.Repeat(true, n)]) ?? new double[model.columnCount];
        report.Line($"  Additive capacities (sum of the single-chest solutions, sufficient by construction): buildings in total {Buildings(m => additive[m]):F1}; "
            + $"worst case found {Buildings(m => found[m]):F1}; nominal (all Max) {Buildings(m => nominal[m]):F1}. Columns where the additive capacity is "
            + $"below the worst case found {below}, above {above}.");
    }
}
