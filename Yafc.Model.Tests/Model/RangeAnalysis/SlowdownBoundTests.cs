using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Xunit;

namespace Yafc.Model.Tests.Model;

/// <summary>
/// Tests of the narrowing of the worst slowdown (<see cref="SlowdownBound"/>), against brute force over all states of small sheets.
/// </summary>
public class SlowdownBoundTests {
    private const double Threshold = 1e-3;

    private sealed record Outcome(double bound, List<double> progress, List<bool[]> candidates);

    private static Outcome Run(RangeModel model, bool[] witness = null, CancellationToken token = default) {
        SlowdownBound bound = new(model, witness);
        List<double> progress = [];
        List<bool[]> candidates = [];
        double final = bound.Run(progress.Add, candidates.Add, token);

        return new Outcome(final, progress, candidates);
    }

    private static IEnumerable<bool[]> AllStates(int n)
        => Enumerable.Range(0, 1 << n).Select(mask => Enumerable.Range(0, n).Select(i => (mask & (1 << i)) != 0).ToArray());

    /// <summary>Returns the lowest share λ* of all states, with the given imbalance budget, or of the states in which the easy chests are full.</summary>
    private static double LowestShare(RangeModel model, double budget, SlowdownBound easyFull = null) {
        using ShareLp shares = new(model, imbalanceBudget: budget);
        double lowest = 1;

        foreach (bool[] state in AllStates(model.chests.Length)) {
            if (easyFull != null && Enumerable.Range(0, state.Length).Any(i => state[i] && !easyFull.hard.Contains(i))) {
                continue;
            }

            double share = shares.Evaluate(model.ChestAmounts(state));
            Assert.False(double.IsNaN(share), "The share LP failed.");
            lowest = Math.Min(lowest, share);
        }

        return lowest;
    }

    /// <summary>
    /// The bound is proven: no state has a lower share, at any time. At the end it is exact: it reaches the lowest share of the states with the
    /// easy chests full, with the imbalance budget of the policy LP, in which the closing compares the states. The bound holds for any sheet, so
    /// it is checked on all of them, also where Stage A decides (homogeneous sheets have a stall or a proof).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RandomModels_BoundIsProvenAndExactAtTheEnd(bool general) {
        Random random = new(general ? 12 : 11);
        int slowdowns = 0;

        for (int instance = 0; instance < 40; instance++) {
            RangeModel model = RangeModelBuilder.Random(random, Threshold, general);
            StageAResult stageA = RangeModelBuilder.RunStageA(model);
            SlowdownBound bound = new(model, stageA.witness);
            List<double> progress = [];
            List<bool[]> candidates = [];
            double final = bound.Run(progress.Add, candidates.Add, CancellationToken.None);
            double lowest = LowestShare(model, model.threshold);
            double lowestOfThePolicy = LowestShare(model, PolicyLp.LpBudgetShare * bound.budget, bound);

            Assert.True(final <= lowest + ShareLp.Noise, $"Instance {instance}: the bound {final} is above the lowest share {lowest}.");
            Assert.True(final >= lowestOfThePolicy - (2 * ShareLp.Noise), $"Instance {instance}: the bound {final} is below {lowestOfThePolicy}.");
            Assert.Equal(progress.Order(), progress);
            Assert.Equal(final, progress.Count > 0 ? progress[^1] : 0);

            using ShareLp shares = new(model);

            foreach (bool[] state in candidates) {
                Assert.True(shares.Evaluate(model.ChestAmounts(state)) < 1 - ShareLp.Noise, $"Instance {instance}: a candidate balances.");
            }

            slowdowns += lowest > ShareLp.Noise && lowest < 1 - ShareLp.Noise ? 1 : 0;
        }

        Assert.True(!general || slowdowns >= 5, $"Only {slowdowns} models with a slowdown.");
    }

    [Fact]
    public void Run_ProvesABalanceThatTheSingleChestsDoNot() {
        // Each chest has its own recipe, which needs a resource of which the sheet may consume just enough: every state balances, but the
        // homogeneous copy (in which the sheet may consume none) cannot serve a chest alone.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(0, 2);
        int ra = builder.Row(RangeRowKind.AtLeast, -1), rb = builder.Row(RangeRowKind.AtLeast, -1);
        builder.Column((ra, -1), (a, 1));
        builder.Column((rb, -1), (b, 2));
        RangeModel model = builder.Build(Threshold);
        Assert.Equal(StageAStatus.NotProven, RangeModelBuilder.RunStageA(model).status);

        Outcome outcome = Run(model);

        Assert.Equal(1, outcome.bound);
        Assert.Empty(outcome.candidates);
    }

    [Fact]
    public void Run_ReachesTheWorstSlowdownAndFindsItsState() {
        // A and B share the resource R, of which the sheet may consume at most 1/s: with both requesting, each gets two thirds; with one full,
        // the other gets all it needs. Only both requesting is unbalanced.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0.5, 1);
        int b = builder.Chest(0.5, 0.5 + 1e-3);
        int r = builder.Row(RangeRowKind.AtLeast, -1);
        builder.Column((a, 1), (r, -1));
        builder.Column((b, 1), (r, -1));
        RangeModel model = builder.Build(1e-6);
        double lowest = LowestShare(model, model.threshold);
        Assert.True(lowest < 1 - 1e-3);

        Outcome outcome = Run(model);

        Assert.InRange(outcome.bound, lowest - 1e-4, lowest + ShareLp.Noise);
        Assert.Contains(outcome.candidates, state => state.All(requesting => requesting));
    }

    [Fact]
    public void Run_StopsAtAKnownWitness() {
        RangeModel model = SharedResource(out bool[] worst);

        Outcome outcome = Run(model, worst);

        // The witness is known, so it is not a candidate again.
        Assert.DoesNotContain(outcome.candidates, state => state.SequenceEqual(worst));
        Assert.InRange(outcome.bound, LowestShare(model, model.threshold) - 1e-4, 1);
    }

    /// <summary>Three chests that share a resource, of which the sheet may consume at most 1.5/s: the more chests request, the less each gets.</summary>
    private static RangeModel SharedResource(out bool[] worst) {
        RangeModelBuilder builder = new();
        int r = builder.Row(RangeRowKind.AtLeast, -1.5);

        for (int i = 0; i < 3; i++) {
            int chest = builder.Chest(0.25, 1);
            builder.Column((chest, 1), (r, -1));
        }

        worst = [true, true, true];

        return builder.Build(1e-6);
    }

    [Fact]
    public void Run_WithFailingSolver_ClaimsNothing() {
        RangeModel model = SharedResource(out _);
        PolicyLp.simulatedFailure = _ => true;

        try {
            Assert.Equal(0, Run(model).bound);
        }
        finally {
            PolicyLp.simulatedFailure = null;
        }
    }

    [Fact]
    public void Run_WhenCancelled_Throws() {
        RangeModel model = SharedResource(out _);
        using CancellationTokenSource source = new();
        source.Cancel();

        _ = Assert.ThrowsAny<OperationCanceledException>(() => Run(model, token: source.Token));
    }
}
