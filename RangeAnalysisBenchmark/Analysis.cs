using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Google.OrTools.LinearSolver;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// Runs and reports the benchmark steps for one page.
/// </summary>
internal static class Analysis {
    public static void Run(BenchModel model, BenchmarkSettings settings, Report report) {
        ReportStatistics(model, report);
        CheckReproduction(model, report);

        if (settings.only == "near-deadlock") {
            NearDeadlock.Run(model, settings, report);
            return;
        }

        if (settings.only == "guarantee") {
            Guarantee.Run(model, settings, report);
            return;
        }

        if (settings.only == "guarantee-milp") {
            GuaranteeMilp.Run(model, settings, report);
            return;
        }

        if (settings.only == "chests") {
            Guarantee.ListChests(model, report);
            return;
        }

        if (settings.only == "simultaneous") {
            Simultaneous.Run(model, settings, report);
            return;
        }

        if (settings.only == "round6") {
            Round6.Run(model, settings, report);
            return;
        }

        if (settings.only is "thresholds" or "thresholds-b") {
            RunThresholdExperiment(model, settings, report);
            return;
        }

        if (settings.only is "round3" or "round4" or "round4b") {
            if (settings.only == "round3") {
                RunWeightExperiment(model, settings, report);
            }

            CompareStageBChecks(model, settings, report);
            return;
        }

        var groups = RunDecomposition(model, settings, report);

        if (settings.only == "decomposition") {
            return;
        }

        RunStageA(model, settings, report);
        RunSubsetComparisons(model, groups, settings, report);
        RunProofScaling(model, settings, report);
        RunStageB(model, settings, report);
    }

    /// <summary>
    /// Stage A with weighted rows (faster proofs in round 1) but a sound proof for the threshold in the units of the links: with weights w,
    /// the smallest unweighted imbalance is at most Φ_w / min(w), so Φ_w ≤ threshold · min(w) for all states proves that no state deadlocks.
    /// Witnesses are judged by their unweighted Φ.
    /// </summary>
    private static void RunWeightExperiment(BenchModel model, BenchmarkSettings settings, Report report) {
        BenchModel weighted = model.Restrict(model.pageName, [.. Enumerable.Range(0, model.columnCount)], new HashSet<int>(Enumerable.Range(0, model.rowCount)),
            scaleRows: true);
        double minimumWeight = Enumerable.Range(0, weighted.rowCount).Where(r => weighted.rowKinds[r] != RowKind.Free).Min(r => weighted.rowScale[r]);
        double weightedThreshold = StageA.threshold * minimumWeight;
        report.Line($"### Stage A with weighted rows: proof threshold Φ_w ≤ {weightedThreshold:G3} (= 1/h × smallest weight {minimumWeight:G3})");
        using Phase1Lp unweighted = new(model);
        Random random = new(settings.seed + 100);

        for (int size = 10; size < model.chests.Length + 10; size += 10) {
            int[] subset = RandomSubset(model, size, random);

            if (size > 20 && subset.Length < model.chests.Length) {
                continue; // Same subsets as the scaling test; only 10, 20 and all chests are measured.
            }

            bool?[] fixedStates = [.. Enumerable.Range(0, model.chests.Length).Select(i => subset.Contains(i) ? (bool?)null : true)];
            StageAResult first = StageA.Run(weighted, settings.milpTime, fixedStates, stopAtFirstWitness: true, minimumPhi: weightedThreshold);
            string firstText = $"first witness {first.status} in {first.time.TotalSeconds:F3} s";

            if (!double.IsNaN(first.value)) {
                unweighted.SetChestAmounts(model.Amounts(first.witness));
                double phi = unweighted.Solve(out _);
                firstText += $" (unweighted Φ = {phi * 3600:G4}/h, {(phi > StageA.threshold ? "a deadlock" : "below the threshold")})";
            }

            StageAResult max = StageA.Run(weighted, settings.milpTime, fixedStates, absoluteGap: weightedThreshold);
            bool proven = max.bound <= weightedThreshold;
            report.Line($"  {subset.Length} chests: {firstText}; max Φ_w {max.value:G4}, bound {max.bound:G4}, {max.status}, "
                + $"{max.time.TotalSeconds:F3} s, nodes {max.nodes} → {(proven ? "PROVEN: no deadlock above 1/h" : "not proven")}.");
        }
    }

    /// <summary>
    /// Round 5: per-type thresholds (items, fluids, energy) combined as Σ_ℓ (s⁺ + s⁻) / θ_ℓ &gt; 1. Checks whether SCIP and GLOP stay correct
    /// when the rows are weighted with 1 / θ of their type: the baseline (unweighted, threshold 1/h), the same thresholds normalised
    /// (weights 3600, threshold 1; mathematically identical), and fluid thresholds 100×, 10000× and 0.01× the item threshold.
    /// Every witness is checked with the phase-1 LP (GLOP), the MILP with brute force on a subset, and the Stage B classification with the
    /// phase-1 LP.
    /// </summary>
    private static void RunThresholdExperiment(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### Round 5: per-type thresholds");
        report.Line($"Constrained rows by type: {string.Join(", ", Enumerable.Range(0, model.rowCount).Where(r => model.rowKinds[r] != RowKind.Free)
            .GroupBy(r => model.rowTypes[r]).Select(g => $"{g.Key} {g.Count()}"))}; chests by type: "
            + string.Join(", ", model.chests.GroupBy(c => model.rowTypes[c.row]).Select(g => $"{g.Key} {g.Count()}")) + ".");

        // Normalised: weights 1 / θ (per second), threshold 1. Relative: weights θ_item / θ, threshold θ_item, so the item rows keep the
        // weight 1 and equal thresholds are exactly the baseline. Both give the same Φ up to the factor 1 / θ_item.
        (string name, double? item, double fluid, double energy, bool normalised)[] configurations = [
            ("baseline: unweighted, threshold 1/h", null, 1, 1, false),
            ("normalised: items 1/h, fluids 1/h, energy 1 MJ/h", 1, 1, 1, true),
            ("normalised, fluids 100/h (ratio 100)", 1, 100, 1, true),
            ("normalised, fluids 10000/h (ratio 10000)", 1, 10000, 1, true),
            ("normalised, fluids 0.01/h (ratio 0.01)", 1, 0.01, 1, true),
            ("relative, fluids 100/h (ratio 100)", 1, 100, 1, false),
            ("relative, fluids 10000/h (ratio 10000)", 1, 10000, 1, false),
            ("relative, fluids 0.01/h (ratio 0.01)", 1, 0.01, 1, false),
        ];

        HashSet<int> allRows = [.. Enumerable.Range(0, model.rowCount)];
        int[] allColumns = [.. Enumerable.Range(0, model.columnCount)];

        for (int configuration = 0; configuration < configurations.Length; configuration++) {
            if (settings.configurations != null && !settings.configurations.Contains(configuration)) {
                continue;
            }

            var (name, item, fluid, energy, normalised) = configurations[configuration];
            BenchModel weighted;

            if (item is double itemPerHour) {
                double reference = normalised ? 3600 : itemPerHour;
                double[] weights = [.. model.rowTypes.Select(t => reference / t switch {
                    LinkType.Fluid => fluid,
                    LinkType.Energy => energy,
                    _ => itemPerHour,
                })];
                weighted = model.Restrict(model.pageName, allColumns, allRows, rowWeights: weights);
                StageA.threshold = normalised ? 1 : itemPerHour / 3600;
            }
            else {
                weighted = model;
                StageA.threshold = settings.thresholdPerHour / 3600;
            }

            double threshold = StageA.threshold;
            report.Line($"#### {name} (deadlock: Φ > {threshold:G4})");

            if (settings.only == "thresholds") {
                RunThresholdStageA(weighted, threshold, settings, report);
            }

            // 5. Stage B with the chosen check (residual + phase 1 + limited LP, dual simplex), checked with the phase-1 LP (primal and dual).
            Glop.extraParameters = "use_dual_simplex:true";
            using StageB search = new(weighted, [.. Enumerable.Range(0, weighted.chests.Length)], new bool[weighted.chests.Length], CheckMode.Residual);
            Stopwatch time = Stopwatch.StartNew();
            search.RunSimpleStates(2);
            TimeSpan simpleTime = time.Elapsed;
            search.RunJacobianSearch(settings.maxSolves);
            time.Stop();
            Glop.extraParameters = "";
            static string Average(TimeSpan total, int count) => count == 0 ? "-" : $"{total.TotalMilliseconds / count:F2} ms";
            report.Line($"Stage B: simple states in {simpleTime.TotalSeconds:F2} s; total {search.cornerCount} states + {search.perturbationSolves} "
                + $"perturbations in {time.Elapsed.TotalSeconds:F2} s; LP solves: normal {search.solveCount} (avg {Average(search.solveTime, search.solveCount)}), "
                + $"phase-1 {search.strictSolves} (avg {Average(search.strictTime, search.strictSolves)}), limited {search.slackSolves} "
                + $"(avg {Average(search.slackTime, search.slackSolves)}); normal solution above the threshold {search.residualFallbacks}; "
                + $"deadlocks {search.deadlockCount}; sized below the threshold {search.subThresholdSized}; "
                + $"not sized {search.infeasibleStates + search.abnormalStates - search.deadlockCount}.");
            VerifyClassificationBothSimplex(weighted, search, threshold, report);
        }

        StageA.threshold = settings.thresholdPerHour / 3600;
    }

    /// <summary>
    /// Round 5, steps 1 to 4 for one configuration: the first witness and the largest Φ on all chests (checked with the phase-1 LP), the
    /// MILP against brute force on a subset, and the proof time on 10 and 20 chests.
    /// </summary>
    private static void RunThresholdStageA(BenchModel weighted, double threshold, BenchmarkSettings settings, Report report) {
        TimeSpan maxTime = TimeSpan.FromSeconds(Math.Min(60, settings.milpTime.TotalSeconds));
        using Phase1Lp phase1 = new(weighted);

        // 1. First witness on all chests, checked with GLOP.
        StageAResult first = StageA.Run(weighted, settings.milpTime, stopAtFirstWitness: true);
        string firstText = $"First witness, all chests: {first.status}, {first.time.TotalSeconds:F3} s, nodes {first.nodes}";

        if (!double.IsNaN(first.value)) {
            phase1.SetChestAmounts(weighted.Amounts(first.witness));
            double phi = phase1.Solve(out var status);
            firstText += $"; MILP Φ {first.value:G5}, phase-1 LP Φ {phi:G5} ({status}) → "
                + (phi > threshold ? "GENUINE deadlock" : "SPURIOUS (below the threshold)");
            report.Line(firstText + ".");
            ReportViolations(weighted, phase1, report);
        }
        else {
            report.Line(firstText + ".");
        }

        // 2. Largest Φ on all chests, within a time limit.
        StageAResult max = StageA.Run(weighted, maxTime);
        string maxText = $"Max Φ, all chests ({maxTime.TotalSeconds:F0} s limit): {max.status}, Φ {max.value:G5}, bound {max.bound:G5}, "
            + $"{max.time.TotalSeconds:F3} s, nodes {max.nodes}";

        if (!double.IsNaN(max.value)) {
            phase1.SetChestAmounts(weighted.Amounts(max.witness));
            double phi = phase1.Solve(out _);
            maxText += $"; phase-1 LP Φ of its witness {phi:G5} (relative difference {Math.Abs(phi - max.value) / Math.Max(1e-12, Math.Abs(phi)):G3})";
        }

        report.Line(maxText + ".");

        // 3. MILP vs brute force on a subset of 10 chests, the others at Max (the same subset for every configuration).
        int[] subset = RandomSubset(weighted, settings.subsetSize, new Random(settings.seed));
        bool[] baseState = [.. weighted.chests.Select(_ => true)];
        bool?[] fixedStates = [.. baseState.Select((x, i) => subset.Contains(i) ? (bool?)null : x)];
        StageAResult milp = StageA.Run(weighted, settings.milpTime, fixedStates);
        StageAResult subsetFirst = StageA.Run(weighted, settings.milpTime, fixedStates, stopAtFirstWitness: true);
        double bruteMax = double.NegativeInfinity;
        int deadlocked = 0, failed = 0;

        for (long mask = 0; mask < 1L << subset.Length; mask++) {
            bool[] state = (bool[])baseState.Clone();

            for (int i = 0; i < subset.Length; i++) {
                state[subset[i]] = (mask & (1L << i)) != 0;
            }

            phase1.SetChestAmounts(weighted.Amounts(state));
            double phi = phase1.Solve(out _);

            if (double.IsNaN(phi)) {
                failed++;
                continue;
            }

            bruteMax = Math.Max(bruteMax, phi);
            deadlocked += phi > threshold ? 1 : 0;
        }

        bool agree = Math.Abs(milp.value - bruteMax) <= 1e-6 * (1 + Math.Abs(bruteMax));
        bool firstAgrees = (subsetFirst.value > threshold) == (deadlocked > 0);
        report.Line($"Subset of {subset.Length} chests: MILP max Φ {milp.value:G6} ({milp.status}, {milp.time.TotalSeconds:F3} s), brute force max Φ "
            + $"{bruteMax:G6} ({deadlocked} deadlocked states, {failed} failed LPs) → {(agree ? "AGREE" : "DISAGREE")}; first witness "
            + $"{subsetFirst.status} → {(firstAgrees ? "AGREES" : "DISAGREES")} on deadlock yes/no.");

        // 4. Proof time on 10 and 20 chests (the subsets of RunProofScaling), the others at Max.
        Random random = new(settings.seed + 100);

        for (int size = 10; size <= 20; size += 10) {
            int[] proofSubset = RandomSubset(weighted, size, random);
            bool?[] proofStates = [.. Enumerable.Range(0, weighted.chests.Length).Select(i => proofSubset.Contains(i) ? (bool?)null : true)];
            StageAResult proof = StageA.Run(weighted, settings.milpTime, proofStates, absoluteGap: threshold);
            bool proven = !double.IsNaN(proof.value) && proof.bound - proof.value <= threshold * 1.001;
            string outcome = proof.value > threshold ? (proven ? "deadlock, max Φ proven" : "deadlock found, max not proven")
                : proven ? "PROVEN: no deadlock" : "no deadlock found, NOT proven";
            report.Line($"Proof, {proofSubset.Length} chests: {outcome}; {proof.status}, Φ {proof.value:G4}, bound {proof.bound:G4}, "
                + $"{proof.time.TotalSeconds:F3} s, nodes {proof.nodes}.");
        }
    }

    /// <summary>
    /// Runs the same Stage B search (simple states, then Jacobian) with each <see cref="CheckMode"/>, with GLOP's default (primal) and the dual
    /// simplex, and compares time and results. The classifications are checked against the exact phase-1 LP afterwards (not timed).
    /// </summary>
    private static void CompareStageBChecks(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### Stage B: deadlock checks compared (simple states + Jacobian, all chests)");
        report.Line($"Penalty per unit of imbalance: {StageB.penaltyFactor:G3} × largest recipe cost ({model.columnCosts.Max(Math.Abs):G3}).");
        int[] all = [.. Enumerable.Range(0, model.chests.Length)];
        Dictionary<string, double[]> maxima = [];
        Dictionary<string, double[]> maxImbalances = [];
        CheckMode[] modes = settings.only == "round4b" ? [CheckMode.StrictLp, CheckMode.Residual]
            : settings.only == "round4"
            ? [CheckMode.None, CheckMode.StrictLp, CheckMode.Residual, CheckMode.ResidualPenalty, CheckMode.Penalty]
            : [CheckMode.None, CheckMode.StrictLp, CheckMode.Residual];
        string[] variants = settings.only == "round4" ? ["", "use_dual_simplex:true"] : settings.only == "round4b" ? ["use_dual_simplex:true"] : [""];

        foreach (string variant in variants) {
            Glop.extraParameters = variant;
            report.Line($"GLOP parameters: {(variant == "" ? "default (primal simplex)" : variant)}");

            foreach (CheckMode mode in modes) {
                using StageB search = new(model, all, new bool[model.chests.Length], mode);
                Stopwatch time = Stopwatch.StartNew();
                search.RunSimpleStates(2);
                TimeSpan simpleTime = time.Elapsed;
                int simpleStates = search.cornerCount;
                search.RunJacobianSearch(settings.maxSolves);
                time.Stop();
                string name = $"{mode}{(variant == "" ? "" : " (dual)")}";
                maxima[name] = search.max;
                maxImbalances[name] = search.maxImbalance;

                static string Average(TimeSpan total, int count) => count == 0 ? "-" : $"{total.TotalMilliseconds / count:F2} ms";
                report.Line($"  {name}: simple states {simpleStates} in {simpleTime.TotalSeconds:F2} s; total {search.cornerCount} states + "
                    + $"{search.perturbationSolves} perturbations in {time.Elapsed.TotalSeconds:F2} s. LP solves: normal {search.solveCount} "
                    + $"(avg {Average(search.solveTime, search.solveCount)}), phase-1 {search.strictSolves} (avg {Average(search.strictTime, search.strictSolves)}), "
                    + $"slack/penalty {search.slackSolves} (avg {Average(search.slackTime, search.slackSolves)}). Deadlocks {search.deadlockCount}; "
                    + $"not sized {search.infeasibleStates + search.abnormalStates - search.deadlockCount}; sized with an imbalance below the threshold "
                    + $"{search.subThresholdSized}; normal solution above the threshold {search.residualFallbacks}; normal LP solved a deadlock {search.relaxedButDeadlocked}.");

                if (mode != CheckMode.None) {
                    VerifyClassification(model, search, report);
                }
            }
        }

        Glop.extraParameters = "";
        string reference = maxima.Keys.First(n => n.StartsWith("StrictLp", StringComparison.Ordinal));

        foreach (string name in maxima.Keys.Where(n => n != reference)) {
            int higher = Enumerable.Range(0, model.columnCount).Count(m => !Matches(maxima[reference][m], maxima[name][m]));
            int[] lower = [.. Enumerable.Range(0, model.columnCount).Where(m => !Matches(maxima[name][m], maxima[reference][m]))];
            int sloppy = lower.Count(m => maxImbalances[reference][m] > StageA.threshold);
            report.Line($"  Worst-case recipes per second, {name} vs {reference}: higher in {higher} columns, lower in {lower.Length} columns; "
                + $"in {sloppy} of the lower columns, the {reference} maximum comes from a solution whose own imbalance is above the threshold.");

            foreach (int m in lower.Take(8)) {
                report.Line($"    {model.columnNames[m]}: {maxima[name][m]:G4} vs {maxima[reference][m]:G4} (imbalance of the {reference} solution "
                    + $"{maxImbalances[reference][m] * 3600:G4}/h; of the {name} solution {maxImbalances[name][m] * 3600:G4}/h)");
            }
        }
    }

    /// <summary>
    /// Checks every classification of <paramref name="search"/> against the phase-1 LP solved with GLOP's primal and with its dual simplex,
    /// and lists the states where the classification differs from either.
    /// </summary>
    private static void VerifyClassificationBothSimplex(BenchModel model, StageB search, double threshold, Report report) {
        using Phase1Lp primal = new(model);
        Glop.extraParameters = "use_dual_simplex:true";
        using Phase1Lp dual = new(model);
        Glop.extraParameters = "";
        int falsePrimal = 0, missedPrimal = 0, falseDual = 0, missedDual = 0, simplexDisagree = 0;
        List<string> examples = [];

        foreach (var (key, imbalance) in search.checkedImbalance) {
            double[] amounts = model.Amounts([.. key.Select(c => c == '1')]);
            primal.SetChestAmounts(amounts);
            dual.SetChestAmounts(amounts);
            double phiPrimal = primal.Solve(out var primalStatus);
            double phiDual = dual.Solve(out var dualStatus);
            bool deadlocked = imbalance > threshold;
            bool wrongPrimal = deadlocked != phiPrimal > threshold, wrongDual = deadlocked != phiDual > threshold;
            falsePrimal += wrongPrimal && deadlocked ? 1 : 0;
            missedPrimal += wrongPrimal && !deadlocked ? 1 : 0;
            falseDual += wrongDual && deadlocked ? 1 : 0;
            missedDual += wrongDual && !deadlocked ? 1 : 0;
            bool disagree = (phiPrimal > threshold) != (phiDual > threshold);
            simplexDisagree += disagree ? 1 : 0;

            if ((wrongPrimal || wrongDual || disagree) && examples.Count < 6) {
                examples.Add($"Stage B {imbalance:G6}, primal {phiPrimal:G6} ({primalStatus}), dual {phiDual:G6} ({dualStatus})");
            }
        }

        report.Line($"    Check of {search.checkedImbalance.Count} classifications: against the primal phase-1 LP false deadlocks {falsePrimal}, missed "
            + $"{missedPrimal}; against the dual phase-1 LP false deadlocks {falseDual}, missed {missedDual}; primal and dual disagree in "
            + $"{simplexDisagree} states.");

        foreach (string example in examples) {
            report.Line("      " + example);
        }
    }

    /// <summary>
    /// Checks every classification of <paramref name="search"/> against the exact phase-1 LP.
    /// </summary>
    private static void VerifyClassification(BenchModel model, StageB search, Report report) {
        using Phase1Lp exact = new(model);
        int wrongDeadlock = 0, missedDeadlock = 0, notSmallest = 0;
        double worstExcess = 0;

        foreach (var (key, imbalance) in search.checkedImbalance) {
            bool[] state = [.. key.Select(c => c == '1')];
            exact.SetChestAmounts(model.Amounts(state));
            double phi = exact.Solve(out _);
            bool deadlocked = phi > StageA.threshold;
            wrongDeadlock += !deadlocked && imbalance > StageA.threshold ? 1 : 0;
            missedDeadlock += deadlocked && imbalance <= StageA.threshold ? 1 : 0;

            // 1e-7 per second, in the units of Φ (weights 3600 with the normalised thresholds of round 5).
            if (imbalance > phi + (1e-7 * Math.Max(1, StageA.threshold * 3600))) {
                notSmallest++;
                worstExcess = Math.Max(worstExcess, imbalance - phi);
            }
        }

        report.Line($"    Check of {search.checkedImbalance.Count} classifications against the exact phase-1 LP: false deadlocks {wrongDeadlock}, "
            + $"missed deadlocks {missedDeadlock}; imbalance above the smallest possible in {notSmallest} states (largest excess {(StageA.threshold < 1 ? $"{worstExcess * 3600:G3}/h" : $"{worstExcess:G3} in units of the threshold")}).");
    }

    /// <summary>
    /// Reports the naive and the fine split into independent groups (see <see cref="Decomposition"/>), and runs Stage A on each fine group.
    /// Returns the fine groups as separate models.
    /// </summary>
    private static List<BenchModel> RunDecomposition(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### Independent groups of chests");
        Stopwatch time = Stopwatch.StartNew();
        List<Group> naive = Decomposition.Groups(model, new HashSet<int>());
        List<int> decoupling = Decomposition.DecouplingRows(model);
        HashSet<int> removed = [.. decoupling];
        List<Group> fine = Decomposition.Groups(model, removed);
        time.Stop();

        static string Sizes(List<Group> groups) => string.Join(", ", groups.Select(g => g.chests.Length));
        int inGroups = fine.Sum(g => g.chests.Length);
        report.Line($"Computed in {time.Elapsed.TotalMilliseconds:F1} ms.");
        report.Line($"Naive split (any shared link connects): {naive.Count} groups, chests per group: [{Sizes(naive)}].");
        report.Line($"Decoupling links: {decoupling.Count} of {model.rowKinds.Count(k => k != RowKind.Free)} constrained links: "
            + $"[{string.Join(", ", decoupling.Select(r => model.rowNames[r]))}].");
        var reasons = Decomposition.Reasons(model, removed);
        report.Line("Why the other links couple: " + string.Join("; ", reasons.GroupBy(r => r.Value).OrderByDescending(g => g.Count())
            .Select(g => $"{g.Key}: {g.Count()} (e.g. {string.Join(", ", g.Take(5).Select(r => model.rowNames[r.Key]))})")));

        // Which by-products couple the most links: for each link, the other linked products of its producers.
        Dictionary<int, int> byProducts = [];

        foreach (var (row, _) in reasons.Where(r => r.Value.StartsWith("a producer has", StringComparison.Ordinal))) {
            HashSet<int> others = [.. Enumerable.Range(0, model.columnCount)
                .Where(c => model.columnEntries[c].Any(e => e.row == row && e.amount > 0))
                .SelectMany(c => model.columnEntries[c].Where(e => e.amount > 0 && e.row != row && model.rowKinds[e.row] != RowKind.Free).Select(e => e.row))];

            foreach (int other in others) {
                byProducts[other] = byProducts.GetValueOrDefault(other) + 1;
            }
        }

        report.Line("By-products that couple the most links: " + string.Join(", ", byProducts.OrderByDescending(x => x.Value).Take(10)
            .Select(x => $"{model.rowNames[x.Key]} ({x.Value})")));

        foreach (var (row, reason) in reasons.Where(r => model.rowNames[r.Key].StartsWith("electricity", StringComparison.Ordinal))) {
            report.Line($"  {model.rowNames[row]}: {reason}.");
        }
        report.Line($"Fine split (without the decoupling links): {fine.Count} groups, chests per group: [{Sizes(fine)}]; "
            + $"{model.chests.Length - inGroups} chests can never take part in a deadlock: "
            + $"[{string.Join(", ", Enumerable.Range(0, model.chests.Length).Where(i => !fine.Any(g => g.chests.Contains(i))).Select(i => model.chests[i].name))}].");

        List<BenchModel> models = [];
        TimeSpan firstTotal = TimeSpan.Zero, proofTotal = TimeSpan.Zero;
        bool allProven = true;
        int deadlockedGroups = 0;

        for (int g = 0; g < fine.Count && settings.only != "decomposition"; g++) {
            Group group = fine[g];
            BenchModel groupModel = model.Restrict($"group {g + 1}", group.columns, group.rows);
            models.Add(groupModel);
            StageAResult first = StageA.Run(groupModel, settings.milpTime, stopAtFirstWitness: true);
            StageAResult proof = StageA.Run(groupModel, settings.milpTime, absoluteGap: StageA.threshold);
            bool proven = !double.IsNaN(proof.value) && proof.bound - proof.value <= StageA.threshold * 1.001;
            bool deadlock = proof.value > StageA.threshold || first.value > StageA.threshold;
            firstTotal += first.time;
            proofTotal += proof.time;
            allProven &= proven;
            deadlockedGroups += deadlock ? 1 : 0;
            report.Line($"  Group {g + 1}: {group.chests.Length} chests, {group.columns.Length} recipes, {group.rows.Count} links. "
                + $"First witness: {first.status} in {first.time.TotalSeconds:F3} s. Max Φ: {proof.value:G4} (bound {proof.bound:G4}, {proof.status}) "
                + $"in {proof.time.TotalSeconds:F3} s → {(deadlock ? "DEADLOCK" : proven ? "proven: no deadlock" : "not proven")}. "
                + $"Chests: [{string.Join(", ", group.chests.Select(i => model.chests[i].name))}]");
        }

        report.Line($"Groups total: first witness {firstTotal.TotalSeconds:F3} s, max Φ / proof {proofTotal.TotalSeconds:F3} s; "
            + $"{deadlockedGroups} groups deadlock; all groups decided: {allProven}.");

        return models;
    }

    /// <summary>
    /// Measures how the time of Stage A (maximising Φ, stopped at an absolute gap of ε) grows with the number of chests: random subsets of
    /// 10, 20, 30, ... chests, the other chests fixed at Max.
    /// </summary>
    private static void RunProofScaling(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### Stage A scaling (maximise Φ, stop at absolute gap ε; other chests at Max)");
        Random random = new(settings.seed + 100);

        for (int size = 10; size < model.chests.Length + 10; size += 10) {
            int[] subset = RandomSubset(model, size, random);
            bool?[] fixedStates = [.. Enumerable.Range(0, model.chests.Length).Select(i => subset.Contains(i) ? (bool?)null : true)];
            StageAResult result = StageA.Run(model, settings.milpTime, fixedStates, absoluteGap: StageA.threshold);
            bool proven = !double.IsNaN(result.value) && result.bound - result.value <= StageA.threshold * 1.001;
            string outcome = result.value > StageA.threshold ? (proven ? "deadlock, max Φ proven" : "deadlock found, max not proven")
                : proven ? "PROVEN: no deadlock" : "no deadlock found, NOT proven";
            report.Line($"  {subset.Length} chests: {outcome}; status {result.status}, Φ = {result.value:G4}, bound = {result.bound:G4}, "
                + $"time {result.time.TotalSeconds:F3} s, nodes {result.nodes}.");
        }
    }

    private static bool Matches(double found, double reference) => found >= reference - (1e-6 * (1 + Math.Abs(reference)));

    private static string Chests(BenchModel model, bool[] state, bool full)
        => string.Join(", ", model.chests.Where((_, i) => state[i] == full).Select(c => c.name));

    private static void ReportStatistics(BenchModel model, Report report) {
        report.Line("### Sheet");
        int constrained = model.rowKinds.Count(k => k != RowKind.Free);
        int nonZeros = model.columnEntries.Sum(e => e.Length);
        int fixedColumns = Enumerable.Range(0, model.columnCount).Count(model.IsFixed);
        var magnitudes = model.columnEntries.SelectMany(e => e).Select(e => Math.Abs(e.amount)).ToList();
        report.Line($"Columns (recipes): {model.columnCount}, fixed buildings: {fixedColumns}; rows (links): {model.rowCount}, constrained: {constrained} "
            + $"(= {model.rowKinds.Count(k => k == RowKind.Equal)}, ≥ {model.rowKinds.Count(k => k == RowKind.AtLeast)}, "
            + $"≤ {model.rowKinds.Count(k => k == RowKind.AtMost)}); non-zeros: {nonZeros}.");
        report.Line($"Chests (desired products of the root table): {model.chests.Length}; excluded (free row): {model.excludedChests.Length} "
            + $"{(model.excludedChests.Length > 0 ? "[" + string.Join(", ", model.excludedChests) + "]" : "")}; "
            + $"nested links with an amount (kept constant): {model.nestedLinksWithAmount}.");
        report.Line($"Chest kinds: {string.Join(", ", model.chests.GroupBy(c => c.kind).Select(g => $"{g.Key} {g.Count()}"))}; "
            + $"Max from {model.chests.Min(c => c.max):G4} to {model.chests.Max(c => c.max):G4}.");

        if (magnitudes.Count > 0) {
            double[] rowRatios = new double[model.rowCount];
            double[] rowMinimum = Enumerable.Repeat(double.PositiveInfinity, model.rowCount).ToArray();
            double[] rowMaximum = new double[model.rowCount];

            foreach (var (row, amount) in model.columnEntries.SelectMany(e => e)) {
                rowMinimum[row] = Math.Min(rowMinimum[row], Math.Abs(amount));
                rowMaximum[row] = Math.Max(rowMaximum[row], Math.Abs(amount));
            }

            for (int row = 0; row < model.rowCount; row++) {
                rowRatios[row] = rowMaximum[row] > 0 ? rowMaximum[row] / rowMinimum[row] : 1;
            }

            report.Line($"|coefficient| from {magnitudes.Min():G3} to {magnitudes.Max():G3} (ratio {magnitudes.Max() / magnitudes.Min():G3}); "
                + $"largest ratio within one row: {rowRatios.Max():G3} ({model.rowNames[Array.IndexOf(rowRatios, rowRatios.Max())]}); "
                + $"rows with ratio > 1e3: {rowRatios.Count(r => r > 1e3)}.");
        }
    }

    /// <summary>
    /// Checks that the benchmark's copy of the problem gives the same solution as the normal Yafc solve, and the same unlinked flows.
    /// </summary>
    private static void CheckReproduction(BenchModel model, Report report) {
        report.Line("### Reproduction of the normal solve (all chests at Max)");
        using StateLp lp = new(model, withCosts: true, yafcParameters: true);
        lp.SetChestAmounts(model.Amounts([.. model.chests.Select(_ => true)]));
        double[]? solution = lp.Solve(out var status);

        if (solution == null) {
            report.Line($"Status {status}: no solution. The checks below are not meaningful.");
            return;
        }

        double worst = 0;
        int compared = 0;

        for (int i = 0; i < solution.Length; i++) {
            if (!double.IsNaN(model.nominalRecipesPerSecond[i])) {
                compared++;
                worst = Math.Max(worst, Math.Abs(solution[i] - model.nominalRecipesPerSecond[i]) / (1e-9 + Math.Abs(model.nominalRecipesPerSecond[i])));
            }
        }

        report.Line($"Status {status}, solve {lp.solveTime.TotalMilliseconds:F1} ms. Recipes per second vs the normal solve: {compared} columns, "
            + $"largest relative difference {worst:G3}.");

        double[] flow = new double[model.goodsNames.Length];

        for (int column = 0; column < solution.Length; column++) {
            foreach (var (goods, amount) in model.columnFlows[column]) {
                flow[goods] += amount * solution[column];
            }
        }

        double worstFlow = model.nominalUnlinkedFlow.Select(f => Math.Abs(flow[f.goods] - f.amount) / (1e-6 + Math.Abs(f.amount))).DefaultIfEmpty().Max();
        report.Line($"Unlinked goods flows vs the root table summary: {model.nominalUnlinkedFlow.Length} goods, largest relative difference {worstFlow:G3}.");
    }

    private static void RunStageA(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### Stage A: deadlock MILP (SCIP), all chests");
        StageAResult result = StageA.Run(model, settings.milpTime);
        report.Line($"Status {result.status}, max Φ = {result.value:G6}, bound = {result.bound:G6}, time {result.time.TotalSeconds:F3} s, "
            + $"nodes {result.nodes}.");

        if (double.IsNaN(result.value)) {
            return;
        }

        bool deadlock = result.value > StageA.threshold;
        bool proven = result.status == Solver.ResultStatus.OPTIMAL;
        report.Line(deadlock ? "Result: DEADLOCK found (counter-example below)."
            : proven ? "Result: proven that no chest state deadlocks." : "Result: no deadlock found, NOT proven (time limit).");

        if (!deadlock) {
            return;
        }

        report.Line($"Witness, chests at Max: [{Chests(model, result.witness, true)}]");
        report.Line($"Witness, chests at Min: [{Chests(model, result.witness, false)}]");
        report.Line("Involved rows (largest |u| first): " + string.Join(", ", result.involvedRows
            .OrderByDescending(r => Math.Abs(r.u)).Take(15).Select(r => $"{model.rowNames[r.row]} ({r.u:G3}, {model.rowKinds[r.row]})"))
            + (result.involvedRows.Count > 15 ? $", … ({result.involvedRows.Count} rows)" : ""));

        double[] amounts = model.Amounts(result.witness);
        using Phase1Lp phase1 = new(model);
        phase1.SetChestAmounts(amounts);
        double phi = phase1.Solve(out var phase1Status);
        using StateLp strict = new(model, withCosts: false, yafcParameters: false);
        strict.SetChestAmounts(amounts);
        _ = strict.Solve(out var strictStatus);
        using StateLp yafc = new(model, withCosts: true, yafcParameters: true);
        yafc.SetChestAmounts(amounts);
        _ = yafc.Solve(out var yafcStatus);
        report.Line($"Verification of the witness: phase-1 LP Φ = {phi:G6} ({phase1Status}); feasibility LP with strict tolerances: {strictStatus}; "
            + $"normal Yafc LP (relaxed tolerance): {yafcStatus}.");
        ReportViolations(model, phase1, report);

        StageAResult first = StageA.Run(model, settings.milpTime, stopAtFirstWitness: true);
        report.Line($"Variant \"stop at the first state with Φ ≥ ε\": status {first.status}, Φ = {first.value:G6}, time {first.time.TotalSeconds:F3} s, "
            + $"nodes {first.nodes}.");

        if (!double.IsNaN(first.value)) {
            phase1.SetChestAmounts(model.Amounts(first.witness));
            report.Line($"  Its witness: phase-1 Φ = {phase1.Solve(out _):G6}; chests at Max: [{Chests(model, first.witness, true)}]");
            ReportViolations(model, phase1, report);
        }

        // This sheet deadlocks, so measure the proof on a threshold that no state reaches.
        double above = 1.5 * result.value;
        StageAResult proof = StageA.Run(model, settings.milpTime, stopAtFirstWitness: true, minimumPhi: above);
        report.Line($"Proof that no state reaches Φ ≥ {above:G4} (1.5 × max Φ): status {proof.status} (INFEASIBLE = proven), "
            + $"time {proof.time.TotalSeconds:F3} s, nodes {proof.nodes}.");
    }

    /// <summary>
    /// Reports the links that cannot be balanced in the state of the last phase-1 solve: what a deadlock banner could show.
    /// </summary>
    internal static void ReportViolations(BenchModel model, Phase1Lp phase1, Report report) {
        var violations = phase1.Violations();
        report.Line($"  Unbalanced links in the phase-1 solution ({violations.Count}): " + string.Join(", ", violations
            .OrderByDescending(v => Math.Abs(v.violation) * model.rowScale[v.row]).Take(10)
            .Select(v => $"{model.rowNames[v.row]} {(v.violation > 0 ? "surplus" : "shortage")} {Math.Abs(v.violation):G4}/s")));
    }

    internal static int[] RandomSubset(BenchModel model, int size, Random random)
        => [.. Enumerable.Range(0, model.chests.Length).OrderBy(_ => random.Next()).Take(Math.Min(size, model.chests.Length)).Order()];

    /// <summary>
    /// Compares both stages with brute force over all corners of a random subset of chests, the other chests fixed (the first subset at Max,
    /// the others at random states).
    /// </summary>
    private static void RunSubsetComparisons(BenchModel model, List<BenchModel> groups, BenchmarkSettings settings, Report report) {
        Random random = new(settings.seed);

        for (int s = 0; s < settings.subsets; s++) {
            int[] subset = RandomSubset(model, settings.subsetSize, random);
            bool[] baseState = [.. model.chests.Select(_ => s == 0 || random.Next(2) == 1)];
            bool?[] fixedStates = [.. baseState.Select((x, i) => subset.Contains(i) ? (bool?)null : x)];
            report.Line($"### Subset {s + 1}: {subset.Length} chests searched [{string.Join(", ", subset.Select(i => model.chests[i].name))}], "
                + $"others {(s == 0 ? "at Max" : "random")}");

            // Stage A vs brute force over Φ.
            StageAResult milp = StageA.Run(model, settings.milpTime, fixedStates);
            using Phase1Lp phase1 = new(model);
            Phase1Lp[] groupPhase1 = [.. groups.Select(g => new Phase1Lp(g))];
            Stopwatch bruteTime = Stopwatch.StartNew();
            double bruteMax = double.NegativeInfinity, worstGroupDifference = 0;
            int infeasible = 0, failed = 0, groupMismatches = 0;

            for (long mask = 0; mask < 1L << subset.Length; mask++) {
                bool[] state = (bool[])baseState.Clone();

                for (int i = 0; i < subset.Length; i++) {
                    state[subset[i]] = (mask & (1L << i)) != 0;
                }

                phase1.SetChestAmounts(model.Amounts(state));
                double phi = phase1.Solve(out _);

                if (double.IsNaN(phi)) {
                    failed++;
                    continue;
                }

                bruteMax = Math.Max(bruteMax, phi);
                infeasible += phi > StageA.threshold ? 1 : 0;

                // The decomposition claims Φ = the sum of the groups' Φ.
                double sum = 0;

                for (int g = 0; g < groups.Count; g++) {
                    groupPhase1[g].SetChestAmounts(groups[g].Amounts([.. groups[g].originalChests!.Select(i => state[i])]));
                    sum += groupPhase1[g].Solve(out _);
                }

                double difference = Math.Abs(sum - phi);
                worstGroupDifference = Math.Max(worstGroupDifference, difference);
                groupMismatches += difference > 1e-7 * (1 + phi) ? 1 : 0;
            }

            bruteTime.Stop();

            foreach (var lp in groupPhase1) {
                lp.Dispose();
            }

            report.Line($"Decomposition check: Φ of the whole sheet vs the sum over the {groups.Count} groups: {groupMismatches} of {1L << subset.Length} "
                + $"states differ (largest difference {worstGroupDifference:G3}).");
            bool agree = Math.Abs(milp.value - bruteMax) <= 1e-6 * (1 + Math.Abs(bruteMax));
            StageAResult first = StageA.Run(model, settings.milpTime, fixedStates, stopAtFirstWitness: true);
            bool firstAgrees = (first.value > StageA.threshold) == (infeasible > 0);
            report.Line($"Stage A: MILP max Φ = {milp.value:G6} ({milp.status}, {milp.time.TotalSeconds:F3} s); brute force max Φ = {bruteMax:G6} "
                + $"({1L << subset.Length} LPs, {bruteTime.Elapsed.TotalSeconds:F1} s, {infeasible} deadlocked states, {failed} failed LPs). "
                + (agree ? "AGREE" : "DISAGREE") + $". First-witness variant: {first.status}, {first.time.TotalSeconds:F3} s, "
                + (firstAgrees ? "AGREES on deadlock yes/no" : "DISAGREES on deadlock yes/no"));

            // Stage B vs brute force over the largest recipes per second.
            using StageB brute = new(model, subset, baseState, CheckMode.StrictLp);
            brute.RunBruteForce();
            using StageB search = new(model, subset, baseState, CheckMode.StrictLp);
            search.RunSeeds();
            double[] seedMax = (double[])search.max.Clone();
            int seedSolves = search.solveCount;
            search.RunJacobianSearch(settings.maxSolves);
            ReportCoverage(model, brute, seedMax, seedSolves, search, report);
        }
    }

    private static void ReportCoverage(BenchModel model, StageB brute, double[] seedMax, int seedSolves, StageB search, Report report) {
        int columns = 0, seedsCorrect = 0, searchCorrect = 0, searchHigher = 0;
        double worstShortfall = 0;
        int worstColumn = -1;

        for (int m = 0; m < model.columnCount; m++) {
            if (double.IsNegativeInfinity(brute.max[m]) || brute.max[m] <= 1e-9) {
                continue;
            }

            columns++;
            seedsCorrect += Matches(seedMax[m], brute.max[m]) ? 1 : 0;

            if (Matches(search.max[m], brute.max[m])) {
                searchCorrect++;
            }
            else {
                double shortfall = 1 - (search.max[m] / brute.max[m]);

                if (shortfall > worstShortfall) {
                    worstShortfall = shortfall;
                    worstColumn = m;
                }
            }

            // Different warm starts can return different optimal solutions of the same LP.
            searchHigher += search.max[m] > brute.max[m] + (1e-6 * (1 + brute.max[m])) ? 1 : 0;
        }

        report.Line($"Stage B: {columns} columns with a non-zero maximum. Seeds: {seedsCorrect}/{columns} correct ({seedSolves} solves); "
            + $"seeds + Jacobian: {searchCorrect}/{columns} correct ({search.solveCount} solves, of which {search.perturbationSolves} perturbations; "
            + $"{search.cornerCount} corners) vs brute force {brute.solveCount} solves.");
        report.Line($"  Brute force: {brute.infeasibleStates} infeasible and {brute.abnormalStates} abnormal states "
            + $"(solved by the relaxed LP although deadlocked: {brute.relaxedButDeadlocked}; called infeasible although feasible: {brute.infeasibleButFeasible}; "
            + $"abnormal although feasible: {brute.abnormalButFeasible}); average LP {brute.solveTime.TotalMilliseconds / Math.Max(1, brute.solveCount):F2} ms. "
            + (worstColumn >= 0 ? $"Worst miss: {model.columnNames[worstColumn]} {search.max[worstColumn]:G4} instead of {brute.max[worstColumn]:G4} ({worstShortfall:P1} lower). " : "")
            + (searchHigher > 0 ? $"Search above brute force (alternative LP optima): {searchHigher} columns." : ""));
    }

    private static void RunStageB(BenchModel model, BenchmarkSettings settings, Report report) {
        report.Line("### Stage B: worst-case sizing, all chests");
        int[] all = [.. Enumerable.Range(0, model.chests.Length)];
        bool[] baseState = new bool[model.chests.Length];
        using StageB search = new(model, all, baseState, CheckMode.StrictLp);
        Stopwatch time = Stopwatch.StartNew();
        search.RunSimpleStates(2);
        TimeSpan seedTime = time.Elapsed;
        double[] seedMax = (double[])search.max.Clone();
        int seedSolves = search.solveCount;
        int simpleDeadlocks = search.deadlockCount;
        search.RunJacobianSearch(settings.maxSolves);
        time.Stop();

        int improved = Enumerable.Range(0, model.columnCount).Count(m => !Matches(seedMax[m], search.max[m]));
        report.Line($"Simple states (at most 2 chests differ from all Max / all Min): {seedSolves} states in {seedTime.TotalSeconds:F2} s "
            + $"(with the strict check), {simpleDeadlocks} of them deadlock.");

        if (search.firstDeadlock is var (foundAt, foundAfter, foundState, foundPhi)) {
            report.Line($"Stage B's first deadlock: after {foundAt.TotalSeconds:F3} s and {foundAfter} LP solves, Φ = {foundPhi:G4}, "
                + $"chests at Max: [{Chests(model, foundState, true)}]. Deadlocks met by Stage B in total: {search.deadlockCount}.");
        }

        report.Line($"Simple states + Jacobian: {search.solveCount} solves "
            + $"({search.perturbationSolves} perturbations, {search.cornerCount} corners) in {time.Elapsed.TotalSeconds:F2} s, "
            + $"average LP {search.solveTime.TotalMilliseconds / Math.Max(1, search.solveCount):F2} ms"
            + (search.solveCount >= settings.maxSolves ? " (STOPPED at the solve budget)" : "") + ".");
        report.Line($"Columns whose maximum the Jacobian search raised above the simple states: {improved}. "
            + $"Infeasible states met: {search.infeasibleStates}, abnormal: {search.abnormalStates}; solved by the relaxed Yafc LP although "
            + $"deadlocked: {search.relaxedButDeadlocked}; called infeasible although feasible: {search.infeasibleButFeasible}; abnormal although "
            + $"feasible: {search.abnormalButFeasible}. (Times include only the Yafc LP, not the strict check.)");

        // Random corners as an independent check of the search.
        using StageB random = new(model, all, baseState, CheckMode.StrictLp);
        random.RunRandom(settings.randomCorners, new Random(settings.seed));
        int beaten = Enumerable.Range(0, model.columnCount).Count(m => !Matches(search.max[m], random.max[m]));
        report.Line($"Random corners: {random.cornerCount} distinct, {random.infeasibleStates} infeasible, {random.abnormalStates} abnormal; "
            + $"columns where a random corner beats the search: {beaten}.");

        // Worst case vs nominal building counts.
        report.Line("Largest worst-case / nominal building ratios (buildings = recipes per second × recipe time):");

        foreach (int m in Enumerable.Range(0, model.columnCount)
            .Where(m => !double.IsNaN(model.nominalRecipesPerSecond[m]) && search.max[m] > 1e-9)
            .OrderByDescending(m => search.max[m] / Math.Max(1e-12, model.nominalRecipesPerSecond[m]))
            .Take(10)) {

            double nominal = model.nominalRecipesPerSecond[m] * model.recipeTime[m];
            double worst = search.max[m] * model.recipeTime[m];
            report.Line($"  {model.columnNames[m]}: nominal {nominal:G4}, worst case found {worst:G4}"
                + (nominal > 1e-12 ? $" (×{worst / nominal:G3})" : " (unused in the nominal solution)"));
        }

        int abovenominal = Enumerable.Range(0, model.columnCount).Count(m => !double.IsNaN(model.nominalRecipesPerSecond[m])
            && search.max[m] > model.nominalRecipesPerSecond[m] + (1e-6 * (1 + model.nominalRecipesPerSecond[m])));
        report.Line($"Columns whose worst case is above the nominal solution: {abovenominal} of {model.columnCount}.");

        var unlinked = Enumerable.Range(0, model.goodsNames.Length)
            .Where(g => !model.linkedGoods[g] && !double.IsInfinity(search.flowRange[g].min))
            .OrderByDescending(g => Math.Max(Math.Abs(search.flowRange[g].min), Math.Abs(search.flowRange[g].max)))
            .ToList();
        report.Line($"Flow ranges of the {unlinked.Count} goods without a link (raw inputs < 0, surplus > 0), the largest 15 "
            + "(net production − consumption of the page, over the evaluated corners):");

        foreach (int g in unlinked.Take(15)) {
            report.Line($"  {model.goodsNames[g]}: {search.flowRange[g].min:G4} … {search.flowRange[g].max:G4} "
                + $"(nominal {model.nominalUnlinkedFlow.FirstOrDefault(f => f.goods == g).amount:G4})");
        }

        foreach (int g in Enumerable.Range(0, model.goodsNames.Length).Where(g => model.goodsNames[g].Contains("electricity", StringComparison.OrdinalIgnoreCase))) {
            report.Line($"Electricity ({model.goodsNames[g]}, {(model.linkedGoods[g] ? "linked" : "not linked")}): net {search.flowRange[g].min:G4} … "
                + $"{search.flowRange[g].max:G4}, total production {search.productionRange[g].min:G4} … {search.productionRange[g].max:G4} (MW).");
        }
    }
}
