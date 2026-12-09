using System;
using Xunit;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests of the goals of a state: whether a goal stalls (the tangent cone, <see cref="RangeCopy.Cone"/>), and the share λ* that all goals get
/// at an equal split (<see cref="ShareLp"/>).
/// </summary>
public class GoalTests {
    private const double Threshold = 1e-3;

    [Theory]
    [InlineData(RangeRowKind.Equal, 1, true)]
    [InlineData(RangeRowKind.Equal, -1, true)] // A desired ingredient: the factory must consume it.
    [InlineData(RangeRowKind.Equal, 0, false)]
    [InlineData(RangeRowKind.AtLeast, 1, true)]
    [InlineData(RangeRowKind.AtLeast, -1, false)] // At most this much may be consumed.
    [InlineData(RangeRowKind.AtMost, -1, true)]
    [InlineData(RangeRowKind.AtMost, 1, false)]
    [InlineData(RangeRowKind.Free, 1, false)]
    public void Goal_IsARowThatTheZeroPlanDoesNotSatisfy(object kind, double amount, bool goal)
        => Assert.Equal(goal, RangeModel.IsGoal((RangeRowKind)kind, amount)); // object: the enum is internal.

    private static (RangeModel model, int a, int b) WasteConsumer(double bMin = 0) => RangeModelBuilder.WasteConsumer(Threshold, bMin);

    private static StateClass Cone(RangeModel model, bool[] state, int target) {
        using Phase1Lp cone = new(model, RangeCopy.Cone);

        return cone.Evaluate(model.ChestAmounts(state), target).status;
    }

    [Fact]
    public void Cone_FindsTheChestThatGetsNothing() {
        var (model, a, b) = WasteConsumer();

        Assert.Equal(StateClass.Unbalanced, Cone(model, [true, false], a)); // A alone: its waste has nowhere to go.
        Assert.Equal(StateClass.Balanced, Cone(model, [false, true], b));
        Assert.Equal(StateClass.Balanced, Cone(model, [true, true], a));
    }

    [Fact]
    public void Cone_OpensAFullChestWithAMinimum() {
        // A full chest B still takes up to its minimum, so make-b can consume half of the waste of A: A slows down but does not stall.
        var (model, a, _) = WasteConsumer(bMin: 0.5);

        Assert.Equal(StateClass.Balanced, Cone(model, [true, false], a));
        using Phase1Lp real = new(model, RangeCopy.Real);
        Assert.Equal(StateClass.Unbalanced, real.Evaluate(model.ChestAmounts([true, false])).status);
    }

    [Fact]
    public void Cone_FindsAStallingFixedTarget() {
        // The fixed target C (1/s) is made from W, which only comes with A: when chest A is full, C stalls.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int c = builder.Row(RangeRowKind.Equal, 1);
        int w = builder.Row(RangeRowKind.AtLeast); // The surplus of W may stay.
        builder.Column((a, 1), (w, 1));
        builder.Column((c, 1), (w, -1));
        RangeModel model = builder.Build(Threshold);

        Assert.Equal([a, c], model.goalRows);
        Assert.Equal(StateClass.Unbalanced, Cone(model, [false], c));
        Assert.Equal(StateClass.Balanced, Cone(model, [true], c));
    }

    /// <summary>The budget of the share LP is the threshold, so the share may be above the exact one by about the threshold.</summary>
    private const double ShareTolerance = 2 * Threshold;

    private static double Share(RangeModel model, bool[] state) {
        using ShareLp lp = new(model);

        return lp.Evaluate(model.ChestAmounts(state));
    }

    [Fact]
    public void Share_IsOneForABalancedState_AndTheEqualSplitOtherwise() {
        var (model, _, _) = WasteConsumer(bMin: 0.5);

        Assert.Equal(1, Share(model, [true, true]), ShareTolerance);
        Assert.Equal(0.5, Share(model, [true, false]), ShareTolerance); // The full chest B takes half of the waste of A.
        Assert.Equal(1, Share(model, [false, false]), ShareTolerance);
    }

    [Fact]
    public void Share_SplitsALimitedResourceEqually() {
        // A and B each need 1 R per item, and the sheet may consume at most 1 R/s: at an equal split each chest gets half.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(0, 1);
        int r = builder.Row(RangeRowKind.AtLeast, -1);
        builder.Column((a, 1), (r, -1));
        builder.Column((b, 1), (r, -1));
        RangeModel model = builder.Build(Threshold);

        Assert.Equal(0.5, Share(model, [true, true]), ShareTolerance);
        Assert.Equal(1, Share(model, [true, false]), ShareTolerance);
    }

    [Fact]
    public void Share_CountsADesiredIngredient() {
        // The factory must consume 2 X/s, but chest A takes only 1 A/s, made from 1 X: the ingredient gets half of its amount.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int x = builder.Row(RangeRowKind.Equal, -2);
        builder.Column((a, 1), (x, -1));
        RangeModel model = builder.Build(Threshold);

        Assert.Equal([a, x], model.goalRows);
        Assert.Equal(0.5, Share(model, [true]), ShareTolerance);
        Assert.Equal(0, Share(model, [false]), ShareTolerance); // With A full, nothing consumes X.
    }

    [Theory]
    [InlineData(RangeRowKind.Equal, 2)] // A fixed target.
    [InlineData(RangeRowKind.AtLeast, 2)]
    [InlineData(RangeRowKind.Equal, -2)] // A desired ingredient.
    [InlineData(RangeRowKind.AtMost, -2)]
    public void Share_CountsAConstantGoalOfEachKind(object kind, double amount) {
        // The only recipe of the goal needs 1 R per run, of which the sheet may consume at most 1/s, and it produces (or consumes) 1 per run: the
        // goal gets half of its amount.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int goal = builder.Row((RangeRowKind)kind, amount);
        int r = builder.Row(RangeRowKind.AtLeast, -1);
        builder.Column((a, 1));
        builder.Column((r, -1), (goal, Math.Sign(amount)));
        RangeModel model = builder.Build(Threshold);

        Assert.Equal([a, goal], model.goalRows);
        Assert.Equal(0.5, Share(model, [true]), ShareTolerance);
    }

    [Theory]
    [InlineData(RangeRowKind.Equal)]
    [InlineData(RangeRowKind.AtLeast)]
    public void Share_CountsAChestAtItsAmountInTheState(object kind) {
        // Chest A takes 0.6/s when full and 1.2/s when it requests, and its only recipe needs 1 R per run, of which the sheet may consume at most
        // 0.3/s.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0.6, 1.2, (RangeRowKind)kind);
        int r = builder.Row(RangeRowKind.AtLeast, -0.3);
        builder.Column((r, -1), (a, 1));
        RangeModel model = builder.Build(Threshold);

        Assert.Equal(0.25, Share(model, [true]), ShareTolerance);
        Assert.Equal(0.5, Share(model, [false]), ShareTolerance);
    }
}
