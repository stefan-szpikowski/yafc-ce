using System;
using System.Linq;
using System.Threading;
using Google.OrTools.LinearSolver;
using Xunit;

namespace Yafc.Model.Tests.Model;

public class DeadlockProverTests {
    private const double Threshold = 1e-3;

    /// <summary>
    /// Recipe A makes the product A and the by-product W; recipe B makes the product B from W (or from nothing). When chest B is full and
    /// chest A requests, nothing consumes W, unless there is a void recipe for it.
    /// </summary>
    private static RangeModel WasteConsumer(double? voidLimit = null) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(0, 1);
        int waste = builder.Row();
        builder.Column((a, 1), (waste, 1));
        builder.Column((b, 1), (waste, -1));
        builder.Column((b, 1)); // B can also be made without W, so B never starves.

        if (voidLimit is double limit) {
            builder.Column(limit, (waste, -1));
        }

        return builder.Build(Threshold);
    }

    [Fact]
    public void WasteConsumer_FindsTheDeadlockWithAMinimalWitness() {
        RangeModel model = WasteConsumer();

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(StageAStatus.Deadlock, result.status);
        Assert.Equal([true, false], result.witness!.ToArray());
        RangeRowImbalance imbalance = Assert.Single(Phase1Lp.Imbalances(model, result.witnessSolution!));
        Assert.Equal(2, imbalance.row);
        Assert.Equal(1, imbalance.amount, 6); // A surplus of W.
    }

    [Fact]
    public void Starvation_IsADeadlock() {
        // Recipe B needs W, which only recipe A makes. When chest A is full and chest B requests, nothing supplies W.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 2);
        int b = builder.Chest(0, 1);
        int w = builder.Row();
        builder.Column((a, 1), (w, 0.5));
        builder.Column((b, 1), (w, -1));
        builder.Column((w, -1)); // A void: the surplus of W is not a problem.
        RangeModel model = builder.Build(Threshold);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(StageAStatus.Deadlock, result.status);
        Assert.Equal([false, true], result.witness!.ToArray());
        RangeRowImbalance imbalance = Phase1Lp.Imbalances(model, result.witnessSolution!)[0];
        Assert.Equal(w, imbalance.row);
        Assert.Equal(-1, imbalance.amount, 6); // A shortage of W.
    }

    // The single chests do not cover a column with a limit (the homogeneous copy drops it), so a sheet without a deadlock is not proven.
    [Theory]
    [InlineData(2, false)] // The void can take all the waste.
    [InlineData(0.5, true)]
    public void CappedVoid_IsADeadlockOnlyIfTheLimitIsTooSmall(double limit, bool deadlock) {
        RangeModel model = WasteConsumer(limit);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(deadlock ? StageAStatus.Deadlock : StageAStatus.NotProven, result.status);
    }

    [Theory]
    [InlineData(0.5, false)] // An imbalance of half the threshold is not a deadlock,
    [InlineData(2, true)] // twice the threshold is.
    public void Threshold_SeparatesSmallImbalancesFromDeadlocks(double imbalanceInThresholds, bool deadlock) {
        RangeModel model = WasteConsumer(1 - (imbalanceInThresholds * Threshold));

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(deadlock ? StageAStatus.Deadlock : StageAStatus.NotProven, result.status);
    }

    [Theory]
    [InlineData(1e-12)]
    [InlineData(1e-9)]
    [InlineData(1)]
    [InlineData(1e9)]
    public void WasteConsumer_IsDecidedAtAnyScale(double scale) {
        // GLOP's tolerances are absolute, so the LPs solve for scaled rates (RangeModel.solverFactor); the threshold is relative to the amounts.
        static RangeModel Build(double scale, bool withVoid) {
            RangeModelBuilder builder = new();
            int a = builder.Chest(0, scale);
            int b = builder.Chest(0, scale);
            int waste = builder.Row();
            builder.Column((a, 1), (waste, 1));
            builder.Column((b, 1), (waste, -1));
            builder.Column((b, 1));

            if (withVoid) {
                builder.Column((waste, -1));
            }

            return builder.Build(RangeModel.NoiseShare * 2 * scale);
        }

        RangeModel model = Build(scale, withVoid: false);
        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(StageAStatus.Deadlock, result.status);
        Assert.Equal([true, false], result.witness!.ToArray());
        Assert.Equal(scale, Assert.Single(Phase1Lp.Imbalances(model, result.witnessSolution!)).amount, scale * 1e-6);
        Assert.Equal(StageAStatus.Proven, RangeModelBuilder.RunStageA(Build(scale, withVoid: true)).status);
    }

    [Fact]
    public void LimitedProducer_WithAllChestsFull_IsNotADeadlock() {
        // A row with fixed buildings is a limit in the range analysis mode: with all chests full, its machines stand still. The single chests do
        // not cover the limit, so this is not proven.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        builder.Column(1, (a, 1));
        RangeModel model = builder.Build(Threshold);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(StageAStatus.NotProven, result.status);
    }

    [Fact]
    public void HomogeneousSheetWithBalancedSingleChests_IsProvenByTheBound() {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(0, 2);
        int w = builder.Row();
        builder.Column((a, 1), (w, -1));
        builder.Column((b, 1), (w, -2));
        builder.Column((w, 1));
        RangeModel model = builder.Build(Threshold);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.True(model.isHomogeneous);
        Assert.Equal(StageAStatus.Proven, result.status);
        Assert.True(result.bound <= 1e-9);
    }

    /// <summary>
    /// Chests A and B with Max 1/s each need one X per item; a fixed row makes at most <paramref name="supply"/> X/s (a deadlock that
    /// exists only when every chest is at its maximum disappears below a full-load speed of 100%; a chest is at its maximum only while the other
    /// chest is full).
    /// </summary>
    [Theory]
    [InlineData(1.5, 1, true, false)] // Both at 1/s need 2 X/s.
    [InlineData(1.5, 0.5, false, false)] // Both at 0.5/s need 1 X/s, one alone at 1/s needs 1 X/s.
    [InlineData(1.5, 0.7, false, false)] // Both at 0.7/s need 1.4 X/s; one at 1/s and the other at 0.7/s (1.7 X/s) is not a scenario.
    [InlineData(0.9, 0.4, true, true)] // Both at 0.4/s need 0.8 X/s, but one alone at 1/s needs 1 X/s.
    public void LimitedSupply_DeadlocksOnlyInTheScenarios(double supply, double share, bool deadlock, bool chestAtMax) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, fullLoad: share);
        int b = builder.Chest(0, 1, fullLoad: share);
        int x = builder.Row();
        builder.Column(supply, (x, 1));
        builder.Column((a, 1), (x, -1));
        builder.Column((b, 1), (x, -1));
        RangeModel model = builder.Build(Threshold);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        if (deadlock) {
            Assert.Equal(StageAStatus.Deadlock, result.status);
            Assert.Equal(chestAtMax ? 1 : 2, result.witness!.requestingCount);
            Assert.Equal(chestAtMax, result.witness.atMax >= 0);
            AssertMinimalWitness(model, result);
        }
        else {
            // The single chests do not cover the limit of the fixed row, so there is no proof.
            Assert.Equal(StageAStatus.NotProven, result.status);
        }
    }

    /// <summary>
    /// Only chest A alone at its maximum (1/s) deadlocks. If its LP fails, no deadlock is found, but the result must not be "proven"
    /// (a failed LP never means "no deadlock").
    /// </summary>
    /// <param name="homogeneous">A homogeneous model: A needs X, which only B makes, and A has a full-load speed of 0, so it needs X only alone
    /// at its maximum. Or a general one: A (Max 1/s) and B (Max 0.5/s) at 40% need one X per item, and a fixed row makes at most 0.9 X/s.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FailedLpOfAChestAtItsMaximum_IsNotProven(bool homogeneous) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, fullLoad: homogeneous ? 0 : 0.4);
        int b = builder.Chest(0, homogeneous ? 1 : 0.5, fullLoad: homogeneous ? 1 : 0.2);
        int x = builder.Row();

        if (homogeneous) {
            builder.Column((b, 1), (x, 1));
            builder.Column((a, 1), (x, -1));
            builder.Column((x, -1)); // A void for the X that A does not need.
        }
        else {
            builder.Column(0.9, (x, 1));
            builder.Column((a, 1), (x, -1));
            builder.Column((b, 1), (x, -1));
        }

        RangeModel model = builder.Build(Threshold);
        Assert.Equal(homogeneous, model.isHomogeneous);
        StageAResult found = RangeModelBuilder.RunStageA(model);
        Assert.Equal(StageAStatus.Deadlock, found.status);
        Assert.Equal(0, found.witness!.atMax);

        Phase1Lp.simulatedFailure = amounts => amounts[0] == 1;

        try {
            StageAResult result = RangeModelBuilder.RunStageA(model);

            Assert.Equal(StageAStatus.NotProven, result.status);
            Assert.True(result.bound > model.threshold);
        }
        finally {
            Phase1Lp.simulatedFailure = null;
        }
    }

    /// <summary>
    /// In the waste consumer with a minimum of 0.1/s for B (a general model), chest A alone already deadlocks at its full-load amount: the witness
    /// is that state, not the chest at its maximum.
    /// </summary>
    [Fact]
    public void ChestAloneDeadlockingAtItsFullLoad_IsTheWitness() {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, fullLoad: 0.5);
        int b = builder.Chest(0.1, 1);
        int waste = builder.Row();
        builder.Column((a, 1), (waste, 1));
        builder.Column((b, 1), (waste, -1));
        builder.Column((b, 1));
        RangeModel model = builder.Build(Threshold);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.False(model.isHomogeneous);
        Assert.Equal(StageAStatus.Deadlock, result.status);
        Assert.Equal([true, false], result.witness!.ToArray());
        Assert.Equal(-1, result.witness.atMax);
        AssertMinimalWitness(model, result);
    }

    /// <summary>
    /// Stage A checks only "this chest alone at its maximum" one by one, because "only this chest requesting, at its full-load amount" never
    /// imbalances more than that state or "all chests full": on an exact row the requesting chest takes anything from its full-load
    /// amount to its maximum, on an "at least" row at least its full-load amount, and on an "at most" row it takes at most more than a full chest.
    /// </summary>
    [Theory]
    [InlineData((int)RangeRowKind.Equal)]
    [InlineData((int)RangeRowKind.AtLeast)]
    [InlineData((int)RangeRowKind.AtMost)]
    public void ChestAloneAtItsFullLoad_ImbalancesAtMostAsMuchAsAtItsMaximumOrAllFull(int rowKind) {
        RangeRowKind kind = (RangeRowKind)rowKind; // The enum is internal, so the test takes its value.
        Random random = new(30 + rowKind);
        int compared = 0, imbalanced = 0;

        for (int instance = 0; instance < 40; instance++) {
            RangeModel model = WithChestRows(RangeModelBuilder.Random(random, 0.01, general: true, fullLoad: true), kind);
            using Phase1Lp lp = new(model, homogeneousCopy: false);
            ChestState allFull = ChestState.AllFull(model.chests.Length);
            double full = Evaluate(lp, model, allFull).imbalance;

            for (int i = 0; i < model.chests.Length; i++) {
                if (!model.chests[i].hasExcess) {
                    continue; // The same state.
                }

                double atFullLoad = Evaluate(lp, model, allFull.With(i, true)).imbalance;
                double atMax = Evaluate(lp, model, allFull.WithAtMax(i)).imbalance;
                double limit = kind == RangeRowKind.AtMost ? full : atMax;

                if (double.IsNaN(atFullLoad) || double.IsNaN(limit)) {
                    continue; // The solver failed.
                }

                Assert.True(atFullLoad <= limit + 1e-7, $"Instance {instance}, chest {i}: {atFullLoad} at the full-load amount, limit {limit}.");
                compared++;
                imbalanced += atFullLoad > model.threshold ? 1 : 0;
            }
        }

        Assert.True(compared >= 20, $"Only {compared} chests compared.");
        Assert.True(imbalanced >= 3, $"Only {imbalanced} chests deadlock alone at their full-load amounts.");
    }

    /// <summary>Returns the same model with all chest rows of the given kind.</summary>
    private static RangeModel WithChestRows(RangeModel model, RangeRowKind kind) {
        RangeRowKind[] kinds = [.. model.rowKinds];

        foreach (RangeChest chest in model.chests) {
            kinds[chest.row] = kind;
        }

        return new RangeModel(model.columnNames, model.columnLimits, model.rowNames, kinds, model.rowAmounts, model.columnEntries,
            model.chests, model.threshold);
    }

    [Fact]
    public void Recheck_ReturnsTheFirstKnownStateThatStillDeadlocks() {
        RangeModel model = WasteConsumer();
        ChestState shown = new([true, false]);

        StageAResult result = DeadlockProver.Run(model, [ChestState.AllFull(2), shown], CancellationToken.None);

        Assert.Equal(StageAStatus.Deadlock, result.status);
        Assert.Same(shown, result.witness);
    }

    [Fact]
    public void Cancellation_StopsTheAnalysis() {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        _ = Assert.Throws<OperationCanceledException>(() => DeadlockProver.Run(WasteConsumer(), null, cancellation.Token));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)] // With full-load speeds below 100%, over the states with at most one chest at its maximum.
    [InlineData(true, true)]
    [InlineData(false, false, true)] // With overproduction limits on chests and on constant rows.
    [InlineData(true, true, true)]
    public void RandomModels_AgreeWithBruteForce(bool general, bool fullLoad, bool overproductionLimits = false) {
        Random random = new((general ? 2 : 1) + (fullLoad ? 10 : 0) + (overproductionLimits ? 20 : 0));
        int deadlocks = 0, noDeadlocks = 0, proofs = 0;

        for (int instance = 0; instance < 60; instance++) {
            RangeModel model = RangeModelBuilder.Random(random, 0.01, general, fullLoad, overproductionLimits);
            double maximum = RangeModelBuilder.BruteForceMaximum(model, out _);

            if (double.IsNaN(maximum) || Math.Abs(maximum - model.threshold) < 1e-6) {
                continue; // The solver failed, or the maximum is too close to the threshold to compare.
            }

            StageAResult result = RangeModelBuilder.RunStageA(model);

            if (result.status == StageAStatus.Deadlock) {
                deadlocks++;
                Assert.True(maximum > model.threshold, $"Instance {instance}: a deadlock below the threshold.");
                AssertMinimalWitness(model, result);
            }
            else {
                // Without a deadlock the bound holds; on a sheet that the single chests do not decide, a deadlock may be missed (not proven).
                Assert.True(result.bound >= maximum - 1e-7, $"Instance {instance}: the bound {result.bound} is below the maximum {maximum}.");
                Assert.True(result.status == StageAStatus.NotProven || maximum <= model.threshold, $"Instance {instance}: proven with a deadlock.");
                noDeadlocks += maximum <= model.threshold ? 1 : 0;
                proofs += result.status == StageAStatus.Proven ? 1 : 0;
            }
        }

        // Both outcomes must be covered by the random models. The general models are mostly not proven (their single chests do not decide them).
        Assert.True(deadlocks >= 5, $"Only {deadlocks} models with deadlocks.");
        Assert.True(noDeadlocks >= 5, $"Only {noDeadlocks} models without deadlocks.");
        Assert.True(proofs >= (general ? 1 : 5), $"Only {proofs} proven models.");
    }

    [Fact]
    public void Minimise_RepeatsUntilNoFullChestCanBeMovedBack() {
        // Recipe C makes the product C and 1 W, recipe B makes B and 0.5 W, and recipe A makes A from 1 W. With C requesting and A, B full, W has
        // a surplus of 1. Requesting A balances it, so the first pass keeps A full; requesting B raises the surplus to 1.5, so B is moved. With B
        // requesting, requesting A too leaves a surplus of 0.5, so only a second pass moves A.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(0, 1);
        int c = builder.Chest(0, 1);
        int w = builder.Row();
        builder.Column((a, 1), (w, -1));
        builder.Column((b, 1), (w, 0.5));
        builder.Column((c, 1), (w, 1));
        RangeModel model = builder.Build(Threshold);
        ChestState witness = new([false, false, true]);
        using Phase1Lp real = new(model, homogeneousCopy: false);
        StateSolution solution = Evaluate(real, model, witness);
        Assert.Equal(StateClass.Deadlock, solution.status);

        StageAResult result = DeadlockProver.Minimise(model, real, witness, solution, CancellationToken.None);

        Assert.Equal([true, true, true], result.witness!.ToArray());
        AssertMinimalWitness(model, result);
    }

    private static StateSolution Evaluate(Phase1Lp lp, RangeModel model, ChestState state)
        => lp.Evaluate(model.ChestAmounts(state), model.ChestLimits(state));

    /// <summary>
    /// Checks that the witness deadlocks, and that neither its chest at the maximum nor a full chest can be moved back to its full-load amount.
    /// </summary>
    private static void AssertMinimalWitness(RangeModel model, StageAResult result) {
        ChestState witness = result.witness!;
        using Phase1Lp lp = new(model, homogeneousCopy: false);
        Assert.Equal(StateClass.Deadlock, Evaluate(lp, model, witness).status);

        if (witness.atMax >= 0) {
            Assert.True(model.chests[witness.atMax].hasExcess);
            Assert.NotEqual(StateClass.Deadlock, Evaluate(lp, model, witness.WithAtMax(-1)).status);
        }

        for (int i = 0; i < witness.count; i++) {
            if (!witness.IsRequesting(i)) {
                Assert.NotEqual(StateClass.Deadlock, Evaluate(lp, model, witness.With(i, true)).status);
            }
        }
    }

    /// <summary>
    /// The GLOP solvers of the range analysis stop at their iteration limit (a stalled solver once ran for minutes), and the default limit does
    /// not stop a normal linear program.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Glop_StopsAtTheIterationLimit(bool dualSimplex) {
        Random random = new(5);
        RangeModel model = RangeModelBuilder.Random(random, Threshold, general: true);

        Solver.ResultStatus Solve(long iterationLimit, out long iterations) {
            // max Σ x such that 30 random rows A x ≤ 1: presolve cannot solve it, so the simplex needs several iterations.
            using Solver solver = Phase1Lp.CreateGlop(dualSimplex, iterationLimit);
            Variable[] x = [.. Enumerable.Range(0, 30).Select(j => solver.MakeNumVar(0, double.PositiveInfinity, "x" + j))];
            Random coefficients = new(7);

            for (int i = 0; i < 30; i++) {
                Constraint row = solver.MakeConstraint(double.NegativeInfinity, 1);

                foreach (Variable variable in x) {
                    row.SetCoefficient(variable, coefficients.NextDouble());
                }
            }

            foreach (Variable variable in x) {
                solver.Objective().SetCoefficient(variable, 1);
            }

            solver.Objective().SetMaximization();
            Solver.ResultStatus status = solver.Solve();
            iterations = solver.Iterations();

            return status;
        }

        Assert.Equal(Solver.ResultStatus.OPTIMAL, Solve(Phase1Lp.IterationLimit(model), out long needed));
        Assert.True(needed > 2, $"Only {needed} iterations.");
        Assert.NotEqual(Solver.ResultStatus.OPTIMAL, Solve(1, out long stopped));
        Assert.True(stopped <= 1, $"{stopped} iterations.");
    }
}
