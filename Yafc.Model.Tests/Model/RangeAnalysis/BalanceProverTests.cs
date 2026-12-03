using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Google.OrTools.LinearSolver;
using Xunit;

namespace Yafc.Model.Tests.Model;

public class BalanceProverTests {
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
    public void WasteConsumer_FindsTheStallWithAMinimalWitness() {
        RangeModel model = WasteConsumer();

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(StageAStatus.Stall, result.status);
        Assert.Equal([true, false], result.witness);
        Assert.Equal([model.chests[0].row], result.description!.slowestGoals); // A stalls: its waste has nowhere to go.
        RangeRowImbalance imbalance = Assert.Single(Phase1Lp.Imbalances(model, result.witnessSolution!));
        Assert.Equal(2, imbalance.row);
        Assert.Equal(1, imbalance.amount, 6); // A surplus of W.
    }

    [Fact]
    public void Starvation_IsAStall() {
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

        Assert.Equal(StageAStatus.Stall, result.status);
        Assert.Equal([false, true], result.witness);
        Assert.Equal([b], result.description!.slowestGoals);
        RangeRowImbalance imbalance = Phase1Lp.Imbalances(model, result.witnessSolution!)[0];
        Assert.Equal(w, imbalance.row);
        Assert.Equal(-1, imbalance.amount, 6); // A shortage of W.
    }

    // The single chests do not cover a column with a limit (the homogeneous copy drops it), so a sheet without an unbalanced state is not proven.
    // The void takes some waste, so A never stalls: a void that is too small slows it down.
    [Theory]
    [InlineData(2, false)] // The void can take all the waste.
    [InlineData(0.5, true)]
    public void CappedVoid_SlowsDownOnlyIfTheLimitIsTooSmall(double limit, bool slowdown) {
        RangeModel model = WasteConsumer(limit);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(slowdown ? StageAStatus.Slowdown : StageAStatus.NotProven, result.status);
        Assert.True(result.noStallProven);
    }

    [Theory]
    [InlineData(0.5, false)] // An imbalance of half the threshold is balanced,
    [InlineData(2, true)] // one of twice the threshold is not.
    public void Threshold_SeparatesSmallImbalancesFromUnbalancedStates(double imbalanceInThresholds, bool unbalanced) {
        RangeModel model = WasteConsumer(1 - (imbalanceInThresholds * Threshold));

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(unbalanced ? StageAStatus.Slowdown : StageAStatus.NotProven, result.status);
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

        Assert.Equal(StageAStatus.Stall, result.status);
        Assert.Equal([true, false], result.witness);
        Assert.Equal(scale, Assert.Single(Phase1Lp.Imbalances(model, result.witnessSolution!)).amount, scale * 1e-6);
        Assert.Equal(StageAStatus.Proven, RangeModelBuilder.RunStageA(Build(scale, withVoid: true)).status);
    }

    [Fact]
    public void LimitedProducer_WithAllChestsFull_IsBalanced() {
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
        Assert.True(result.noStallProven);
    }

    [Fact]
    public void CappedVoid_ReportsTheShareOfTheSlowdown() {
        RangeModel model = WasteConsumer(voidLimit: 0.5);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(StageAStatus.Slowdown, result.status);
        Assert.Equal([true, false], result.witness);
        Assert.Equal(0.5, result.description!.share, 2 * Threshold); // The void takes half of the waste of A.
        Assert.Equal([model.chests[0].row], result.description.slowestGoals);
    }

    /// <summary>
    /// A makes Wa and B makes Wb, and each has a void with a limit: 0.5 for Wa, 0.8 for Wb. A known state slows B down to 80%, but the state "A
    /// alone" is worse (50%). Minimising it moves B and C back to requesting, because that leaves A at 50%.
    /// </summary>
    [Fact]
    public void WorstSlowdown_IsTheLowestShare_AndItsMinimisationKeepsIt() {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(0, 1);
        int c = builder.Chest(0, 1);
        int wa = builder.Row();
        int wb = builder.Row();
        builder.Column((a, 1), (wa, 1));
        builder.Column((b, 1), (wb, 1));
        builder.Column((c, 1));
        builder.Column(0.5, (wa, -1));
        builder.Column(0.8, (wb, -1));
        RangeModel model = builder.Build(Threshold);
        bool[] known = [false, true, false];

        StageAResult result = BalanceProver.Run(model, [known], CancellationToken.None);

        Assert.Equal(StageAStatus.Slowdown, result.status);
        Assert.Equal([true, true, true], result.witness);
        Assert.Equal(0.5, result.description!.share, 2 * Threshold);
        Assert.Equal([a], result.description.slowestGoals);
        AssertMinimalSlowdown(model, result);
    }

    [Fact]
    public void Progress_ReportsTheBestWitnessesBeforeTheEnd() {
        List<StageAResult> stalls = [];
        StageAResult stall = BalanceProver.Run(WasteConsumer(), null, CancellationToken.None, stalls.Add);
        List<StageAResult> slowdowns = [];
        StageAResult slowdown = BalanceProver.Run(WasteConsumer(voidLimit: 0.5), null, CancellationToken.None, slowdowns.Add);

        StageAResult progress = Assert.Single(stalls);
        Assert.Equal(StageAStatus.Stall, progress.status);
        Assert.Equal(stall.witness, progress.witness);
        progress = Assert.Single(slowdowns);
        Assert.Equal(StageAStatus.Slowdown, progress.status);
        Assert.Equal(slowdown.description!.share, progress.description!.share, 1e-6);
    }

    [Fact]
    public void Cancellation_StopsTheAnalysis() {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        _ = Assert.Throws<OperationCanceledException>(() => BalanceProver.Run(WasteConsumer(), null, cancellation.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RandomModels_AgreeWithBruteForce(bool general) {
        Random random = new(general ? 2 : 1);
        int unbalanced = 0, balanced = 0, proofs = 0, slowdowns = 0;

        for (int instance = 0; instance < 60; instance++) {
            RangeModel model = RangeModelBuilder.Random(random, 0.01, general);
            double maximum = RangeModelBuilder.BruteForceMaximum(model, out _);

            if (double.IsNaN(maximum) || Math.Abs(maximum - model.threshold) < 1e-6) {
                continue; // The solver failed, or the maximum is too close to the threshold to compare.
            }

            StageAResult result = RangeModelBuilder.RunStageA(model);

            if (result.status is StageAStatus.Stall or StageAStatus.Slowdown) {
                unbalanced++;
                Assert.True(maximum > model.threshold, $"Instance {instance}: an unbalanced state below the threshold.");

                if (result.status == StageAStatus.Stall) {
                    AssertMinimalStall(model, result);
                }
                else {
                    slowdowns++;
                    AssertMinimalSlowdown(model, result);
                }
            }
            else {
                // Without an unbalanced state the bound holds; on a sheet that the single chests do not decide, an unbalanced state may be missed (not proven).
                Assert.True(result.bound >= maximum - 1e-7, $"Instance {instance}: the bound {result.bound} is below the maximum {maximum}.");
                Assert.True(result.status == StageAStatus.NotProven || maximum <= model.threshold, $"Instance {instance}: proven with an unbalanced state.");
                balanced += maximum <= model.threshold ? 1 : 0;
                proofs += result.status == StageAStatus.Proven ? 1 : 0;
            }
        }

        // Both outcomes must be covered by the random models. The general models are mostly not proven (their single chests do not decide them).
        Assert.True(unbalanced >= 5, $"Only {unbalanced} unbalanced models.");
        Assert.True(balanced >= 5, $"Only {balanced} balanced models.");
        Assert.True(proofs >= (general ? 1 : 5), $"Only {proofs} proven models.");
        Assert.True(slowdowns >= (general ? 3 : 0), $"Only {slowdowns} slowdowns.");
    }

    /// <summary>
    /// B and C each make 1 W2 per run; D consumes 2 W2 per run, X 1 W2 per run, and a void at most 0.5 W2. X can also be made without W2, with
    /// 1 W1 per run, which E consumes or a void at most 0.3 W1 (E and D can also be made from nothing). The candidates of Stage A find "X alone"
    /// (X gets 0.3), and its minimisation cannot reach the worse state "B and C requesting" (each gets 0.25), in which X is full: X requesting
    /// consumes the W2. Only Stage B meets that state.
    /// </summary>
    internal static RangeModel HiddenSlowdown() {
        RangeModelBuilder builder = new();
        int x = builder.Chest(0, 1), b = builder.Chest(0, 1), c = builder.Chest(0, 1), d = builder.Chest(0, 1), e = builder.Chest(0, 1);
        int w1 = builder.Row(), w2 = builder.Row();
        builder.Column((x, 1), (w2, -1));
        builder.Column((x, 1), (w1, 1));
        builder.Column((b, 1), (w2, 1));
        builder.Column((c, 1), (w2, 1));
        builder.Column((d, 1), (w2, -2));
        builder.Column((d, 1));
        builder.Column((e, 1), (w1, -1));
        builder.Column((e, 1));
        builder.Column(0.3, (w1, -1));
        builder.Column(0.5, (w2, -1));

        return builder.Build(Threshold);
    }

    [Fact]
    public void RankState_MakesAWorseStateOfStageBTheWitness() {
        RangeModel model = HiddenSlowdown();
        StageAResult stageA = RangeModelBuilder.RunStageA(model);
        Assert.Equal(StageAStatus.Slowdown, stageA.status);
        Assert.Equal(0.3, stageA.description!.share, 2 * Threshold);
        using Phase1Lp real = new(model, RangeCopy.Real);
        using Phase1Lp cone = BalanceProver.CreateCone(model);
        using ShareLp shares = new(model);

        Assert.Null(BalanceProver.RankState(model, real, cone, shares, [false, true, false, false, false], stageA, CancellationToken.None));
        StageAResult worse = BalanceProver.RankState(model, real, cone, shares, [false, true, true, false, false], stageA, CancellationToken.None);

        Assert.NotNull(worse);
        Assert.Equal(StageAStatus.Slowdown, worse.status);
        // The minimisation moves E back to requesting (it is made from nothing), but neither X nor D.
        Assert.Equal([false, true, true, false, true], worse.witness);
        Assert.Equal(0.25, worse.description!.share, 2 * Threshold);
        AssertMinimalSlowdown(model, worse);
    }

    /// <summary>
    /// The ranking of the unbalanced states that Stage B meets (on small sheets, all states): after it, the witness is the worst slowdown of all
    /// states, up to the noise of the solver. Homogeneous sheets have no slowdown without a stall, so only general sheets are ranked.
    /// </summary>
    [Fact]
    public void RankState_OfAllUnbalancedStates_FindsTheWorstSlowdown() {
        Random random = new(5);
        int ranked = 0;

        for (int instance = 0; instance < 60; instance++) {
            RangeModel model = RangeModelBuilder.Random(random, 0.01, general: true);
            StageAResult best = RangeModelBuilder.RunStageA(model);

            if (best.status is not (StageAStatus.Slowdown or StageAStatus.NotProven)) {
                continue;
            }

            using Phase1Lp real = new(model, RangeCopy.Real);
            using Phase1Lp cone = BalanceProver.CreateCone(model);
            using ShareLp shares = new(model);
            double lowest = double.PositiveInfinity;

            for (int mask = 0; mask < 1 << model.chests.Length; mask++) {
                bool[] state = [.. Enumerable.Range(0, model.chests.Length).Select(i => (mask & (1 << i)) != 0)];
                double[] amounts = model.ChestAmounts(state);

                if (real.Evaluate(amounts).status != StateClass.Unbalanced) {
                    continue;
                }

                double share = shares.Evaluate(amounts);
                Assert.False(double.IsNaN(share), $"Instance {instance}: the share LP failed.");
                lowest = Math.Min(lowest, share);

                if (BalanceProver.RankState(model, real, cone, shares, state, best, CancellationToken.None) is StageAResult worse) {
                    best = worse;
                }
            }

            if (double.IsPositiveInfinity(lowest)) {
                Assert.Equal(StageAStatus.NotProven, best.status);
                continue;
            }

            ranked++;
            Assert.Equal(StageAStatus.Slowdown, best.status);
            Assert.InRange(best.description!.share, lowest - (2 * ShareLp.Noise), lowest + (2 * ShareLp.Noise));
            AssertMinimalSlowdown(model, best);
        }

        Assert.True(ranked >= 3, $"Only {ranked} ranked models.");
    }

    /// <summary>
    /// Checks that the goal of a stall gets nothing in the witness, and that it gets something if any full chest of the witness requests instead.
    /// </summary>
    private static void AssertMinimalStall(RangeModel model, StageAResult result) {
        bool[] witness = result.witness!;
        Assert.Equal(StateClass.Unbalanced, result.witnessSolution!.status);
        Assert.True(result.description!.stall);
        Assert.NotEmpty(result.description.slowestGoals);

        foreach (int goal in result.description.slowestGoals) {
            Assert.True(RangeModelBuilder.MaxShare(model, witness, goal) <= 1e-7);
        }

        // The witness was minimised for one of the goals that stall in it.
        Assert.Contains(result.description.slowestGoals, goal => Enumerable.Range(0, witness.Length).Where(i => !witness[i])
            .All(i => RangeModelBuilder.MaxShare(model, [.. witness.Select((requesting, j) => requesting || j == i)], goal) > 1e-7));
    }

    /// <summary>
    /// Stalls are found exactly: Stage A reports a stall if and only if some goal gets nothing in some state, by brute force over all states with
    /// the exact largest delivery of each goal (an LP without the cone).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RandomModels_StallsAgreeWithBruteForce(bool general) {
        Random random = new(general ? 4 : 3);
        int stalls = 0, others = 0;

        for (int instance = 0; instance < 60; instance++) {
            RangeModel model = RangeModelBuilder.Random(random, 0.01, general);
            bool stallExists = false;

            for (int mask = 0; mask < 1 << model.chests.Length; mask++) {
                bool[] state = [.. Enumerable.Range(0, model.chests.Length).Select(i => (mask & (1 << i)) != 0)];
                double[] amounts = model.ChestAmounts(state);

                foreach (int goal in model.goalRows) {
                    int chest = model.chestOfRow[goal];

                    if (chest < 0 || amounts[chest] > 0) {
                        stallExists |= RangeModelBuilder.MaxShare(model, state, goal) <= 1e-7;
                    }
                }
            }

            StageAResult result = RangeModelBuilder.RunStageA(model);
            Assert.True(stallExists == (result.status == StageAStatus.Stall), $"Instance {instance}: {result.status}, a stall exists: {stallExists}.");
            Assert.True(stallExists || result.noStallProven, $"Instance {instance}: no stall, but not proven.");
            stalls += stallExists ? 1 : 0;
            others += stallExists ? 0 : 1;
        }

        Assert.True(stalls >= 5, $"Only {stalls} models with a stall.");
        Assert.True(others >= 5, $"Only {others} models without a stall.");
    }

    /// <summary>
    /// Checks a slowdown: the witness is unbalanced with the reported share, its share is at most that of each unbalanced candidate of Stage A,
    /// and moving any full chest back to requesting balances it or raises its share.
    /// </summary>
    private static void AssertMinimalSlowdown(RangeModel model, StageAResult result) {
        bool[] witness = result.witness!;
        int n = witness.Length;
        using Phase1Lp lp = new(model, RangeCopy.Real);
        using ShareLp shares = new(model);
        Assert.Equal(StateClass.Unbalanced, lp.Evaluate(model.ChestAmounts(witness)).status);
        Assert.Equal(shares.Evaluate(model.ChestAmounts(witness)), result.description!.share, 1e-6);

        double? Share(bool[] state) => lp.Evaluate(model.ChestAmounts(state)).status == StateClass.Unbalanced
            ? shares.Evaluate(model.ChestAmounts(state)) : null;

        bool[] allRequesting = [.. Enumerable.Repeat(true, n)];
        bool[][] candidates = [allRequesting, new bool[n], .. Enumerable.Range(0, n).Select(i => Enumerable.Range(0, n).Select(j => j == i).ToArray())];

        foreach (bool[] candidate in candidates) {
            Assert.True(!(Share(candidate) < result.description.share - ShareLp.Noise), "A candidate is worse than the witness.");
        }

        for (int i = 0; i < n; i++) {
            if (!witness[i]) {
                bool[] moved = (bool[])witness.Clone();
                moved[i] = true;
                Assert.True(!(Share(moved) <= result.description.share + ShareLp.Noise), $"Chest {i} can be moved back.");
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
