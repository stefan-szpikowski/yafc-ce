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
    public void Search_EqualsBruteForce_WhenTheSimpleStatesAreAllStates(int seed, bool fullLoad) {
        Random random = new(seed);
        int compared = 0;

        for (int sheet = 0; sheet < 8; sheet++) {
            RangeModel random1 = RangeModelBuilder.Random(random, Threshold, general: sheet % 2 == 1, fullLoad);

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
                StateResult result = evaluator.Evaluate(model.ChestAmounts(state), model.ChestLimits(state));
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
