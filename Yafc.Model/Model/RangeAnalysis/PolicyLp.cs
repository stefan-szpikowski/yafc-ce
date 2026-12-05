using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Google.OrTools.LinearSolver;

namespace Yafc.Model;

/// <summary>
/// The result of a <see cref="PolicyLp"/> for one node.
/// </summary>
/// <param name="share">The share that the policy proves: in every state of the node (with the easy chests full), λ* is at least this.</param>
/// <param name="fullGains">For each hard chest that the node leaves open: an estimate of how much the LP would gain if the chest were full in
/// all states of the node (first order, from the duals); 0 for the other chests.</param>
/// <param name="requestingGains">The same, if the chest were requesting.</param>
/// <param name="vote">For each hard chest, <see langword="true"/> if it requests in the state of the node that the duals point to as the worst:
/// a chest that the node leaves open requests if fixing it full would gain more than fixing it requesting.</param>
internal sealed record PolicySolution(double share, double[] fullGains, double[] requestingGains, bool[] vote);

/// <summary>
/// The policy LP of <see cref="SlowdownBound"/>: one plan for all states of a node at once. For the hard chests D, the plan of a state z is
/// r(z) = r₀ + Σ_{i∈D} zᵢ rᵢ (zᵢ = 1 if chest i requests), and the LP finds the largest share λ that this plan gives every goal in every state
/// of the node, within the imbalance budget. The easy chests stay full (see <see cref="SlowdownBound"/>).
/// </summary>
/// <remarks>
/// <para>The bounds of each row are affine in z and λ, so a row holds in every state when it holds in the worst one, which the LP describes
/// with one term per chest: min(0, qᵢ) for a lower bound and max(0, qᵢ) for an upper bound, where qᵢ is what zᵢ = 1 adds. A node fixes some
/// chests: a full chest drops its terms, a requesting chest keeps them whole. Both only relax the LP of the parent, so one instance serves all
/// nodes by changing bounds.</para>
/// <para>The increments may decrease the base plan only on the <see cref="SetStealable">stealable</see> columns: without this restriction
/// the LP grows too slow on large sheets, and its result is valid for any restriction.</para>
/// <para>The share is not taken from the solver: <see cref="Certify"/> computes the worst imbalance of the explicit plans directly, so the
/// tolerances of the solver cannot make the bound wrong. The LP spends only <see cref="LpBudgetShare"/> of the budget, so that its rounding
/// errors fit into the rest.</para>
/// The LP is solved in the scale of <see cref="RangeModel.solverFactor"/>.
/// </remarks>
internal sealed class PolicyLp : IDisposable {
    /// <summary>The share of the budget that the LP may spend. The certificate checks the plans against the whole budget.</summary>
    public const double LpBudgetShare = 0.5;

    /// <summary>
    /// GLOP's tolerance of the rows. The default (1e-8 per row) adds up over the copies above the budget of the certificate on the sample
    /// sheets; this one did not, and the LPs did not get slower.
    /// </summary>
    private const double FeasibilityTolerance = 1e-11;

    /// <summary>How often a cancellation interrupts the solver again, because GLOP forgets an interruption that comes before it starts.</summary>
    private static readonly TimeSpan interruptRetry = TimeSpan.FromMilliseconds(50);

    private readonly RangeModel model;
    /// <summary>The hard chests.</summary>
    private readonly int[] hard;
    /// <summary>For each chest, its index in <see cref="hard"/>, or -1.</summary>
    private readonly int[] hardOfChest;
    /// <summary>The imbalance budget of the states with the easy chests full, per second.</summary>
    private readonly double budget;
    private readonly Solver solver;
    private readonly Variable share;
    private readonly Variable[] basePlan;
    /// <summary>For each hard chest and column: the increment is increases minus decreases.</summary>
    private readonly Variable[][] increases, decreases;
    /// <summary>The rows whose bounds depend on the state or on λ, and their bounds; the other rows hold exactly in every copy.</summary>
    private readonly RobustRow[] robustRows;
    /// <summary>For each hard chest, how the LP treats it now: <see langword="null"/> open, or fixed requesting or full.</summary>
    private readonly bool?[] applied;
    private readonly double[] fullAmounts, requestingAmounts;

    /// <summary>For tests, on the current thread: the nodes that this returns <see langword="true"/> for are not solved, as if the solver failed.</summary>
    [ThreadStatic] internal static Func<bool?[], bool>? simulatedFailure;

    /// <param name="hard">The hard chests, each with its increment.</param>
    /// <param name="budget">The imbalance budget of the states with the easy chests full, per second.</param>
    public PolicyLp(RangeModel model, int[] hard, double budget) {
        this.model = model;
        this.hard = hard;
        this.budget = budget;
        hardOfChest = new int[model.chests.Length];
        Array.Fill(hardOfChest, -1);

        for (int i = 0; i < hard.Length; i++) {
            hardOfChest[hard[i]] = i;
        }

        bool[] allRequesting = new bool[model.chests.Length];
        Array.Fill(allRequesting, true);
        fullAmounts = model.ChestAmounts(new bool[model.chests.Length]);
        requestingAmounts = model.ChestAmounts(allRequesting);
        double factor = model.solverFactor;
        int copies = hard.Length + 1;

        solver = Solver.CreateSolver("GLOP_LINEAR_PROGRAMMING");
        share = solver.MakeNumVar(0, 1, "share");
        solver.Objective().SetCoefficient(share, 1);
        solver.Objective().SetMaximization();
        Constraint budgetRow = solver.MakeConstraint(0, LpBudgetShare * budget * factor, "budget");

        // Copy 0 is the base plan, copy i + 1 the increment of hard chest i. Each copy produces e on each robust row; the exact rows hold in each
        // copy (in the increments without an imbalance).
        List<RobustRow> robust = [];
        Constraint?[][] rows = new Constraint?[copies][];

        for (int copy = 0; copy < copies; copy++) {
            rows[copy] = new Constraint?[model.rowCount];
        }

        for (int row = 0; row < model.rowCount; row++) {
            if (model.rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            RobustRow? robustRow = RobustRow.Create(model, row, OwnHard(row), fullAmounts, requestingAmounts);

            for (int copy = 0; copy < copies; copy++) {
                double amount = robustRow != null || copy > 0 ? 0 : model.ShareBounds(row, fullAmounts, 0).min * factor;
                Constraint constraint = solver.MakeConstraint(amount, amount, model.rowNames[row]);
                rows[copy][row] = constraint;

                if (copy == 0) {
                    Variable positive = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + row);
                    Variable negative = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + row);
                    constraint.SetCoefficient(positive, 1);
                    constraint.SetCoefficient(negative, -1);
                    budgetRow.SetCoefficient(positive, 1);
                    budgetRow.SetCoefficient(negative, 1);
                }

                if (robustRow != null) {
                    Variable production = solver.MakeNumVar(double.NegativeInfinity, double.PositiveInfinity, "e" + copy + "_" + row);
                    constraint.SetCoefficient(production, -1);
                    robustRow.productions.Add(production);
                }
            }

            if (robustRow != null) {
                robust.Add(robustRow);
            }
        }

        robustRows = [.. robust];
        basePlan = new Variable[model.columnCount];
        increases = new Variable[hard.Length][];
        decreases = new Variable[hard.Length][];

        for (int column = 0; column < model.columnCount; column++) {
            double limit = model.ColumnUpperBound(column, RangeCopy.Real);
            basePlan[column] = solver.MakeNumVar(0, limit * factor, model.columnNames[column]);
            SetEntries(rows[0], basePlan[column], column, 1);
        }

        for (int i = 0; i < hard.Length; i++) {
            increases[i] = new Variable[model.columnCount];
            decreases[i] = new Variable[model.columnCount];

            for (int column = 0; column < model.columnCount; column++) {
                double limit = model.ColumnUpperBound(column, RangeCopy.Real) > 0 ? double.PositiveInfinity : 0;
                increases[i][column] = solver.MakeNumVar(0, limit, "p" + i + "_" + column);
                decreases[i][column] = solver.MakeNumVar(0, 0, "n" + i + "_" + column);
                SetEntries(rows[i + 1], increases[i][column], column, 1);
                SetEntries(rows[i + 1], decreases[i][column], column, -1);
            }
        }

        // The plan of every state is within the bounds of the columns: r₀ minus all decreases is at least 0, r₀ plus all increases at most the limit.
        for (int column = 0; column < model.columnCount && hard.Length > 0; column++) {
            Constraint lowest = solver.MakeConstraint(0, double.PositiveInfinity, "low" + column);
            lowest.SetCoefficient(basePlan[column], 1);
            double limit = model.ColumnUpperBound(column, RangeCopy.Real);
            Constraint? highest = double.IsFinite(limit) ? solver.MakeConstraint(double.NegativeInfinity, limit * factor, "high" + column) : null;
            highest?.SetCoefficient(basePlan[column], 1);

            for (int i = 0; i < hard.Length; i++) {
                lowest.SetCoefficient(decreases[i][column], -1);
                highest?.SetCoefficient(increases[i][column], 1);
            }
        }

        foreach (RobustRow row in robustRows) {
            row.lower?.Build(solver, share, row, factor, hard.Length);
            row.upper?.Build(solver, share, row, factor, hard.Length);
        }

        applied = new bool?[hard.Length];
        long iterationLimit = Math.Max(10_000, 10L * ((3L * solver.NumConstraints()) + solver.NumVariables()));
        _ = solver.SetSolverSpecificParametersAsString("use_dual_simplex:true primal_feasibility_tolerance:"
            + FeasibilityTolerance.ToString(CultureInfo.InvariantCulture) + " max_number_of_iterations:" + iterationLimit.ToString(CultureInfo.InvariantCulture));

        void SetEntries(Constraint?[] copyRows, Variable variable, int column, double sign) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                copyRows[row]!.SetCoefficient(variable, sign * amount); // null-forgiving: entries are never on free rows.
            }
        }
    }

    /// <summary>Returns the index in <see cref="hard"/> of the chest of a row, or -1.</summary>
    private int OwnHard(int row) => model.chestOfRow[row] is int chest and >= 0 ? hardOfChest[chest] : -1;

    /// <summary>
    /// Sets the columns on which the increments may decrease the base plan. Allowing more columns only relaxes the LP.
    /// </summary>
    public void SetStealable(bool[] columns) {
        for (int i = 0; i < hard.Length; i++) {
            for (int column = 0; column < model.columnCount; column++) {
                bool open = columns[column] && model.ColumnUpperBound(column, RangeCopy.Real) > 0;
                decreases[i][column].SetBounds(0, open ? double.PositiveInfinity : 0);
            }
        }
    }

    /// <summary>
    /// Solves the LP of a node, and returns the proven share and the estimates for branching, or <see langword="null"/> if the solver failed.
    /// </summary>
    /// <param name="node">For each hard chest: <see langword="null"/> if the node leaves it open, or whether it requests.</param>
    /// <param name="parentShare">The share that the parent node proved, which holds in this node too.</param>
    /// <param name="token">Interrupts the solver and throws <see cref="OperationCanceledException"/>.</param>
    public PolicySolution? Solve(bool?[] node, double parentShare, CancellationToken token) {
        Apply(node);

        if (simulatedFailure?.Invoke(node) == true || Solve(token) != Solver.ResultStatus.OPTIMAL) {
            return null;
        }

        // The solution must be read before the next change of the LP.
        double factor = model.solverFactor;
        double lpShare = share.SolutionValue();
        double[] baseRates = new double[model.columnCount];
        double[][] increments = new double[hard.Length][];

        for (int column = 0; column < model.columnCount; column++) {
            baseRates[column] = basePlan[column].SolutionValue() / factor;
        }

        for (int i = 0; i < hard.Length; i++) {
            increments[i] = new double[model.columnCount];

            if (node[i] == false) {
                continue;
            }

            for (int column = 0; column < model.columnCount; column++) {
                increments[i][column] = (increases[i][column].SolutionValue() - decreases[i][column].SolutionValue()) / factor;
            }
        }

        double[] fullGains = new double[hard.Length];
        double[] requestingGains = new double[hard.Length];
        bool[] vote = new bool[hard.Length];

        for (int i = 0; i < hard.Length; i++) {
            if (node[i] != null) {
                vote[i] = node[i] == true;

                continue;
            }

            foreach (RobustRow row in robustRows) {
                row.lower?.AddGains(i, row.OwnTerm(i, lpShare, factor, lower: true), ref fullGains[i], ref requestingGains[i]);
                row.upper?.AddGains(i, row.OwnTerm(i, lpShare, factor, lower: false), ref fullGains[i], ref requestingGains[i]);
            }

            vote[i] = fullGains[i] > requestingGains[i];
        }

        double proven = Certify(node, baseRates, increments, parentShare, lpShare);

        return new PolicySolution(proven, fullGains, requestingGains, vote);
    }

    /// <summary>Changes the bounds of the LP from the node that it describes now to <paramref name="node"/>.</summary>
    private void Apply(bool?[] node) {
        for (int i = 0; i < hard.Length; i++) {
            if (applied[i] == node[i]) {
                continue;
            }

            foreach (RobustRow row in robustRows) {
                row.lower?.Apply(i, node[i]);
                row.upper?.Apply(i, node[i]);
            }

            applied[i] = node[i];
        }
    }

    /// <summary>Solves the LP; a cancellation interrupts the solver.</summary>
    private Solver.ResultStatus Solve(CancellationToken token) {
        token.ThrowIfCancellationRequested();
        object gate = new();
        bool solving = true;
        Solver.ResultStatus status;

        using (token.Register(Interrupt)) {
            try {
                status = solver.Solve();
            }
            finally {
                lock (gate) {
                    solving = false;
                }
            }
        }

        token.ThrowIfCancellationRequested();

        return status;

        void Interrupt() {
            lock (gate) {
                if (!solving) {
                    return;
                }

                _ = solver.InterruptSolve();
            }

            _ = Task.Delay(interruptRetry).ContinueWith(_ => Interrupt(), TaskScheduler.Default);
        }
    }

    /// <summary>
    /// Returns the largest share (between <paramref name="parentShare"/> and the share of the LP) for which the explicit plans r(z) keep the
    /// imbalance of every state of the node within the budget, computed directly; <paramref name="parentShare"/> if even that fails.
    /// </summary>
    /// <remarks>
    /// For each row, the worst state is found separately: the plans are affine in z, so the production of a row is lowest when exactly the
    /// increments that lower it are applied, and its own chest has two cases. The sum of these worst imbalances is at least the imbalance of
    /// any one state. Where r(z) leaves the bounds of a column, the plan is clipped, which changes each row by at most the coefficient times the
    /// excess; that is added too.
    /// </remarks>
    private double Certify(bool?[] node, double[] baseRates, double[][] increments, double parentShare, double lpShare) {
        int rowCount = model.rowCount;
        double[] baseRows = Productions(baseRates);
        double[][] incrementRows = new double[hard.Length][];

        for (int i = 0; i < hard.Length; i++) {
            incrementRows[i] = node[i] == false ? new double[rowCount] : Productions(increments[i]);
        }

        double clipping = 0;

        for (int column = 0; column < model.columnCount; column++) {
            double lowest = baseRates[column];
            double highest = baseRates[column];

            for (int i = 0; i < hard.Length; i++) {
                double increment = increments[i][column];
                lowest += node[i] == true ? increment : Math.Min(0, increment);
                highest += node[i] == true ? increment : Math.Max(0, increment);
            }

            double excess = Math.Max(0, -lowest) + Math.Max(0, highest - model.ColumnUpperBound(column, RangeCopy.Real));

            if (excess > 0) {
                foreach (var (_, amount) in model.columnEntries[column]) {
                    clipping += excess * Math.Abs(amount);
                }
            }
        }

        // For each row: the lowest and highest production of the other copies, and the production of the own chest's increment.
        double[] lowestOthers = new double[rowCount];
        double[] highestOthers = new double[rowCount];

        for (int row = 0; row < rowCount; row++) {
            lowestOthers[row] = highestOthers[row] = baseRows[row];
            int own = OwnHard(row);

            for (int i = 0; i < hard.Length; i++) {
                double production = incrementRows[i][row];

                if (i == own || node[i] == false) {
                    continue;
                }

                lowestOthers[row] += node[i] == true ? production : Math.Min(0, production);
                highestOthers[row] += node[i] == true ? production : Math.Max(0, production);
            }
        }

        double Imbalance(double candidate) {
            double total = clipping;

            for (int row = 0; row < rowCount; row++) {
                if (model.rowKinds[row] == RangeRowKind.Free) {
                    continue;
                }

                int own = OwnHard(row);
                double worst = 0;

                for (int state = 0; state < 2; state++) {
                    bool requesting = state == 1;

                    if (own < 0 ? requesting : node[own] is bool fixedState && fixedState != requesting) {
                        continue;
                    }

                    double added = requesting ? incrementRows[own][row] : 0;
                    var (min, max) = model.ShareBounds(row, requesting ? requestingAmounts : fullAmounts, candidate);
                    double violation = Math.Max(0, min - (lowestOthers[row] + added)) + Math.Max(0, highestOthers[row] + added - max);
                    worst = Math.Max(worst, violation);
                }

                total += worst;
            }

            return total;
        }

        double top = Math.Min(1, lpShare);

        if (Imbalance(top) <= budget) {
            return top;
        }

        double low = Math.Max(0, parentShare);

        if (Imbalance(low) > budget) {
            return parentShare;
        }

        for (int step = 0; step < 40; step++) {
            double middle = (low + top) / 2;

            if (Imbalance(middle) <= budget) {
                low = middle;
            }
            else {
                top = middle;
            }
        }

        return low;
    }

    /// <summary>Returns the production minus consumption of each row for the given recipe rates.</summary>
    private double[] Productions(double[] rates) {
        double[] productions = new double[model.rowCount];

        for (int column = 0; column < model.columnCount; column++) {
            if (rates[column] == 0) {
                continue;
            }

            foreach (var (row, amount) in model.columnEntries[column]) {
                productions[row] += amount * rates[column];
            }
        }

        return productions;
    }

    public void Dispose() => solver.Dispose();

    /// <summary>
    /// A row whose bounds depend on the state or on λ. Each bound is a + λ b + z_own (c + λ d), where z_own is 1 if the row's own chest
    /// requests.
    /// </summary>
    private sealed class RobustRow(int own) {
        /// <summary>The index in <see cref="hard"/> of the row's chest, or -1.</summary>
        public int own { get; } = own;
        /// <summary>For each copy: its production minus consumption of the row.</summary>
        public List<Variable> productions { get; } = [];
        public RobustBound? lower { get; private init; }
        public RobustBound? upper { get; private init; }

        /// <summary>Returns the robust row, or <see langword="null"/> if the row has the same exact bound in every state.</summary>
        public static RobustRow? Create(RangeModel model, int row, int own, double[] fullAmounts, double[] requestingAmounts) {
            var full0 = model.ShareBounds(row, fullAmounts, 0);
            var full1 = model.ShareBounds(row, fullAmounts, 1);
            var (requesting0, requesting1) = own < 0 ? (full0, full1)
                : (model.ShareBounds(row, requestingAmounts, 0), model.ShareBounds(row, requestingAmounts, 1));

            if (full0.min == full0.max && full0 == full1 && full0 == requesting0 && full0 == requesting1) {
                return null;
            }

            return new RobustRow(own) {
                lower = RobustBound.Create(true, full0.min, full1.min, requesting0.min, requesting1.min),
                upper = RobustBound.Create(false, full0.max, full1.max, requesting0.max, requesting1.max),
            };
        }

        /// <summary>Returns qᵢ of the solution: what chest i requesting adds to the production of the row, minus what it adds to the bound.</summary>
        public double OwnTerm(int i, double lpShare, double factor, bool lower) {
            RobustBound bound = (lower ? this.lower : upper)!; // null-forgiving: called only for an existing bound.
            double added = i == own ? (bound.ownConstant + (lpShare * bound.ownPerShare)) * factor : 0;

            return productions[i + 1].SolutionValue() - added;
        }
    }

    /// <summary>One bound of a <see cref="RobustRow"/>: a + λ b + z_own (c + λ d).</summary>
    private sealed class RobustBound {
        private bool isLower;
        private double constant, perShare;
        public double ownConstant { get; private set; }
        public double ownPerShare { get; private set; }
        /// <summary>For each hard chest: its worst term, min(0, qᵢ) for a lower bound or max(0, qᵢ) for an upper one.</summary>
        private Variable[] terms = [];
        /// <summary>For each hard chest: the term is at most (lower) or at least (upper) qᵢ.</summary>
        private Constraint[] links = [];
        /// <summary>For each hard chest: the amount of its link while the link holds.</summary>
        private double[] linkAmounts = [];

        /// <summary>Returns the bound from its values at λ = 0 and 1, full and requesting, or <see langword="null"/> if it is infinite.</summary>
        public static RobustBound? Create(bool isLower, double full0, double full1, double requesting0, double requesting1) {
            if (double.IsInfinity(full0)) {
                return null;
            }

            return new RobustBound {
                isLower = isLower,
                constant = full0,
                perShare = full1 - full0,
                ownConstant = requesting0 - full0,
                ownPerShare = requesting1 - requesting0 - (full1 - full0),
            };
        }

        /// <summary>
        /// Adds the constraints: lower: e₀ - λ b + Σᵢ wᵢ ≥ a, with wᵢ ≤ 0 and wᵢ ≤ qᵢ; upper: e₀ - λ b + Σᵢ uᵢ ≤ a, with uᵢ ≥ 0 and uᵢ ≥ qᵢ.
        /// </summary>
        public void Build(Solver solver, Variable share, RobustRow row, double factor, int hardCount) {
            Constraint outer = isLower ? solver.MakeConstraint(constant * factor, double.PositiveInfinity, "")
                : solver.MakeConstraint(double.NegativeInfinity, constant * factor, "");
            outer.SetCoefficient(row.productions[0], 1);
            outer.SetCoefficient(share, -perShare * factor);
            terms = new Variable[hardCount];
            links = new Constraint[hardCount];
            linkAmounts = new double[hardCount];

            for (int i = 0; i < hardCount; i++) {
                bool own = i == row.own;
                terms[i] = isLower ? solver.MakeNumVar(double.NegativeInfinity, 0, "") : solver.MakeNumVar(0, double.PositiveInfinity, "");
                outer.SetCoefficient(terms[i], 1);
                double amount = own ? -ownConstant * factor : 0;
                linkAmounts[i] = amount;
                links[i] = isLower ? solver.MakeConstraint(double.NegativeInfinity, amount, "") : solver.MakeConstraint(amount, double.PositiveInfinity, "");
                links[i].SetCoefficient(terms[i], 1);
                links[i].SetCoefficient(row.productions[i + 1], -1);

                if (own) {
                    links[i].SetCoefficient(share, ownPerShare * factor);
                }
            }
        }

        /// <summary>
        /// Fixes or opens hard chest i: a full chest drops the link (its term becomes 0), a requesting chest drops the bound of its term (its term
        /// becomes qᵢ), and an open chest keeps both.
        /// </summary>
        public void Apply(int i, bool? requesting) {
            double amount = linkAmounts[i];

            if (requesting == false) {
                links[i].SetBounds(double.NegativeInfinity, double.PositiveInfinity);
            }
            else {
                links[i].SetBounds(isLower ? double.NegativeInfinity : amount, isLower ? amount : double.PositiveInfinity);
            }

            if (isLower) {
                terms[i].SetBounds(double.NegativeInfinity, requesting == true ? double.PositiveInfinity : 0);
            }
            else {
                terms[i].SetBounds(requesting == true ? double.NegativeInfinity : 0, double.PositiveInfinity);
            }
        }

        /// <summary>
        /// Adds the estimated gains of fixing chest i: full gains the dual of the link times how much the term lowers the bound, requesting gains
        /// the reduced cost of the term's bound times qᵢ beyond it.
        /// </summary>
        public void AddGains(int i, double ownTerm, ref double fullGain, ref double requestingGain) {
            double term = terms[i].SolutionValue();
            fullGain += Math.Abs(links[i].DualValue()) * Math.Abs(term);
            requestingGain += Math.Abs(terms[i].ReducedCost()) * Math.Max(0, isLower ? ownTerm : -ownTerm);
        }
    }
}
