using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Google.OrTools.LinearSolver;
using Serilog;
using Yafc.Core;

namespace Yafc.Model;

/// <summary>
/// The outcome of Stage A.
/// </summary>
internal enum StageAStatus {
    /// <summary>A state deadlocks; see <see cref="StageAResult.witness"/>.</summary>
    Deadlock,
    /// <summary>No state deadlocks, and this is proven.</summary>
    Proven,
    /// <summary>No deadlock was found, but the proof did not finish; <see cref="StageAResult.bound"/> limits the imbalance of every state.</summary>
    NotProven,
}

/// <summary>
/// The result of <see cref="DeadlockProver.Run"/>.
/// </summary>
/// <param name="status">The outcome.</param>
/// <param name="witness">For a deadlock: for each chest, <see langword="true"/> if it requests (Max), <see langword="false"/> if it is full (Min).</param>
/// <param name="witnessSolution">For a deadlock: the phase-1 solution of the witness state, which names the unbalanced links.</param>
/// <param name="bound">A proven upper bound of the weighted imbalance of every state, per second (infinite if unknown).</param>
/// <param name="milpUnavailable">The MILP step was needed but SCIP is not available.</param>
internal sealed record StageAResult(StageAStatus status, bool[]? witness, StateSolution? witnessSolution, double bound, bool milpUnavailable);

/// <summary>
/// Stage A of the range analysis: finds a combination of full and requesting chests that the sheet cannot balance within the
/// tolerance (a deadlock), or proves that there is none.
/// See "Deadlock search (Stage A)" in Docs/OutputChestModeRFC.md.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>The single chests: the phase-1 LPs of the state "all chests full" (r₀, ρ₀) and of each chest alone in the homogeneous copy (rᵢ, ρᵢ).
/// For every state S, r₀ + Σ_{i∈S} rᵢ is an explicit solution, so ρ₀ + Σᵢ ρᵢ ≤ θ proves that no state deadlocks.</item>
/// <item>Otherwise, the MILP of the dual formulation with tight bounds of the dual variables of the chest rows, which finds a witness or proves
/// that there is none (SCIP; within a time budget).</item>
/// <item>Every witness is minimised: its full chests are moved back to requesting while the state still deadlocks.</item>
/// </list>
/// </remarks>
internal static class DeadlockProver {
    private static readonly ILogger logger = Logging.GetLogger(typeof(DeadlockProver));

    /// <summary>The safety margin of the bounds of the dual variables.</summary>
    private const double DualBoundMargin = 1e-6;
    /// <summary>How many witnesses of the MILP may fail the check by the phase-1 LP before the search gives up.</summary>
    private const int MaxRejectedWitnesses = 10;

    /// <param name="model">The model to analyse.</param>
    /// <param name="proofTimeLimit">The time budget of the MILP.</param>
    /// <param name="recheck">States to check first, in order: the scenario that the sheet shows and the scenarios that the player viewed before.
    /// The first one that still deadlocks is returned without minimisation, so the player keeps working on scenarios they know.</param>
    /// <param name="progress">Receives a short description of the current step.</param>
    /// <param name="token">Cancels the analysis by throwing <see cref="OperationCanceledException"/>.</param>
    public static StageAResult Run(RangeModel model, TimeSpan proofTimeLimit, IReadOnlyList<bool[]>? recheck, Action<RangeAnalysisStep>? progress,
        CancellationToken token) {

        int n = model.chests.Length;
        using Phase1Lp real = new(model, homogeneousCopy: false);

        foreach (bool[] state in recheck ?? []) {
            token.ThrowIfCancellationRequested();

            if (state.Length == n) {
                StateSolution check = real.Evaluate(model.ChestAmounts(state));

                if (check.status == StateClass.Deadlock) {
                    return new StageAResult(StageAStatus.Deadlock, state, check, double.PositiveInfinity, false);
                }
            }
        }

        progress?.Invoke(RangeAnalysisStep.SingleChests);
        token.ThrowIfCancellationRequested();
        bool[] allRequesting = new bool[n];
        Array.Fill(allRequesting, true);
        StateSolution nominal = real.Evaluate(model.ChestAmounts(allRequesting));

        if (nominal.status == StateClass.Deadlock) {
            return new StageAResult(StageAStatus.Deadlock, allRequesting, nominal, double.PositiveInfinity, false);
        }

        bool[] allFull = new bool[n];
        StateSolution baseState = real.Evaluate(model.ChestAmounts(allFull));

        if (baseState.status == StateClass.Deadlock) {
            return Minimise(model, real, allFull, baseState, token);
        }

        double bound = baseState.status == StateClass.Balanced ? baseState.residual : double.PositiveInfinity;
        using (Phase1Lp copy = new(model, homogeneousCopy: true)) {
            for (int i = 0; i < n; i++) {
                token.ThrowIfCancellationRequested();
                double[] amounts = new double[n];
                amounts[i] = model.chests[i].delta;
                StateSolution single = copy.Evaluate(amounts);
                bound += single.status == StateClass.Unknown ? double.PositiveInfinity : single.residual;

                if (model.isHomogeneous && single.status == StateClass.Deadlock) {
                    // In a homogeneous model the copy is the model, and this is the state in which only chest i requests.
                    bool[] onlyThis = new bool[n];
                    onlyThis[i] = true;

                    return Minimise(model, real, onlyThis, single, token);
                }

                if (!model.isHomogeneous) {
                    bool[] onlyThis = new bool[n];
                    onlyThis[i] = true;
                    StateSolution state = real.Evaluate(model.ChestAmounts(onlyThis));

                    if (state.status == StateClass.Deadlock) {
                        return Minimise(model, real, onlyThis, state, token);
                    }
                }
            }
        }

        if (bound <= model.threshold) {
            return new StageAResult(StageAStatus.Proven, null, null, bound, false);
        }

        progress?.Invoke(RangeAnalysisStep.Proof);

        return RunMilp(model, real, bound, proofTimeLimit, token);
    }

    /// <summary>
    /// Moves the full chests of a deadlocked state back to requesting (Max, the nominal state) one by one, in the order of the chests, keeping each
    /// change while the state still deadlocks. The passes repeat until nothing changes, because the imbalance is not monotonic in the full chests:
    /// a chest that had to stay full can become movable after a later change. Then no single full chest of the result can be moved back.
    /// </summary>
    internal static StageAResult Minimise(RangeModel model, Phase1Lp real, bool[] witness, StateSolution solution, CancellationToken token) {
        bool[] state = (bool[])witness.Clone();
        bool changed = true;

        while (changed) {
            changed = false;

            for (int i = 0; i < state.Length; i++) {
                if (state[i]) {
                    continue;
                }

                token.ThrowIfCancellationRequested();
                state[i] = true;
                StateSolution candidate = real.Evaluate(model.ChestAmounts(state));

                if (candidate.status == StateClass.Deadlock) {
                    solution = candidate;
                    changed = true;
                }
                else {
                    state[i] = false;
                }
            }
        }

        return new StageAResult(StageAStatus.Deadlock, state, solution, double.PositiveInfinity, false);
    }

    /// <summary>
    /// Searches a deadlock with the MILP, or proves that there is none, within the time limit.
    /// </summary>
    /// <param name="real">The phase-1 LP of the model, which checks every witness of the MILP.</param>
    /// <param name="bound">The bound of the single chests, which is reported if the MILP does not finish with a better one.</param>
    internal static StageAResult RunMilp(RangeModel model, Phase1Lp real, double bound, TimeSpan timeLimit, CancellationToken token) {
        Stopwatch time = Stopwatch.StartNew();
        Solver? solver;

        try {
            solver = Solver.CreateSolver("SCIP");
        }
        catch (Exception ex) {
            logger.Error(ex, "Could not create the SCIP solver");
            solver = null;
        }

        if (solver == null) {
            return new StageAResult(StageAStatus.NotProven, null, null, bound, true);
        }

        // A witness whose phase-1 LP failed is excluded from the search without being checked, so the MILP no longer covers it: then neither
        // the infeasibility nor the bound of the MILP proves anything, and only the bound of the single chests remains (a failed LP never means
        // "no deadlock").
        bool excludedUnknown = false;

        using (solver) {
            var (lower, upper) = DualBounds(model, token);
            DeadlockMilp milp = new(solver, model, lower, upper);
            using InterruptibleSolve interruptible = new(solver, token);

            for (int attempt = 0; attempt <= MaxRejectedWitnesses; attempt++) {
                TimeSpan remaining = timeLimit - time.Elapsed;

                if (remaining <= TimeSpan.Zero) {
                    break;
                }

                solver.SetTimeLimit((long)remaining.TotalMilliseconds);
                Solver.ResultStatus status = interruptible.Solve();
                token.ThrowIfCancellationRequested();

                if (status == Solver.ResultStatus.INFEASIBLE) {
                    if (excludedUnknown) {
                        break;
                    }

                    return new StageAResult(StageAStatus.Proven, null, null, Math.Min(bound, model.threshold), false);
                }

                if (status is not (Solver.ResultStatus.OPTIMAL or Solver.ResultStatus.FEASIBLE)) {
                    double dualBound = solver.Objective().BestBound();

                    if (double.IsFinite(dualBound) && !excludedUnknown) {
                        bound = Math.Min(bound, dualBound);
                    }

                    logger.Information("The deadlock MILP stopped with {Status} after {Time} ms", status, time.ElapsedMilliseconds);
                    break;
                }

                bool[] candidate = milp.Witness();
                StateSolution check = real.Evaluate(model.ChestAmounts(candidate));

                if (check.status == StateClass.Deadlock) {
                    return Minimise(model, real, candidate, check, token);
                }

                // SCIP's tolerances can accept a state that the phase-1 LP does not confirm. Exclude it and search on.
                excludedUnknown |= check.status == StateClass.Unknown;
                milp.Exclude(candidate);
            }
        }

        if (excludedUnknown) {
            logger.Information("A witness of the deadlock MILP could not be checked, so only the bound of the single chests is reported");
        }

        if (bound <= model.threshold) {
            return new StageAResult(StageAStatus.Proven, null, null, bound, false);
        }

        return new StageAResult(StageAStatus.NotProven, null, null, bound, false);
    }

    /// <summary>
    /// Runs <see cref="Solver.Solve()"/> so that a cancellation of the token stops it. <see cref="Solver.InterruptSolve"/> is lost if it arrives
    /// before SCIP starts its search, so it is repeated until the solve returns.
    /// </summary>
    internal sealed class InterruptibleSolve : IDisposable {
        private readonly Solver solver;
        private readonly CancellationToken token;
        private readonly CancellationTokenRegistration registration;
        private readonly Lock gate = new();
        private bool solving;

        public InterruptibleSolve(Solver solver, CancellationToken token) {
            this.solver = solver;
            this.token = token;
            registration = token.Register(() => _ = Task.Run(InterruptWhileSolving));
        }

        public Solver.ResultStatus Solve() {
            lock (gate) {
                solving = true;
            }

            try {
                token.ThrowIfCancellationRequested();

                return solver.Solve();
            }
            finally {
                lock (gate) {
                    solving = false;
                }
            }
        }

        private async Task InterruptWhileSolving() {
            while (true) {
                lock (gate) {
                    if (!solving) {
                        return;
                    }

                    _ = solver.InterruptSolve();
                }

                await Task.Delay(100);
            }
        }

        public void Dispose() {
            registration.Dispose();

            lock (gate) {
                solving = false; // The solver is disposed next; the interrupts must stop before that.
            }
        }
    }

    /// <summary>
    /// Computes the smallest and the largest value of the dual variable of each chest row over the dual polytope D (tight bounds of u),
    /// with a small safety margin. A failed LP keeps the box bound.
    /// </summary>
    internal static (double[] lower, double[] upper) DualBounds(RangeModel model, CancellationToken token) {
        int n = model.chests.Length;
        double[] lower = new double[n];
        double[] upper = new double[n];
        using DualPolytope dual = new(model, dualSimplex: true);
        DualPolytope? retry = null;

        try {
            for (int i = 0; i < n; i++) {
                token.ThrowIfCancellationRequested();
                int row = model.chests[i].row;
                var (low, high) = DualPolytope.BoxBounds(model.rowKinds[row]);
                double maximum = dual.Optimise(row, true) ?? (retry ??= new(model, dualSimplex: false)).Optimise(row, true) ?? double.NaN;
                double minimum = dual.Optimise(row, false) ?? (retry ??= new(model, dualSimplex: false)).Optimise(row, false) ?? double.NaN;
                lower[i] = double.IsNaN(minimum) ? low : Math.Max(low, minimum - DualBoundMargin);
                upper[i] = double.IsNaN(maximum) ? high : Math.Min(high, maximum + DualBoundMargin);
            }
        }
        finally {
            retry?.Dispose();
        }

        return (lower, upper);
    }

    /// <summary>
    /// The dual polytope D of the phase-1 LP: Σ_ℓ w_ℓ a_ℓm u_ℓ ≤ 0 for the columns without a limit, u_ℓ in [-1, 1] (sign-restricted
    /// on the one-sided rows). The columns with a limit do not restrict u.
    /// </summary>
    private sealed class DualPolytope : IDisposable {
        private readonly Solver solver;
        private readonly Variable?[] u;

        public DualPolytope(RangeModel model, bool dualSimplex) {
            solver = Phase1Lp.CreateGlop(dualSimplex, Phase1Lp.IterationLimit(model));
            u = CreateDualVariables(solver, model);

            for (int column = 0; column < model.columnCount; column++) {
                if (model.columnLimits[column] == null) {
                    _ = AddColumnConstraint(solver, model, u, column);
                }
            }
        }

        public static (double low, double high) BoxBounds(RangeRowKind kind) => kind switch {
            RangeRowKind.Equal => (-1, 1),
            RangeRowKind.AtLeast => (0, 1),
            RangeRowKind.AtMost => (-1, 0),
            _ => (0, 0),
        };

        /// <summary>Returns the largest (or smallest) value of u of the row, or <see langword="null"/> if GLOP did not find the optimum.</summary>
        public double? Optimise(int row, bool maximise) {
            Objective objective = solver.Objective();
            objective.Clear();
            objective.SetCoefficient(u[row], 1);
            objective.SetOptimizationDirection(maximise);

            return solver.Solve() == Solver.ResultStatus.OPTIMAL ? objective.Value() : null;
        }

        public void Dispose() => solver.Dispose();
    }

    /// <summary>
    /// Creates the dual variable u of each constrained row, with its box bounds.
    /// </summary>
    private static Variable?[] CreateDualVariables(Solver solver, RangeModel model) {
        Variable?[] u = new Variable?[model.rowCount];

        for (int row = 0; row < model.rowCount; row++) {
            if (model.rowKinds[row] != RangeRowKind.Free) {
                var (low, high) = DualPolytope.BoxBounds(model.rowKinds[row]);
                u[row] = solver.MakeNumVar(low, high, "u" + row);
            }
        }

        return u;
    }

    /// <summary>
    /// Adds the dual constraint Σ_ℓ w_ℓ a_ℓm u_ℓ ≤ 0 of a column, or returns <see langword="null"/> if the column has no constrained rows.
    /// </summary>
    private static Constraint? AddColumnConstraint(Solver solver, RangeModel model, Variable?[] u, int column) {
        Constraint? constraint = null;

        foreach (var (row, amount) in model.columnEntries[column]) {
            constraint ??= solver.MakeConstraint(double.NegativeInfinity, 0, "c" + column);
            constraint.SetCoefficient(u[row], amount * model.rowWeights[row]);
        }

        return constraint;
    }

    /// <summary>
    /// The deadlock MILP (see "Formulation" in Docs/OutputChestModeRFC.md), in the witness form: find a state z with Φ(z) ≥ θ, where
    /// Φ(z) = max u_Minᵀ b + Σᵢ Δᵢ wᵢ pᵢ - Σ_limited f_m v_m over the dual polytope, and pᵢ = u_ℓ(i) zᵢ is linearised exactly with the bounds of u.
    /// SCIP stops at the first such state; INFEASIBLE proves that no state deadlocks.
    /// </summary>
    private sealed class DeadlockMilp {
        private readonly Solver solver;
        private readonly Variable[] z;

        public DeadlockMilp(Solver solver, RangeModel model, double[] lower, double[] upper) {
            this.solver = solver;
            Objective objective = solver.Objective();
            objective.SetMaximization();
            Variable?[] u = CreateDualVariables(solver, model);
            Dictionary<Variable, double> coefficients = [];

            void add(Variable variable, double value) => coefficients[variable] = coefficients.GetValueOrDefault(variable) + value;

            // The constant rows.
            for (int row = 0; row < model.rowCount; row++) {
                if (u[row] is Variable variable && model.chestOfRow[row] < 0 && model.rowAmounts[row] != 0) {
                    add(variable, model.rowAmounts[row] * model.rowWeights[row]);
                }
            }

            // The columns: a limit f adds v ≥ 0 with Σ w a u - v ≤ 0, and -f v in the objective.
            for (int column = 0; column < model.columnCount; column++) {
                Constraint? constraint = AddColumnConstraint(solver, model, u, column);

                if (constraint != null && model.columnLimits[column] is double limit) {
                    Variable v = solver.MakeNumVar(0, double.PositiveInfinity, "v" + column);
                    constraint.SetCoefficient(v, -1);
                    add(v, -limit);
                }
            }

            // The chests: u (Min + z Δ) = u Min + Δ p, with p = u z.
            z = new Variable[model.chests.Length];

            for (int i = 0; i < model.chests.Length; i++) {
                RangeChest chest = model.chests[i];
                Variable chestU = u[chest.row]!; // null-forgiving: chests are never on free rows.
                double weight = model.rowWeights[chest.row];
                double low = Math.Max(chestU.Lb(), lower[i]), high = Math.Min(chestU.Ub(), upper[i]);

                if (low > high) { // Only possible through the margins, if the polytope pins u to one value.
                    (low, high) = (Math.Min(low, high), Math.Max(low, high));
                }

                chestU.SetBounds(low, high);
                z[i] = solver.MakeBoolVar("z" + i);

                if (high <= 0) {
                    z[i].SetBounds(0, 0); // The chest alone is balanced: requesting never increases the imbalance.
                }
                else if (low >= 0) {
                    z[i].SetBounds(1, 1);
                }

                Variable p = solver.MakeNumVar(Math.Min(low, 0), Math.Max(high, 0), "p" + i);
                add(chestU, chest.min * weight);
                add(p, chest.delta * weight);

                // p ≤ high z, p ≥ low z, p ≤ u - low (1 - z), p ≥ u - high (1 - z)
                AddConstraint(double.NegativeInfinity, 0, (p, 1), (z[i], -high));
                AddConstraint(0, double.PositiveInfinity, (p, 1), (z[i], -low));
                AddConstraint(double.NegativeInfinity, -low, (p, 1), (chestU, -1), (z[i], -low));
                AddConstraint(-high, double.PositiveInfinity, (p, 1), (chestU, -1), (z[i], -high));
            }

            Constraint witness = solver.MakeConstraint(model.threshold, double.PositiveInfinity, "phi");

            foreach (var (variable, value) in coefficients) {
                objective.SetCoefficient(variable, value);
                witness.SetCoefficient(variable, value);
            }

            if (!solver.SetSolverSpecificParametersAsString("limits/solutions = 1\n")) {
                logger.Warning("SCIP did not accept limits/solutions; the deadlock MILP will search for the largest imbalance");
            }
        }

        private void AddConstraint(double low, double high, params (Variable variable, double coefficient)[] terms) {
            Constraint constraint = solver.MakeConstraint(low, high);

            foreach (var (variable, coefficient) in terms) {
                constraint.SetCoefficient(variable, coefficient);
            }
        }

        /// <summary>Returns the state of the solution: for each chest, <see langword="true"/> if it requests.</summary>
        public bool[] Witness() {
            bool[] state = new bool[z.Length];

            for (int i = 0; i < z.Length; i++) {
                state[i] = z[i].SolutionValue() > 0.5;
            }

            return state;
        }

        /// <summary>Excludes a state from the search (a no-good cut over the chests that are not fixed).</summary>
        public void Exclude(bool[] state) {
            Constraint cut = solver.MakeConstraint(1 - state.Count(requesting => requesting), double.PositiveInfinity);

            for (int i = 0; i < z.Length; i++) {
                cut.SetCoefficient(z[i], state[i] ? -1 : 1);
            }
        }
    }
}
