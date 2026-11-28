using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.OrTools.LinearSolver;
using Xunit;

namespace Yafc.Model.Tests.Model;

public class DeadlockProverTests {
    private const double Threshold = 1e-3;

    /// <summary>
    /// Recipe A makes the product A and the by-product W; recipe B makes the product B from W (or from nothing). When chest B is full and
    /// chest A requests, nothing consumes W, unless there is a void recipe for it.
    /// </summary>
    private static RangeModel WasteConsumer(double? voidLimit = null, double wasteWeight = 1, double threshold = Threshold) {
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        int b = builder.Chest(0, 1);
        int waste = builder.Row(weight: wasteWeight);
        builder.Column((a, 1), (waste, 1));
        builder.Column((b, 1), (waste, -1));
        builder.Column((b, 1)); // B can also be made without W, so B never starves.

        if (voidLimit is double limit) {
            builder.Column(limit, (waste, -1));
        }

        return builder.Build(threshold);
    }

    [Fact]
    public void WasteConsumer_FindsTheDeadlockWithAMinimalWitness() {
        RangeModel model = WasteConsumer();

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(StageAStatus.Deadlock, result.status);
        Assert.Equal([true, false], result.witness);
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
        Assert.Equal([false, true], result.witness);
        RangeRowImbalance imbalance = Phase1Lp.Imbalances(model, result.witnessSolution!)[0];
        Assert.Equal(w, imbalance.row);
        Assert.Equal(-1, imbalance.amount, 6); // A shortage of W.
    }

    [Theory]
    [InlineData(2, false)] // The void can take all the waste.
    [InlineData(0.5, true)]
    public void CappedVoid_IsADeadlockOnlyIfTheLimitIsTooSmall(double limit, bool deadlock) {
        RangeModel model = WasteConsumer(limit);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(deadlock ? StageAStatus.Deadlock : StageAStatus.Proven, result.status);
    }

    [Theory]
    [InlineData(0.5, false)] // An imbalance of half the tolerance is not a deadlock,
    [InlineData(2, true)] // twice the tolerance is.
    public void Tolerance_SeparatesSmallImbalancesFromDeadlocks(double imbalanceInTolerances, bool deadlock) {
        RangeModel model = WasteConsumer(1 - (imbalanceInTolerances * Threshold));

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(deadlock ? StageAStatus.Deadlock : StageAStatus.Proven, result.status);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(0.01, false)] // A fluid link with a tolerance 100 times larger: 0.05 × 0.01 is below the item tolerance.
    public void RowWeights_ApplyThePerTypeTolerance(double weight, bool deadlock) {
        RangeModel model = WasteConsumer(0.95, weight, threshold: 0.001);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(deadlock ? StageAStatus.Deadlock : StageAStatus.Proven, result.status);
    }

    [Fact]
    public void LimitedProducer_WithAllChestsFull_IsNotADeadlock() {
        // A row with fixed buildings is a limit in the range analysis mode: with all chests full, its machines stand still.
        RangeModelBuilder builder = new();
        int a = builder.Chest(0, 1);
        builder.Column(1, (a, 1));
        RangeModel model = builder.Build(Threshold);

        StageAResult result = RangeModelBuilder.RunStageA(model);

        Assert.Equal(StageAStatus.Proven, result.status);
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

    [Fact]
    public void Recheck_ReturnsTheFirstKnownStateThatStillDeadlocks() {
        RangeModel model = WasteConsumer();
        bool[] shown = [true, false];

        StageAResult result = DeadlockProver.Run(model, TimeSpan.FromSeconds(10), [[false, false], shown], null, CancellationToken.None);

        Assert.Equal(StageAStatus.Deadlock, result.status);
        Assert.Same(shown, result.witness);
    }

    [Fact]
    public void Cancellation_StopsTheAnalysis() {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();

        _ = Assert.Throws<OperationCanceledException>(() => DeadlockProver.Run(WasteConsumer(), TimeSpan.FromSeconds(10), null, null,
            cancellation.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RandomModels_AgreeWithBruteForce(bool general) {
        Random random = new(general ? 2 : 1);
        int deadlocks = 0, proofs = 0;

        for (int instance = 0; instance < 60; instance++) {
            RangeModel model = RangeModelBuilder.Random(random, 0.01, general);
            double maximum = RangeModelBuilder.BruteForceMaximum(model, out _);

            if (double.IsNaN(maximum) || Math.Abs(maximum - model.threshold) < 1e-6) {
                continue; // The solver failed, or the maximum is too close to the threshold to compare.
            }

            StageAResult result = RangeModelBuilder.RunStageA(model);

            if (maximum > model.threshold) {
                deadlocks++;
                Assert.Equal(StageAStatus.Deadlock, result.status);
                AssertMinimalWitness(model, result);
            }
            else {
                Assert.NotEqual(StageAStatus.Deadlock, result.status);
                Assert.True(result.bound >= maximum - 1e-7, $"Instance {instance}: the bound {result.bound} is below the maximum {maximum}.");
                proofs += result.status == StageAStatus.Proven ? 1 : 0;
            }
        }

        // Both outcomes must be covered by the random models.
        Assert.True(deadlocks >= 5, $"Only {deadlocks} models with deadlocks.");
        Assert.True(proofs >= 5, $"Only {proofs} proven models.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Milp_AgreesWithBruteForce(bool general) {
        Random random = new(general ? 4 : 3);
        int compared = 0;

        for (int instance = 0; instance < 40; instance++) {
            RangeModel model = RangeModelBuilder.Random(random, 0.01, general);
            double maximum = RangeModelBuilder.BruteForceMaximum(model, out _);

            if (double.IsNaN(maximum) || maximum < 1e-3) {
                continue;
            }

            compared++;

            // Below the maximum, the MILP must find a deadlock; above it, it must prove that there is none.
            RangeModel below = RangeModelBuilder.WithThreshold(model, maximum * 0.9);
            using (Phase1Lp real = new(below, homogeneousCopy: false)) {
                StageAResult found = DeadlockProver.RunMilp(below, real, double.PositiveInfinity, TimeSpan.FromSeconds(20), CancellationToken.None);
                Assert.Equal(StageAStatus.Deadlock, found.status);
                AssertMinimalWitness(below, found);
            }

            RangeModel above = RangeModelBuilder.WithThreshold(model, (maximum * 1.1) + 1e-4);
            using (Phase1Lp real = new(above, homogeneousCopy: false)) {
                StageAResult proof = DeadlockProver.RunMilp(above, real, double.PositiveInfinity, TimeSpan.FromSeconds(20), CancellationToken.None);
                Assert.Equal(StageAStatus.Proven, proof.status);
            }
        }

        Assert.True(compared >= 10, $"Only {compared} models compared.");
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
        bool[] witness = [false, false, true];
        using Phase1Lp real = new(model, homogeneousCopy: false);
        StateSolution solution = real.Evaluate(model.ChestAmounts(witness));
        Assert.Equal(StateClass.Deadlock, solution.status);

        StageAResult result = DeadlockProver.Minimise(model, real, witness, solution, CancellationToken.None);

        Assert.Equal([true, true, true], result.witness);
        AssertMinimalWitness(model, result);
    }

    /// <summary>
    /// Checks that the witness deadlocks, and that no full chest of it can be moved back to requesting.
    /// </summary>
    private static void AssertMinimalWitness(RangeModel model, StageAResult result) {
        bool[] witness = result.witness!;
        using Phase1Lp lp = new(model, homogeneousCopy: false);
        Assert.Equal(StateClass.Deadlock, lp.Evaluate(model.ChestAmounts(witness)).status);

        for (int i = 0; i < witness.Length; i++) {
            if (!witness[i]) {
                bool[] moved = (bool[])witness.Clone();
                moved[i] = true;
                Assert.NotEqual(StateClass.Deadlock, lp.Evaluate(model.ChestAmounts(moved)).status);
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

    [Fact]
    public async Task Scip_IsAvailableAndCanBeInterrupted() {
        // The SCIP smoke test, on every CI platform.
        using (Solver solver = Solver.CreateSolver("SCIP")) {
            Assert.NotNull(solver);

            // max x + 2y, x + y <= 3.5, x, y integer in [0, 2]: optimum x = 1, y = 2, value 5.
            Variable x = solver.MakeIntVar(0, 2, "x");
            Variable y = solver.MakeIntVar(0, 2, "y");
            Constraint c = solver.MakeConstraint(double.NegativeInfinity, 3.5);
            c.SetCoefficient(x, 1);
            c.SetCoefficient(y, 1);
            solver.Objective().SetCoefficient(x, 1);
            solver.Objective().SetCoefficient(y, 2);
            solver.Objective().SetMaximization();

            Assert.Equal(Solver.ResultStatus.OPTIMAL, solver.Solve());
            Assert.Equal(5, solver.Objective().Value(), 6);
        }

        using (Solver solver = Solver.CreateSolver("SCIP")) {
            AddMarketSplit(solver);
            var solve = Task.Run(solver.Solve);
            await Task.Delay(500);

            // An interrupt that arrives before SCIP starts its search can be lost, so repeat it until the solve stops.
            for (int i = 0; i < 150 && !solve.IsCompleted; i++) {
                Assert.True(solver.InterruptSolve());
                _ = await Task.WhenAny(solve, Task.Delay(200));
            }

            Assert.True(solve.IsCompleted, "The interrupted solve did not stop.");
        }
    }

    [Theory]
    [InlineData(0)] // Usually before SCIP starts its search.
    [InlineData(500)] // During the search.
    public async Task CancelledMilp_Stops(int cancelAfterMs) {
        using Solver solver = Solver.CreateSolver("SCIP");
        AddMarketSplit(solver);
        using CancellationTokenSource cancellation = new();
        using DeadlockProver.InterruptibleSolve interruptible = new(solver, cancellation.Token);
        Task<Solver.ResultStatus> solve = Task.Run(interruptible.Solve);

        if (cancelAfterMs > 0) {
            await Task.Delay(cancelAfterMs);
            Assert.False(solve.IsCompleted, "The MILP finished before the cancellation.");
        }

        cancellation.Cancel();

        if (await Task.WhenAny(solve, Task.Delay(TimeSpan.FromSeconds(30))) != solve) {
            // Stop SCIP before the solver is disposed, so that the failure does not crash the test host.
            while (!solve.IsCompleted) {
                _ = solver.InterruptSolve();
                _ = await Task.WhenAny(solve, Task.Delay(200));
            }

            Assert.Fail("The cancelled MILP did not stop.");
        }

        try {
            Assert.NotEqual(Solver.ResultStatus.OPTIMAL, await solve);
        }
        catch (OperationCanceledException) {
            // Cancelled before the solve started.
        }
    }

    /// <summary>
    /// Adds a market split instance (Cornuéjols &amp; Dawande) to <paramref name="solver"/>: hard for branch and bound, so it runs until it is
    /// interrupted (the time limit is 120 s).
    /// </summary>
    private static void AddMarketSplit(Solver solver) {
        Random random = new(1);
        const int rows = 6, columns = 50;
        Variable[] vars = [.. Enumerable.Range(0, columns).Select(j => solver.MakeBoolVar("x" + j))];

        for (int i = 0; i < rows; i++) {
            int[] coefficients = [.. Enumerable.Range(0, columns).Select(_ => random.Next(100))];
            Variable plus = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + i);
            Variable minus = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + i);
            Constraint c = solver.MakeConstraint(coefficients.Sum() / 2, coefficients.Sum() / 2);

            for (int j = 0; j < columns; j++) {
                c.SetCoefficient(vars[j], coefficients[j]);
            }

            c.SetCoefficient(plus, 1);
            c.SetCoefficient(minus, -1);
            solver.Objective().SetCoefficient(plus, 1);
            solver.Objective().SetCoefficient(minus, 1);
        }

        solver.Objective().SetMinimization();
        solver.SetTimeLimit(120_000);
    }
}
