using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Xunit;

namespace Yafc.Model.Tests.Model;

public class SizingSearchTests {
    private const double Threshold = 1e-3;

    /// <summary>
    /// Recipe A makes the product A and the by-product W; recipe B makes the product B from W; recipe B-alt makes B from nothing.
    /// With chest B full and chest A requesting, nothing consumes W. With chest A full and chest B requesting, B-alt has to make B.
    /// </summary>
    private static RangeModel WasteConsumer() {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(0, 1);
        int waste = builder.Row();
        builder.Column((a, 1), (waste, 1));
        builder.Column((waste, -1), (b, 1));
        builder.Column((b, 1));

        // B-alt costs more, so the nominal state uses W.
        return RangeModelBuilder.WithCosts(builder.Build(Threshold), [1, 1, 5]);
    }

    private static RangeSizing Search(RangeModel model, Action<StageAResult> deadlockFound = null) {
        using SizingSearch search = new(model, null, null, deadlockFound, CancellationToken.None);

        return search.Run();
    }

    [Fact]
    public void Search_FindsTheWorstCaseAndTheDeadlock() {
        RangeModel model = WasteConsumer();
        List<StageAResult> deadlocks = [];

        RangeSizing sizing = Search(model, deadlocks.Add);

        Assert.True(sizing.isFinished);
        // All four states were evaluated; one of them deadlocks, so three were sized.
        Assert.Equal(3, sizing.stateCount);
        StageAResult deadlock = Assert.Single(deadlocks);
        Assert.Equal(StageAStatus.Deadlock, deadlock.status);
        Assert.Equal([true, false], deadlock.witness!.ToArray());
        // B-alt runs only when chest A is full.
        Assert.Equal(1, MaximumOf(sizing, 2).value, 6);
        Assert.Equal([false, true], MaximumOf(sizing, 2).state.ToArray());
        Assert.Equal(1, MaximumOf(sizing, 0).value, 6);
    }

    private static RangeMaximum MaximumOf(RangeSizing sizing, int column) => sizing.ColumnMaximum(column)!.Value;

    [Fact]
    public void ShownScenario_IsInTheFirstPublishedMaxima() {
        // The player shows the state "chest A full", in which B-alt runs; the first snapshot must already have that maximum.
        RangeModel model = WasteConsumer();
        List<RangeSizing> snapshots = [];
        using SizingSearch search = new(model, [new ChestState([false, true])], snapshots.Add, null, CancellationToken.None);

        _ = search.Run();

        RangeSizing first = snapshots[0];
        Assert.Equal(2, first.stateCount); // The nominal state and the shown one.
        Assert.Equal(1, first.ColumnMaximum(2)!.Value.value, 6);
    }

    [Fact]
    public void BalancedStateThatTheNormalLpCannotSolve_IsSizedWithinTheThreshold() {
        // A model with a large threshold, to stand for a numerical failure of the normal LP: a by-product of 0.5 per run that nothing consumes is
        // within the threshold of 1, so the state is balanced, but the normal LP cannot solve it (its tolerance is 0.1). The LP with the
        // imbalance limit sizes it with the smallest imbalance, not with the threshold (which would allow it not to make a at all).
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int waste = builder.Row();
        builder.Column((a, 1), (waste, 0.5));
        RangeModel model = RangeModelBuilder.WithCosts(builder.Build(1), [1]);
        using StateEvaluator evaluator = new(model);

        StateResult result = evaluator.Evaluate([1]);

        Assert.Equal(StateClass.Balanced, result.status);
        // The cheapest solution may use the small margin of the imbalance limit (a relative 1e-6) to produce a little less.
        Assert.Equal(1, result.recipesPerSecond![0], 5);
        Assert.Equal(0.5, result.phase1!.imbalance, 6);
        Assert.Equal(1, evaluator.statistics.limited);
    }

    /// <summary>
    /// The recipe of B also makes 0.8 A per B. With B at 1/s and A requesting its full-load amount of 0.5/s, the chest of A takes the surplus;
    /// a full chest of A cannot.
    /// </summary>
    [Theory]
    [InlineData(0.8, true)]
    [InlineData(1.2, false)] // Above the maximum of A.
    public void SurplusIntoARequestingChest_IsSizedUpToItsMaximum(double byProduct, bool balanced) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, fullLoad: 0.5);
        int b = builder.Chest(0, 1);
        builder.Column((b, 1), (a, byProduct));
        builder.Column((a, 1));
        RangeModel model = builder.Build(Threshold);
        using StateEvaluator evaluator = new(model);
        ChestState requesting = ChestState.AllRequesting(2);

        StateResult result = evaluator.Evaluate(model.ChestAmounts(requesting), model.ChestLimits(requesting));
        StateResult full = evaluator.Evaluate(model.ChestAmounts(requesting.With(0, false)), model.ChestLimits(requesting.With(0, false)));

        Assert.Equal(balanced ? StateClass.Balanced : StateClass.Deadlock, result.status);
        Assert.Equal(StateClass.Deadlock, full.status);

        if (balanced) {
            Assert.Equal(1, result.recipesPerSecond![0], 6);
            Assert.Equal(0, result.recipesPerSecond[1], 6);
            Assert.Equal(1, evaluator.statistics.surplus);
        }
    }

    /// <summary>
    /// As in <see cref="SurplusIntoARequestingChest_IsSizedUpToItsMaximum"/>, but A requests its maximum of 0.5/s and takes a surplus up to its
    /// overproduction limit of 1/s: with the limit, a requesting chest takes a surplus also at a full-load speed of 100%. A full chest still
    /// takes none.
    /// </summary>
    [Theory]
    [InlineData(0.8, true)]
    [InlineData(1.2, false)] // Above the overproduction limit of A.
    public void SurplusIntoARequestingChest_IsSizedUpToItsOverproductionLimit(double byProduct, bool balanced) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 0.5, surplusLimit: 1);
        int b = builder.Chest(0, 1);
        builder.Column((b, 1), (a, byProduct));
        builder.Column((a, 1));
        RangeModel model = builder.Build(Threshold);
        using StateEvaluator evaluator = new(model);
        ChestState requesting = ChestState.AllRequesting(2);

        StateResult result = evaluator.Evaluate(model.ChestAmounts(requesting), model.ChestLimits(requesting));
        StateResult full = evaluator.Evaluate(model.ChestAmounts(requesting.With(0, false)), model.ChestLimits(requesting.With(0, false)));

        Assert.Equal(balanced ? StateClass.Balanced : StateClass.Deadlock, result.status);
        Assert.Equal(StateClass.Deadlock, full.status);

        if (balanced) {
            Assert.Equal(1, result.recipesPerSecond![0], 6);
            Assert.Equal(0, result.recipesPerSecond[1], 6);
            Assert.Equal(1, evaluator.statistics.surplus);
        }
    }

    /// <summary>
    /// A fixed amount of A (0.5/s, not a chest) with an overproduction limit of 1/s: the chest of B makes 0.8 A per B as a by-product, which A
    /// takes when B requests. When B is full, A is made by its own recipe, with the exact amount.
    /// </summary>
    [Theory]
    [InlineData(0.8, true)]
    [InlineData(1.2, false)]
    public void SurplusIntoAFixedAmount_IsSizedUpToItsOverproductionLimit(double byProduct, bool balanced) {
        RangeModelBuilder builder = new();
        int a = builder.Row(RangeRowKind.Equal, 0.5, surplusLimit: 1);
        int b = builder.Chest(0, 1);
        builder.Column((b, 1), (a, byProduct));
        builder.Column((a, 1));
        RangeModel model = builder.Build(Threshold);
        using StateEvaluator evaluator = new(model);
        ChestState requesting = ChestState.AllRequesting(1);

        StateResult result = evaluator.Evaluate(model.ChestAmounts(requesting), model.ChestLimits(requesting));
        StateResult full = evaluator.Evaluate(model.ChestAmounts(ChestState.AllFull(1)), model.ChestLimits(ChestState.AllFull(1)));

        Assert.Equal(balanced ? StateClass.Balanced : StateClass.Deadlock, result.status);
        Assert.Equal(StateClass.Balanced, full.status);
        Assert.Equal([0, 0.5], full.recipesPerSecond!.Select(r => Math.Round(r, 6)));

        if (balanced) {
            Assert.Equal([1, 0], result.recipesPerSecond!.Select(r => Math.Round(r, 6)));
            Assert.Equal(1, evaluator.statistics.surplus);
        }
    }

    [Fact]
    public void FullLoadShare_UsesTheCapacityOfAChestAloneAtItsMaximum() {
        // A and B each need one X per item, and a fixed row makes at most 1.5 X/s. With a full-load speed of 25%, the sizing covers one chest
        // alone at 1/s (1 X/s); with that capacity both chests together get 0.5/s, a third of their excess.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, fullLoad: 0.25);
        int b = builder.Chest(0, 1, fullLoad: 0.25);
        int x = builder.Row();
        builder.Column(1.5, (x, 1));
        builder.Column((a, 1), (x, -1));
        builder.Column((b, 1), (x, -1));
        RangeModel model = builder.Build(Threshold);
        RangeSizing sizing = Search(model);

        double? share = FullLoadShare.Compute(model, sizing.ColumnCapacities());

        // The imbalance may use the tolerance: a shortage of θ X/s lets both chests get θ/2 more.
        Assert.InRange(share!.Value, (1d / 3) - 1e-9, (1d / 3) + Threshold + 1e-9);
    }

    /// <summary>
    /// Chests A and B (Max 1/s) are made from X. With a full-load speed of 50%, X is needed for both chests at 0.5/s or for one chest alone at
    /// 1/s while the other is full: 1 X/s, not the 1.5 X/s of "one chest at 1/s, the other at 0.5/s".
    /// </summary>
    [Fact]
    public void SharedIntermediate_IsSizedForTheLargerOfFullLoadAndOneChestAlone() {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, fullLoad: 0.5);
        int b = builder.Chest(0, 1, fullLoad: 0.5);
        int x = builder.Row();
        builder.Column((x, 1));
        builder.Column((x, -1), (a, 1));
        builder.Column((x, -1), (b, 1));
        RangeModel model = builder.Build(Threshold);

        RangeSizing sizing = Search(model);

        Assert.Equal(1, MaximumOf(sizing, 0).value, 6);
        Assert.Equal(1, MaximumOf(sizing, 0).design!.Value, 6);
        Assert.Equal(1, MaximumOf(sizing, 1).value, 6);
        Assert.Equal(1, MaximumOf(sizing, 1).design!.Value, 6);
    }

    /// <summary>
    /// Chest C makes 2 W per C as a by-product, and chest B makes B from 2 W, so in the base scenario all W goes into B, and A comes from A-plain
    /// (cost 3). A-from-W (cost <paramref name="fromWasteCost"/>) makes A from 1 W; void V discards W at the cost 0.1. Chest A has an overproduction
    /// limit of 2/s. Its usual cost is 3 per unit (the plan with A requesting costs 3 more than with A full), so a unit of surplus is worth
    /// (1 − δ) × 3 = 2.4.
    /// </summary>
    private static RangeModel FreeWaste(double fromWasteCost) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, surplusLimit: 2);
        int b = builder.Chest(0, 1);
        int c = builder.Chest(0, 1);
        int w = builder.Row();
        builder.Column((a, 1)); // A-plain
        builder.Column((w, -1), (a, 1)); // A-from-W
        builder.Column((w, -2), (b, 1)); // B
        builder.Column((c, 1), (w, 2)); // C
        builder.Column((w, -1)); // V

        return RangeModelBuilder.WithCosts(builder.Build(Threshold), [3, fromWasteCost, 1, 1, 0.1]);
    }

    [Fact]
    public void SurplusValue_IsTheUsualCostLessTheDiscount() {
        RangeModel model = FreeWaste(1);

        Assert.Equal(3 * (1 - RangeModel.SurplusDiscount), model.chestSurplusValues[0], 6);
        // Without an overproduction limit, a chest takes no voluntary surplus.
        Assert.True(double.IsNaN(model.chestSurplusValues[1]));
        Assert.True(double.IsNaN(model.chestSurplusValues[2]));
    }

    /// <summary>
    /// With chest B full, its W is free. A takes it up to its limit when making A from it costs less than the value of the surplus (A-from-W at the
    /// cost 1, less the 0.1 of the void it spares), but not when the saving is below the discount (at the cost 2.6, the surplus costs 2.5 > 2.4).
    /// The base scenario, and a state in which chest A is full, never have a voluntary surplus.
    /// </summary>
    [Theory]
    [InlineData(1, 2)]
    [InlineData(2.6, 1)]
    public void VoluntarySurplus_IsTakenWhenItIsCheaperThanUsual(double fromWasteCost, double expectedA) {
        RangeModel model = FreeWaste(fromWasteCost);
        using StateEvaluator evaluator = new(model);

        StateResult Evaluate(ChestState state) => evaluator.Evaluate(model.ChestAmounts(state), model.ChestLimits(state), model.SurplusLimits(state));

        ChestState all = ChestState.AllRequesting(3);
        StateResult nominal = Evaluate(all);
        StateResult bFull = Evaluate(all.With(1, false));
        StateResult aAndBFull = Evaluate(all.With(0, false).With(1, false));

        Assert.Null(model.SurplusLimits(all));
        Assert.Equal([1, 0, 1, 1, 0], nominal.recipesPerSecond!.Select(r => Math.Round(r, 6)));
        Assert.Equal(StateClass.Balanced, bFull.status);
        Assert.Equal(expectedA, bFull.recipesPerSecond![0] + bFull.recipesPerSecond[1], 6);
        Assert.Equal(StateClass.Balanced, aAndBFull.status);
        Assert.Equal([0, 0, 0, 1, 2], aAndBFull.recipesPerSecond!.Select(r => Math.Round(r, 6)));
    }

    /// <summary>
    /// If chest A usually lowers the cost of the sheet (its recipe consumes a by-product that would need an expensive void), its usual cost is not
    /// positive, so it takes a surplus only when the factory cannot avoid it.
    /// </summary>
    [Fact]
    public void SurplusValue_IsNone_WhenTheChestUsuallyLowersTheCost() {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, surplusLimit: 2);
        int b = builder.Chest(0, 1);
        int w = builder.Row();
        builder.Column((w, -1), (a, 1)); // A from W
        builder.Column((b, 1), (w, 1)); // B with the by-product W
        builder.Column((w, -1)); // expensive void
        RangeModel model = RangeModelBuilder.WithCosts(builder.Build(Threshold), [1, 1, 5]);

        Assert.True(double.IsNaN(model.chestSurplusValues[0]));
        Assert.Null(model.SurplusLimits(ChestState.AllRequesting(2).With(1, false)));
    }

    [Fact]
    public void ExactAmounts_AreUsedWhenTheyAreBalanced() {
        // Recipe 0 makes B and A together (cost 1), recipe 1 makes B alone (cost 5), recipe 2 makes A alone (cost 1). With A at 0.5/s and B at
        // 1/s, putting 0.5/s more A into the chest would be cheaper, but the exact amounts are balanced, so the chest gets no surplus.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, fullLoad: 0.5);
        int b = builder.Chest(0, 1);
        builder.Column((b, 1), (a, 1));
        builder.Column((b, 1));
        builder.Column((a, 1));
        RangeModel model = RangeModelBuilder.WithCosts(builder.Build(Threshold), [1, 5, 1]);
        using StateEvaluator evaluator = new(model);
        ChestState requesting = ChestState.AllRequesting(2);

        StateResult result = evaluator.Evaluate(model.ChestAmounts(requesting), model.ChestLimits(requesting));

        Assert.Equal(StateClass.Balanced, result.status);
        Assert.Equal([0.5, 0.5, 0], result.recipesPerSecond!.Select(r => Math.Round(r, 6)));
        Assert.Equal(0, evaluator.statistics.surplus);
    }

    [Fact]
    public void Nominal_IsSolvedFirst_LikeTheNormalSolve() {
        RangeModel model = WasteConsumer();
        using CostLp normal = new(model);
        double[] expected = normal.Solve(model.ChestAmounts(ChestState.AllRequesting(model.chests.Length)))!;

        RangeSizing sizing = Search(model);

        for (int column = 0; column < model.columnCount; column++) {
            Assert.True(MaximumOf(sizing, column).value >= expected[column] - 1e-9);
        }
    }

    /// <summary>
    /// For up to five chests, the simple states (at most two chests changed from "all requesting" or from "all full") and the states with one
    /// chest alone at its maximum are all the states, so the search must find the same maxima and deadlocks as brute force.
    /// </summary>
    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(5, false)]
    [InlineData(6, true)]
    [InlineData(7, true)]
    [InlineData(8, true)]
    [InlineData(9, true)]
    [InlineData(31, false, true)] // With overproduction limits on chests and on constant rows.
    [InlineData(32, true, true)]
    [InlineData(33, true, true)]
    public void Search_EqualsBruteForce_WhenTheSimpleStatesAreAllStates(int seed, bool fullLoad, bool overproductionLimits = false) {
        Random random = new(seed);
        int compared = 0;

        for (int sheet = 0; sheet < 8; sheet++) {
            RangeModel random1 = RangeModelBuilder.Random(random, Threshold, general: sheet % 2 == 1, fullLoad, overproductionLimits);

            if (random1.chests.Length > 5) {
                continue;
            }

            // Distinct costs make the optimum of each state unique, so the order of the solves does not matter.
            RangeModel model = RangeModelBuilder.WithCosts(random1, [.. random1.columnNames.Select(_ => 0.5 + random.NextDouble())]);
            List<StageAResult> deadlocks = [];
            RangeSizing sizing = Search(model, deadlocks.Add);

            double[] maximum = Enumerable.Repeat(double.NegativeInfinity, model.columnCount).ToArray();
            bool anyDeadlock = false;
            compared += !fullLoad || model.chests.Any(c => c.hasExcess) ? 1 : 0;
            using StateEvaluator evaluator = new(model);

            foreach (ChestState state in RangeModelBuilder.AllStates(model)) {
                StateResult result = evaluator.Evaluate(model.ChestAmounts(state), model.ChestLimits(state), model.SurplusLimits(state));
                Assert.NotEqual(StateClass.Unknown, result.status);
                anyDeadlock |= result.status == StateClass.Deadlock;

                if (result.recipesPerSecond is double[] solution) {
                    for (int column = 0; column < solution.Length; column++) {
                        maximum[column] = Math.Max(maximum[column], solution[column]);
                    }
                }
            }

            Assert.Equal(anyDeadlock, deadlocks.Count > 0);

            for (int column = 0; column < model.columnCount; column++) {
                if (double.IsNegativeInfinity(maximum[column])) {
                    Assert.Null(sizing.ColumnMaximum(column));
                }
                else {
                    Assert.Equal(maximum[column], sizing.ColumnMaximum(column)!.Value.value, 4);
                }
            }
        }

        Assert.True(compared >= 2, $"Only {compared} models compared.");
    }

    /// <summary>
    /// The design values are max(base, maxᵢ min(cleanᵢ, aloneᵢ)): the base scenario, and each chest alone at its maximum, limited by
    /// its clean plan (the same scenario solved with the intermediate links allowed to overflow). Without a clean plan, the chest alone is used.
    /// They lie between the nominal values and the worst cases, and they are exact once these states are sized.
    /// </summary>
    [Theory]
    [InlineData(21, true)]
    [InlineData(22, true)]
    [InlineData(23, false)]
    [InlineData(34, true, true)] // With overproduction limits on chests and on constant rows.
    public void DesignValues_FollowTheCleanPlans(int seed, bool fullLoad, bool overproductionLimits = false) {
        Random random = new(seed);
        int compared = 0, withClean = 0;

        for (int sheet = 0; sheet < 20; sheet++) {
            RangeModel random1 = RangeModelBuilder.Random(random, Threshold, general: sheet % 2 == 1, fullLoad, overproductionLimits);
            RangeModel model = RangeModelBuilder.WithCosts(random1, [.. random1.columnNames.Select(_ => 0.5 + random.NextDouble())]);
            RangeSizing sizing = Search(model);
            using StateEvaluator evaluator = new(model);
            using CostLp overflow = new(model, allowOverflow: true);
            int n = model.chests.Length;

            double[] Solve(ChestState state) => evaluator.Evaluate(model.ChestAmounts(state), model.ChestLimits(state), model.SurplusLimits(state))
                is { status: StateClass.Balanced, recipesPerSecond: double[] solution } ? solution : null;

            double[] Clean(ChestState state) {
                double[] limits = model.SurplusLimits(state);

                return overflow.Solve(model.ChestAmounts(state), limits, valued: limits != null, surplusRows: false);
            }

            ChestState Alone(int i) => model.Normalise(ChestState.AllFull(n).WithAtMax(i));

            double[] nominal = Solve(model.Normalise(ChestState.AllRequesting(n)));
            double[][] alone = [.. Enumerable.Range(0, n).Select(i => Solve(Alone(i)))];
            double[][] clean = [.. Enumerable.Range(0, n).Select(i => Clean(Alone(i)))];

            bool fromClean = clean.All(plan => plan != null);
            bool complete = nominal != null && alone.All(solution => solution != null);
            Assert.Equal(model.chests.Any(c => c.hasExcess), sizing.offersDesignView);
            Assert.Equal(complete, sizing.designComplete);
            Assert.Equal(fromClean, sizing.designFromClean);

            if (!complete) {
                continue;
            }

            compared++;
            withClean += fromClean ? 1 : 0;

            for (int column = 0; column < model.columnCount; column++) {
                double expected = nominal[column];

                for (int i = 0; i < n; i++) {
                    double contribution = alone[i][column];

                    if (clean[i] is double[] cleanPlan) {
                        contribution = Math.Min(contribution, cleanPlan[column]);
                    }

                    expected = Math.Max(expected, contribution);
                }

                RangeMaximum maximum = sizing.ColumnMaximum(column)!.Value;
                Assert.Equal(expected, maximum.design!.Value, 4);
                Assert.True(maximum.design >= nominal[column] - 1e-6, $"design below nominal in column {column}");
                Assert.True(maximum.design <= maximum.value + 1e-9, $"design above the worst case in column {column}");
            }
        }

        Assert.True(compared >= 3, $"Only {compared} models compared.");
        Assert.True(withClean >= 2, $"Only {withClean} models with a clean plan.");
    }

    /// <summary>
    /// Recipe A makes A and one W, recipe B makes B from two W, recipe W makes W, and recipe V voids W at a high cost. With all chests at their
    /// maximum, A's W goes into B and recipe W makes the rest. Chest A alone needs the void, which comes only from chest B being full: a worst case,
    /// not a design value. Its clean plan lets the W overflow, so the void is left out. Chest B alone needs all its W from recipe W: its clean plan
    /// keeps that, so it is a design value, also at a full-load speed of 100%.
    /// </summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(1)]
    public void DesignValues_LeaveOutWhatTheOtherChestsBeingFullCauses(double fullLoad) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, fullLoad: fullLoad);
        int b = builder.Chest(0, 1, fullLoad: fullLoad);
        int w = builder.Row();
        builder.Column((a, 1), (w, 1));
        builder.Column((w, -2), (b, 1));
        builder.Column((w, 1));
        builder.Column((w, -1));
        RangeModel model = RangeModelBuilder.WithCosts(builder.Build(Threshold), [1, 1, 1, 10]);

        RangeSizing sizing = Search(model);

        Assert.Equal(fullLoad < 1, sizing.offersDesignView); // At 100% the design values are computed (for the orange worst cases), but no design view.
        Assert.True(sizing.designComplete);
        Assert.True(sizing.designFromClean);
        Assert.Equal(1, MaximumOf(sizing, 3).value, 6);
        Assert.Equal(0, MaximumOf(sizing, 3).design!.Value, 6);
        Assert.Equal(2, MaximumOf(sizing, 2).value, 6);
        Assert.Equal(2, MaximumOf(sizing, 2).design!.Value, 6);
        Assert.Equal(1, MaximumOf(sizing, 0).design!.Value, 6);
    }

    /// <summary>
    /// Like <see cref="DesignValues_LeaveOutWhatTheOtherChestsBeingFullCauses"/>, but recipe B makes B from exactly one W, which recipe A's
    /// by-product covers precisely. The void of chest A alone is still caused only by chest B being full, so the clean plan leaves it out (the void
    /// overflows). The old share of chest B in that column was negative and wrongly kept the void in the design value.
    /// </summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(1)]
    public void DesignValues_LeaveOutDisposal_WhenAByProductExactlyMatches(double fullLoad) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1, fullLoad: fullLoad);
        int b = builder.Chest(0, 1, fullLoad: fullLoad);
        int w = builder.Row();
        builder.Column((a, 1), (w, 1));
        builder.Column((w, -1), (b, 1));
        builder.Column((w, 1));
        builder.Column((w, -1));
        RangeModel model = RangeModelBuilder.WithCosts(builder.Build(Threshold), [1, 1, 1, 10]);

        RangeSizing sizing = Search(model);

        Assert.True(sizing.designComplete);
        Assert.True(sizing.designFromClean);
        Assert.Equal(1, MaximumOf(sizing, 3).value, 6);         // Chest A alone voids one W.
        Assert.Equal(0, MaximumOf(sizing, 3).design!.Value, 6); // But only because chest B is full: not a design value.
    }

    [Fact]
    public void DesignValues_UseTheChestsAlone_WhenAChestAloneDeadlocks() {
        // Chest A alone deadlocks: nothing consumes its W. Its design value is unknown, so the design values are incomplete; the clean plans are
        // still computed, because the surplus overflows.
        RangeSizing sizing = Search(WasteConsumer());

        Assert.False(sizing.offersDesignView); // Both chests at 100%: no design view, but the design values are computed (orange worst cases).
        Assert.True(sizing.designFromClean);
        Assert.False(sizing.designComplete);
        Assert.Equal(1, MaximumOf(sizing, 2).design!.Value, 6); // B-alt makes B while chest B is alone.
    }

    [Fact]
    public void Deadlock_IsDescribedByTheCheapestGoods() {
        // Recipe 0 makes the product A and the by-product W1; recipe 1 turns W1 into W2. Nothing consumes W1 or W2, so the state "A requests"
        // deadlocks, and its imbalance can be described as a surplus of W1, of W2, or as a shortage of A (all with Φ = 1).
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int w1 = builder.Row();
        int w2 = builder.Row();
        builder.Column((a, 1), (w1, 1));
        builder.Column((w1, -1), (w2, 1));
        RangeModel built = builder.Build(Threshold);

        foreach (var (cheap, expensive) in new[] { (w1, w2), (w2, w1) }) {
            double[] rowCosts = new double[built.rowCount];
            rowCosts[cheap] = 1;
            rowCosts[expensive] = 5;
            rowCosts[a] = 0; // Even a free chest is not named while another link can carry the imbalance.
            RangeModel model = RangeModelBuilder.WithCosts(built, built.columnCosts, rowCosts);
            using Phase1Lp lp = new(model, homogeneousCopy: false);
            StateSolution phase1 = lp.Evaluate([1]);
            Assert.Equal(StateClass.Deadlock, phase1.status);

            StateSolution description = RangeAnalysis.DescribeDeadlock(model, phase1);

            RangeRowImbalance imbalance = Assert.Single(Phase1Lp.Imbalances(model, description), i => Math.Abs(i.amount) > 1e-9);
            Assert.Equal(cheap, imbalance.row);
            Assert.Equal(1, imbalance.amount, 6); // A surplus.
        }
    }
}
