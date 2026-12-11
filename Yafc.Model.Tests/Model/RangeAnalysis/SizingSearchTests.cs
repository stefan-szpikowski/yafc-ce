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

    private static RangeSizing Search(RangeModel model, Action<bool[]> unbalancedFound = null) {
        using SizingSearch search = new(model, null, null, unbalancedFound, CancellationToken.None);

        return search.Run();
    }

    private static bool[] AllRequesting(RangeModel model) => [.. model.chests.Select(_ => true)];

    private static string Key(bool[] state) => string.Concat(state.Select(requesting => requesting ? '1' : '0'));

    [Fact]
    public void Search_FindsTheWorstCase_AndPassesOnTheUnbalancedState() {
        RangeModel model = WasteConsumer();
        List<bool[]> unbalanced = [];

        RangeSizing sizing = Search(model, unbalanced.Add);

        Assert.True(sizing.isFinished);
        // All four states were evaluated; one of them ("B full") is unbalanced, so three were sized.
        Assert.Equal(3, sizing.stateCount);
        Assert.Equal([true, false], Assert.Single(unbalanced));
        // B-alt runs only when chest A is full.
        Assert.Equal(1, MaximumOf(sizing, 2).value, 6);
        Assert.Equal([false, true], MaximumOf(sizing, 2).state);
        Assert.Equal(1, MaximumOf(sizing, 0).value, 6);
    }

    private static RangeMaximum MaximumOf(RangeSizing sizing, int column) => sizing.ColumnMaximum(column)!.Value;

    [Fact]
    public void SheetWithoutABalancedState_HasNoMaxima() {
        // The sheet must deliver X (a constant row, like a desired product), which nothing makes, so every state is unbalanced.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int x = builder.Row(RangeRowKind.Equal, 1);
        builder.Column((a, 1));
        builder.Column((x, -1));
        List<bool[]> unbalanced = [];

        RangeSizing sizing = Search(builder.Build(Threshold), unbalanced.Add);

        Assert.Equal(2, unbalanced.Count);
        Assert.Null(sizing.ColumnMaximum(0));
        Assert.Null(sizing.ColumnMaximum(1));
    }

    /// <summary>
    /// A random sheet with six chests, on which the search goes beyond the simple states: it also evaluates the states to which the linear
    /// approximation of a column points. Each maximum is the plan of its own state.
    /// </summary>
    [Fact]
    public void Search_OnASheetWithSixChests_SizesEachMaximumByTheStateThatProducedIt() {
        RangeModelBuilder builder = new();
        int r0 = builder.Chest(0, 1.06);
        int r1 = builder.Chest(0, 0.64, RangeRowKind.AtLeast);
        int r2 = builder.Chest(0, 1.78);
        int r3 = builder.Chest(0, 1.47);
        int r4 = builder.Chest(0, 1.44);
        int r5 = builder.Chest(0, 1.6);
        int r6 = builder.Row();
        int r7 = builder.Row();
        int r8 = builder.Row(RangeRowKind.AtLeast, 0);
        int r9 = builder.Row();
        builder.Column((r0, 0.75), (r9, -1.83), (r7, -0.68));
        builder.Column((r1, 0.52), (r9, -0.48));
        builder.Column((r2, 1.1), (r8, 1.17));
        builder.Column((r3, 0.88), (r9, -2.45));
        builder.Column((r4, 0.77), (r6, 1.06));
        builder.Column((r5, 1.2), (r7, 0.76), (r9, 1.88));
        builder.Column((r6, -1.17), (r7, -0.38));
        builder.Column((r9, 2.43));
        builder.Column((r9, 0.54));
        builder.Column((r8, -1.84), (r7, 0.61));
        builder.Column((r6, 0.72));
        RangeModel model = RangeModelBuilder.WithCosts(builder.Build(Threshold), [1.13, 0.86, 0.55, 1.06, 0.65, 0.89, 0.5, 0.94, 1.26, 0.78, 1.03]);
        using StateEvaluator evaluator = new(model);

        RangeSizing sizing = Search(model);

        for (int column = 0; column < model.columnCount; column++) {
            RangeMaximum maximum = MaximumOf(sizing, column);
            double[] plan = evaluator.Evaluate(model.ChestAmounts(maximum.state)).recipesPerSecond!;
            Assert.Equal(maximum.value, plan[column], 6);
        }
    }

    [Fact]
    public void ShownScenario_IsInTheFirstPublishedMaxima() {
        // The player shows the state "chest A full", in which B-alt runs; the first snapshot must already have that maximum.
        RangeModel model = WasteConsumer();
        List<RangeSizing> snapshots = [];
        using SizingSearch search = new(model, [[false, true]], snapshots.Add, null, CancellationToken.None);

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

    [Fact]
    public void Evaluate_SolvesTheNormalLpWithoutThePresolve_WhenGlopFailsAfterThePresolve() {
        // The loop of SolverModelTests.Solve_FindsTheSolution_WhenGlopFailsAfterThePresolve: GLOP's presolve returns ABNORMAL for it, although
        // the solution without the presolve is easy. The chest has its own recipe.
        RangeModelBuilder builder = new();
        int chest = builder.Chest(0, 1);
        int[] links = [.. Enumerable.Range(0, 8).Select(_ => builder.Row())];
        builder.Column((links[1], 1), (links[2], -1));
        builder.Column((links[2], 1), (links[3], -1));
        builder.Column((links[0], -1), (links[3], 1));
        builder.Column((links[1], -1), (links[4], 1));
        builder.Column((links[4], -100), (links[5], 100));
        builder.Column((links[4], 100), (links[5], -150));
        builder.Column((links[5], -100), (links[6], -30), (links[7], 30));
        builder.Column((links[0], 1), (links[6], 500), (links[7], -500));
        builder.Column((chest, 1));
        RangeModel model = RangeModelBuilder.WithCosts(builder.Build(Threshold), [1, 1, 1, 1, 1, 6, 1, 1, 1]);
        using StateEvaluator evaluator = new(model);

        StateResult result = evaluator.Evaluate([1]);

        Assert.Equal(StateClass.Balanced, result.status);
        Assert.Equal(1, evaluator.statistics.normal);
        Assert.Equal([0, 0, 0, 0, 0, 0, 0, 0, 1], result.recipesPerSecond!, (x, y) => Math.Abs(x - y) < 1e-9);
        // The next state is solved by the normal LP too, now without the presolve.
        Assert.Equal(StateClass.Balanced, evaluator.Evaluate([0.5]).status);
        Assert.Equal(2, evaluator.statistics.normal);
    }

    [Fact]
    public void Evaluate_SolvesTheNormalLpWithoutThePresolve_WhenThePresolveReportsABalancedStateAsInfeasible() {
        // The model of SolverModelTests.Solve_FindsTheSolution_WhenThePresolveReportsAFeasibleModelAsInfeasible, with its goal as a chest: GLOP's
        // presolve reports it as infeasible, without failing (ABNORMAL). The link with only production allows overproduction.
        RangeModelBuilder builder = new();
        int[] rows = [builder.Chest(0, 1), builder.Row(RangeRowKind.AtLeast), .. Enumerable.Range(0, 6).Select(_ => builder.Row())];
        (int row, int column, double amount)[] entries = [
            (0, 0, 1), (2, 0, -1), (2, 1, 5), (3, 1, -150), (1, 2, 1), (5, 2, -3), (1, 3, 2), (4, 4, 600), (4, 5, 200), (3, 6, 100),
            (7, 6, 30), (6, 6, -30), (6, 7, 500), (5, 7, 66.666664f), (7, 7, -500), (4, 8, -800), (2, 8, -1), (4, 9, -350),
        ];

        for (int column = 0; column < 10; column++) {
            builder.Column([.. entries.Where(e => e.column == column).Select(e => (rows[e.row], e.amount))]);
        }

        RangeModel model = RangeModelBuilder.WithCosts(builder.Build(Threshold),
            [0.27625f, 6.4049997f, 0.8825f, 6.2400007f, 6.4975f, 6.0724998f, 7.245f, 54.300003f, 5.1349998f, 3.7150002f]);
        using StateEvaluator evaluator = new(model);

        StateResult result = evaluator.Evaluate([1]);

        Assert.Equal(StateClass.Balanced, result.status);
        // Sized by the cheapest plan, not by the fallbacks.
        Assert.Equal((1, 0, 0), (evaluator.statistics.normal, evaluator.statistics.limited, evaluator.statistics.phase1Fallback));
        Assert.Equal([1, 0.2, 0.4, 0, 0, 0, 0.3, 0.018, 0, 0], result.recipesPerSecond!, (x, y) => Math.Abs(x - y) < 1e-6);
    }

    [Fact]
    public void Evaluate_SizesABalancedStateByTheNormalLp_WhenItsSolutionIsLessExactThanTheThreshold() {
        // The model of Evaluate_SolvesTheNormalLpWithoutThePresolve_WhenThePresolveReportsABalancedStateAsInfeasible at a large amount, with a small
        // threshold: the solution of the normal LP is off by about 1e-5 (the noise of the solver), but the phase-1 LP balances the state.
        RangeModelBuilder builder = new();
        int[] rows = [builder.Chest(0, 1e9), builder.Row(RangeRowKind.AtLeast), .. Enumerable.Range(0, 6).Select(_ => builder.Row())];
        (int row, int column, double amount)[] entries = [
            (0, 0, 1), (2, 0, -1), (2, 1, 5), (3, 1, -150), (1, 2, 1), (5, 2, -3), (1, 3, 2), (4, 4, 600), (4, 5, 200), (3, 6, 100),
            (7, 6, 30), (6, 6, -30), (6, 7, 500), (5, 7, 66.666664f), (7, 7, -500), (4, 8, -800), (2, 8, -1), (4, 9, -350),
        ];

        for (int column = 0; column < 10; column++) {
            builder.Column([.. entries.Where(e => e.column == column).Select(e => (rows[e.row], e.amount))]);
        }

        RangeModel model = RangeModelBuilder.WithCosts(builder.Build(1e-6),
            [0.27625f, 6.4049997f, 0.8825f, 6.2400007f, 6.4975f, 6.0724998f, 7.245f, 54.300003f, 5.1349998f, 3.7150002f]);
        using StateEvaluator evaluator = new(model);

        StateResult result = evaluator.Evaluate([1e9]);

        Assert.Equal(StateClass.Balanced, result.status);
        Assert.True(model.Imbalance(result.recipesPerSecond!, [1e9], RangeCopy.Real) > model.threshold);
        // Sized by the cheapest solution, like the normal solve, not by the fallbacks.
        Assert.Equal((0, 1, 0, 0), (evaluator.statistics.normal, evaluator.statistics.inexact, evaluator.statistics.limited,
            evaluator.statistics.phase1Fallback));
        Assert.Equal([1e9, 2e8, 4e8, 0, 0, 0, 3e8, 1.8e7, 0, 0], result.recipesPerSecond!, (x, y) => Math.Abs(x - y) <= (1e-7 * x) + 1e-6);
    }

    [Fact]
    public void Nominal_IsSolvedFirst_LikeTheNormalSolve() {
        RangeModel model = WasteConsumer();
        using CostLp normal = new(model);
        double[] expected = normal.Solve(model.ChestAmounts(AllRequesting(model)))!;

        RangeSizing sizing = Search(model);

        for (int column = 0; column < model.columnCount; column++) {
            Assert.True(MaximumOf(sizing, column).value >= expected[column] - 1e-9);
        }
    }

    /// <summary>
    /// For up to five chests, the simple states (at most two chests changed from "all requesting" or from "all full") are all the states, so
    /// the search must find the same maxima and unbalanced states as brute force.
    /// </summary>
    [BruteForceTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public void Search_EqualsBruteForce_WhenTheSimpleStatesAreAllStates(int seed) {
        Random random = new(seed);

        for (int sheet = 0; sheet < 8; sheet++) {
            RangeModel random1 = RangeModelBuilder.Random(random, Threshold, general: sheet % 2 == 1);

            if (random1.chests.Length > 5) {
                continue;
            }

            // Distinct costs make the optimum of each state unique, so the order of the solves does not matter.
            RangeModel model = RangeModelBuilder.WithCosts(random1, [.. random1.columnNames.Select(_ => 0.5 + random.NextDouble())]);
            List<bool[]> unbalanced = [];
            RangeSizing sizing = Search(model, unbalanced.Add);

            double[] maximum = Enumerable.Repeat(double.NegativeInfinity, model.columnCount).ToArray();
            int n = model.chests.Length;
            HashSet<string> expected = [];
            using StateEvaluator evaluator = new(model);

            for (int mask = 0; mask < 1 << n; mask++) {
                bool[] state = [.. Enumerable.Range(0, n).Select(i => (mask & (1 << i)) != 0)];
                StateResult result = evaluator.Evaluate(model.ChestAmounts(state));
                Assert.NotEqual(StateClass.Unknown, result.status);

                if (result.status == StateClass.Unbalanced) {
                    _ = expected.Add(Key(state));
                }

                if (result.recipesPerSecond is double[] solution) {
                    for (int column = 0; column < solution.Length; column++) {
                        maximum[column] = Math.Max(maximum[column], solution[column]);
                    }
                }
            }

            // Each state once.
            Assert.Equal(expected.Count, unbalanced.Count);
            Assert.Equal(expected, unbalanced.Select(Key).ToHashSet());

            for (int column = 0; column < model.columnCount; column++) {
                if (double.IsNegativeInfinity(maximum[column])) {
                    Assert.Null(sizing.ColumnMaximum(column));
                }
                else {
                    Assert.Equal(maximum[column], sizing.ColumnMaximum(column)!.Value.value, 4);
                }
            }
        }
    }

    [Fact]
    public void UnbalancedState_IsDescribedByTheCheapestGoods() {
        // Recipe 0 makes the product A and the by-product W1; recipe 1 turns W1 into W2. Nothing consumes W1 or W2, so the state "A requests"
        // is unbalanced, and its imbalance can be described as a surplus of W1, of W2, or as a shortage of A (all with Φ = 1).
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
            using Phase1Lp lp = new(model, RangeCopy.Real);
            StateSolution phase1 = lp.Evaluate([1]);
            Assert.Equal(StateClass.Unbalanced, phase1.status);

            StateSolution description = RangeAnalysis.DescribeImbalance(model, phase1);

            RangeRowImbalance imbalance = Assert.Single(Phase1Lp.Imbalances(model, description), i => Math.Abs(i.amount) > 1e-9);
            Assert.Equal(cheap, imbalance.row);
            Assert.Equal(1, imbalance.amount, 6); // A surplus.
        }
    }
}
