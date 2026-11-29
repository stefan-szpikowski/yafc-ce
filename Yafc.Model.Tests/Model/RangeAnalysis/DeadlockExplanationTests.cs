using System;
using System.Linq;
using Xunit;

namespace Yafc.Model.Tests.Model;

public class DeadlockExplanationTests {
    private const double Threshold = 1e-3;

    /// <summary>
    /// Recipe 0 makes the product A and the by-product W; recipe 1 makes the product B from W. Chest A requests and chest B is full, so the
    /// waste W has no outlet.
    /// </summary>
    private static (RangeModel model, int a, int b, int waste) WasteConsumer() {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(0, 1);
        int waste = builder.Row();
        builder.Column((a, 1), (waste, 1));
        builder.Column((b, 1), (waste, -1));

        return (builder.Build(Threshold), a, b, waste);
    }

    [Fact]
    public void Waste_HasNoOutletBecauseTheProductIsNeededAndTheConsumerIsFull() {
        var (model, a, b, waste) = WasteConsumer();
        ChestState state = new([true, false]);

        DeadlockExplanation explanation = DeadlockExplanation.Create(model, state, waste)!;

        Assert.NotNull(explanation);
        Assert.Equal(1, explanation.rootImbalance, 6);
        ExplainedGood root = explanation.root;
        Assert.Equal(ExplainedGoodKind.NoOutlet, root.kind);
        Assert.Equal(1, root.value, 6);

        // Recipe 0 cannot make less W, because chest A needs its product.
        ExplanationSection notMadeLess = root.Sections().Single(s => s.question == ExplanationQuestion.NotMadeLess);
        ExplainedRecipe maker = Assert.Single(notMadeLess.recipes);
        Assert.Equal("c0", maker.name);
        Assert.Equal(ExplainedRecipeState.Runs, maker.state);
        Assert.False(maker.runsMore);
        Assert.Equal(1, maker.flow, 6);
        ExplainedBlocker product = Assert.Single(maker.blockers);
        Assert.Equal(ExplainedEffect.MakesLess, product.effect);
        Assert.Equal(model.rowNames[a], product.good.name);
        Assert.Equal(ExplainedGoodKind.NoSource, product.good.kind);
        Assert.False(product.good.chestFull);
        Assert.Equal(1, product.good.chestAmount!.Value, 6);

        // Recipe 1 cannot use more W, because chest B is full.
        ExplanationSection notUsedMore = root.Sections().Single(s => s.question == ExplanationQuestion.NotUsedMore);
        ExplainedRecipe consumer = Assert.Single(notUsedMore.recipes);
        Assert.Equal("c1", consumer.name);
        Assert.Equal(ExplainedRecipeState.Idle, consumer.state);
        Assert.True(consumer.runsMore);
        ExplainedBlocker full = Assert.Single(consumer.blockers);
        Assert.Equal(ExplainedEffect.MakesMore, full.effect);
        Assert.Equal(model.rowNames[b], full.good.name);
        Assert.Equal(ExplainedGoodKind.NoOutlet, full.good.kind);
        Assert.True(full.good.chestFull);
    }

    [Fact]
    public void Chest_CanBeTheRoot() {
        // The same deadlock, explained from chest A: it would have to get less, because more of it would make more W.
        var (model, a, _, waste) = WasteConsumer();

        DeadlockExplanation explanation = DeadlockExplanation.Create(model, new([true, false]), a)!;

        Assert.Equal(-1, explanation.rootImbalance, 6);
        Assert.Equal(ExplainedGoodKind.NoSource, explanation.root.kind);
        ExplainedRecipe maker = Assert.Single(explanation.root.Sections().Single(s => s.question == ExplanationQuestion.NotMadeMore).recipes);
        Assert.Equal(model.rowNames[waste], Assert.Single(maker.blockers).good.name);
    }

    [Fact]
    public void BalancedState_HasNoImbalance() {
        var (model, _, _, waste) = WasteConsumer();

        DeadlockExplanation explanation = DeadlockExplanation.Create(model, new([true, true]), waste)!;

        Assert.Equal(0, explanation.rootImbalance, 9);
    }

    [Fact]
    public void Root_ThatCannotCarryTheImbalance_HasNoExplanation() {
        // Two independent deadlocks (each chest pair like WasteConsumer): one root cannot carry both.
        RangeModelBuilder builder = new();
        int a1 = builder.Chest(0, 1), b1 = builder.Chest(0, 1), w1 = builder.Row();
        int a2 = builder.Chest(0, 1), b2 = builder.Chest(0, 1), w2 = builder.Row();
        builder.Column((a1, 1), (w1, 1));
        builder.Column((b1, 1), (w1, -1));
        builder.Column((a2, 1), (w2, 1));
        builder.Column((b2, 1), (w2, -1));
        RangeModel model = builder.Build(Threshold);

        Assert.Null(DeadlockExplanation.Create(model, new([true, false, true, false]), w1));
    }

    [Fact]
    public void FixedRecipe_AtItsLimit_IsTheReasonOfAShortage() {
        // Chest B requests 2/s, but its only recipe has a fixed limit of 1 recipe per second.
        RangeModelBuilder builder = new();
        int b = builder.Chest(0, 2);
        builder.Column(1, (b, 1));
        RangeModel model = builder.Build(Threshold);

        DeadlockExplanation explanation = DeadlockExplanation.Create(model, new([true]), b)!;

        Assert.Equal(-1, explanation.rootImbalance, 6);
        Assert.Equal(ExplainedGoodKind.NoSource, explanation.root.kind);
        ExplainedRecipe maker = Assert.Single(explanation.root.Sections().Single(s => s.question == ExplanationQuestion.NotMadeMore).recipes);
        Assert.Equal(ExplainedRecipeState.AtFixedLimit, maker.state);
        Assert.Empty(maker.blockers);
    }

    /// <summary>The waste consumer, with the waste row of the given kind, or without a waste row (the waste leaves the sheet freely).</summary>
    private static RangeModel WasteConsumer(RangeRowKind? wasteKind) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(0, 1);

        if (wasteKind is RangeRowKind kind) {
            int waste = builder.Row(kind);
            builder.Column((a, 1), (waste, 1));
            builder.Column((b, 1), (waste, -1));
        }
        else {
            builder.Column((a, 1));
            builder.Column((b, 1));
        }

        return builder.Build(Threshold);
    }

    [Theory]
    [InlineData(true)] // The waste link allowed overproduction before.
    [InlineData(false)] // The waste was not linked before.
    public void Cause_IsTheLinkThatTheChangeTouched(bool linkedBefore) {
        RangeModel reference = WasteConsumer(linkedBefore ? RangeRowKind.AtLeast : null);
        RangeModel model = WasteConsumer(RangeRowKind.Equal);

        var (kind, explanation) = DeadlockCause.Find(reference, model, new([true, false]));

        Assert.Equal(DeadlockCauseKind.LastChange, kind);
        Assert.Equal("r2", explanation!.root.name);
        Assert.Equal(1, explanation.rootImbalance, 6);
    }

    [Fact]
    public void Cause_OfADeadlockThatWasThereBefore_IsOlder() {
        RangeModel model = WasteConsumer(RangeRowKind.Equal);

        var (kind, explanation) = DeadlockCause.Find(model, model, new([true, false]));

        Assert.Equal(DeadlockCauseKind.OlderThanLastChange, kind);
        Assert.Null(explanation);
    }

    /// <summary>
    /// On random models, in every deadlocked state and from every root that can carry the imbalance: the root has the price 1, and every recipe
    /// that would help a good is blocked by other goods at least as much as it helps, unless it is at its fixed limit (the reduced costs).
    /// </summary>
    [Fact]
    public void RandomModels_EveryHelpingRecipeIsBlocked() {
        Random random = new(20261129);
        int explained = 0;

        for (int i = 0; i < 60; i++) {
            RangeModel model = RangeModelBuilder.Random(random, Threshold, general: i % 2 == 1, fullLoad: i % 3 == 1, overproductionLimits: i % 4 == 3);
            using Phase1Lp phase1 = new(model, homogeneousCopy: false);

            foreach (ChestState state in RangeModelBuilder.AllStates(model)) {
                StateSolution solution = phase1.Evaluate(model.ChestAmounts(state), model.ChestLimits(state));

                if (solution.status != StateClass.Deadlock) {
                    continue;
                }

                for (int row = 0; row < model.rowCount; row++) {
                    if (DeadlockExplanation.Create(model, state, row) is not DeadlockExplanation explanation
                        || Math.Abs(explanation.rootImbalance) <= Threshold) {
                        continue;
                    }

                    explained++;
                    Assert.Equal(1, explanation.root.value, 4);
                    Assert.Equal(explanation.rootImbalance > 0 ? ExplainedGoodKind.NoOutlet : ExplainedGoodKind.NoSource, explanation.root.kind);
                    AssertBlocked(explanation);
                }
            }
        }

        Assert.True(explained > 20, $"only {explained} explanations");
    }

    private static void AssertBlocked(DeadlockExplanation explanation) {
        for (int row = 0; row < explanation.model.rowCount; row++) {
            if (explanation.model.rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            foreach (ExplanationSection section in explanation.Good(row).Sections()) {
                foreach (ExplainedRecipe recipe in section.recipes) {
                    if (recipe.runsMore && recipe.state == ExplainedRecipeState.AtFixedLimit) {
                        continue;
                    }

                    double harm = recipe.blockers.Sum(b => b.harm);
                    Assert.True(harm >= recipe.help - (1e-5 * Math.Max(1, recipe.help)),
                        $"{recipe.name} helps {section.question} of {explanation.Good(row).name} by {recipe.help} but is blocked only by {harm}; "
                        + $"state {recipe.state}, rate {explanation.recipesPerSecond[recipe.column]}, limit {explanation.model.ColumnUpperBound(recipe.column, false)}, "
                        + $"reduced cost {explanation.ReducedCost(recipe.column)}");
                }
            }
        }
    }
}
