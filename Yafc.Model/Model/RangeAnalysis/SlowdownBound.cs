using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Google.OrTools.LinearSolver;

namespace Yafc.Model;

/// <summary>
/// The second part of Stage A: narrows the worst slowdown from below, when the single chests prove neither that every state balances nor that
/// the witness is the worst one. It proves step by step that no state has a share λ* below a bound, which rises towards the share of the worst
/// state, until it reaches it (or 1). It runs until it finishes or the analysis is cancelled; there is no other limit.
/// See "Narrowing the worst slowdown" in Docs/OutputChestModeRFC.md.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>The easy chests: adding the plan of a chest alone in the homogeneous copy (rᵢ, ρᵢ) to any plan of any state gives a plan of the
/// state with chest i requesting, with the same share and ρᵢ more imbalance. So the easy chests (the smallest ρᵢ, at most half the threshold
/// together) can stay full: a bound proven for those states with the rest of the threshold holds for all states.</item>
/// <item>The policy LP (<see cref="PolicyLp"/>) proves a bound for a set of states (a node: some hard chests fixed, the others open) with one
/// plan for each state, affine in the state. Its root is solved with more and more stealable columns (<see cref="LargerRootColumns"/>), each
/// a relaxation of the previous one.</item>
/// <item>Then branch and bound on the hard chests, best first (the node with the lowest bound): a node is split on the chest whose fixing the
/// duals of its LP estimate to gain the most on both sides. A node is closed when the state that its duals point to is no better than its
/// bound, when its bound reaches the best known state, or when it fixes all chests. The bound is the lowest bound of the open and closed
/// nodes.</item>
/// </list>
/// The closing compares like with like: the shares of the states are computed with the budget of the policy LP, in which a node that fixes all
/// chests is exact.
/// </remarks>
internal sealed class SlowdownBound {
    private sealed record Node(bool?[] assignment, double share, int depth, double[] fullGains, double[] requestingGains);

    private static readonly bool[] sides = [false, true];

    private readonly RangeModel model;
    /// <summary>The states that <see cref="AddWitness"/> noted, until <see cref="Run"/> takes them.</summary>
    private readonly List<bool[]> newWitnesses = [];

    /// <param name="witness">The worst unbalanced state that Stage A found, or <see langword="null"/>.</param>
    public SlowdownBound(RangeModel model, bool[]? witness) {
        this.model = model;

        if (witness != null) {
            newWitnesses.Add(witness);
        }
    }

    /// <summary>The hard chests: those that the easy chests' share of the threshold does not cover. Set by <see cref="Run"/>.</summary>
    public int[] hard { get; private set; } = [];

    /// <summary>
    /// The imbalance budget of the states with the easy chests full, per second: the threshold minus the residuals of the easy chests. Set by
    /// <see cref="Run"/>.
    /// </summary>
    public double budget { get; private set; }

    /// <summary>Splits the chests into the easy and the hard ones (<see cref="hard"/>, <see cref="budget"/>).</summary>
    private void Split(CancellationToken token) {
        int n = model.chests.Length;
        double[] residuals = new double[n];

        using (Phase1Lp copy = new(model, RangeCopy.Homogeneous)) {
            for (int i = 0; i < n; i++) {
                token.ThrowIfCancellationRequested();
                double[] amounts = new double[n];
                amounts[i] = model.chests[i].delta;
                StateSolution single = copy.Evaluate(amounts);
                residuals[i] = single.status == StateClass.Unknown ? double.PositiveInfinity : single.residual;
            }
        }

        double easy = 0;
        List<int> hardChests = [];

        foreach (int i in Enumerable.Range(0, n).OrderBy(i => residuals[i])) {
            if (easy + residuals[i] <= model.threshold / 2) {
                easy += residuals[i];
            }
            else {
                hardChests.Add(i);
            }
        }

        hard = [.. hardChests.Order()];
        budget = model.threshold - easy;
    }

    /// <summary>Notes an unbalanced state that the analysis found elsewhere: the search stops at it. Can be called from any thread.</summary>
    public void AddWitness(bool[] state) {
        lock (newWitnesses) {
            newWitnesses.Add(state);
        }
    }

    /// <summary>
    /// Runs the search until it finishes, and returns the final bound: no state has a share λ* below it. Then it is the share of the worst
    /// state, up to the effect of the smaller imbalance budget of the policy LP, or 1 if every state balances.
    /// </summary>
    /// <param name="progress">Receives each higher bound.</param>
    /// <param name="candidate">Receives each state that the search evaluated with a share below all known states: an unbalanced state, which may
    /// be a worse witness.</param>
    /// <param name="token">Cancels the search by throwing <see cref="OperationCanceledException"/>.</param>
    public double Run(Action<double> progress, Action<bool[]> candidate, CancellationToken token) {
        Split(token);
        using ShareLp shares = new(model);
        using ShareLp lpShares = new(model, imbalanceBudget: PolicyLp.LpBudgetShare * budget);
        using PolicyLp policy = new(model, hard, budget, LimitedColumns(model));
        PriorityQueue<Node, (double share, int depth)> open = new();
        // The lowest share of the closed nodes, and of the known states (with the budget of the policy LP, and with the threshold).
        double closed = double.PositiveInfinity;
        double searchShare = 1;
        double knownShare = 1;
        double reported = 0;

        bool?[] root = new bool?[hard.Length];
        double rootShare = 0;
        PolicySolution? rootSolution = null;

        // The first root is the LP of the branch and bound. Each larger set of stealable columns gets its own LP: after a relaxation of the bounds,
        // the warm start was much slower than a new LP on the sample sheets.
        if (IsRootClosed(policy)) {
            return Finish(rootShare);
        }

        foreach (bool[] columns in LargerRootColumns(token)) {
            using PolicyLp larger = new(model, hard, budget, columns);

            if (IsRootClosed(larger)) {
                return Finish(rootShare);
            }
        }

        if (hard.Length == 0) {
            // The solver failed for the only state.
            return Finish(rootShare);
        }

        open.Enqueue(new Node(root, rootShare, 0, rootSolution?.fullGains ?? new double[hard.Length],
            rootSolution?.requestingGains ?? new double[hard.Length]), (rootShare, 0));

        while (open.TryDequeue(out Node? node, out _)) {
            TakeWitnesses();

            if (node.share >= searchShare - ShareLp.Noise) {
                closed = Math.Min(closed, node.share);

                continue;
            }

            int branch = Branch(node);

            foreach (bool requesting in sides) {
                bool?[] assignment = [.. node.assignment];
                assignment[branch] = requesting;
                PolicySolution? solution = policy.Solve(assignment, node.share, token);
                double share = Math.Max(node.share, solution?.share ?? 0);

                // A node that fixes all chests is closed even if the solver failed: no branching can help it.
                if (solution == null ? !assignment.Contains(null) : IsClosed(assignment, share, solution)) {
                    closed = Math.Min(closed, share);
                }
                else {
                    open.Enqueue(new Node(assignment, share, node.depth + 1, solution?.fullGains ?? new double[hard.Length],
                        solution?.requestingGains ?? new double[hard.Length]), (share, -(node.depth + 1)));
                }
            }

            Report(Math.Min(closed, open.TryPeek(out Node? lowest, out _) ? lowest.share : double.PositiveInfinity));
        }

        return Finish(closed);

        bool IsRootClosed(PolicyLp lp) {
            if (lp.Solve(root, rootShare, token) is not PolicySolution solution) {
                return false;
            }

            rootShare = Math.Max(rootShare, solution.share);
            rootSolution = solution;
            Report(rootShare);

            return IsClosed(root, rootShare, solution);
        }

        double Finish(double bound) {
            Report(bound);

            return reported;
        }

        void Report(double bound) {
            if (bound > reported) {
                reported = bound;
                progress(bound);
            }
        }

        // Decides whether a node is closed after its LP, and evaluates the state that the node fixes or that its duals point to.
        bool IsClosed(bool?[] assignment, double share, PolicySolution solution) {
            TakeWitnesses();
            bool leaf = !assignment.Contains(null);
            double voted = Evaluate(leaf ? [.. assignment.Select(z => z == true)] : solution.vote);

            return leaf || voted <= share + ShareLp.Noise || share >= searchShare - ShareLp.Noise;
        }

        // Evaluates the state of the hard chests with the easy chests full.
        double Evaluate(bool[] hardState) {
            bool[] state = new bool[model.chests.Length];

            for (int i = 0; i < hard.Length; i++) {
                state[hard[i]] = hardState[i];
            }

            return Know(state, true);
        }

        // Returns the share of a state with the budget of the policy LP, and lowers the known shares; a state that has the lowest share so far
        // is a candidate, unless it came from elsewhere.
        double Know(bool[] state, bool found) {
            token.ThrowIfCancellationRequested();
            double[] amounts = model.ChestAmounts(state);
            double share = shares.Evaluate(amounts);
            double lpShare = lpShares.Evaluate(amounts);

            if (share < knownShare - ShareLp.Noise) {
                knownShare = share;

                if (found) {
                    candidate(state);
                }
            }

            searchShare = Math.Min(searchShare, lpShare);

            return lpShare;
        }

        void TakeWitnesses() {
            bool[][] states;

            lock (newWitnesses) {
                states = [.. newWitnesses];
                newWitnesses.Clear();
            }

            foreach (bool[] state in states) {
                _ = Know(state, false);
            }
        }
    }

    /// <summary>
    /// Returns the open chest whose fixing the duals estimate to gain the most on both sides (the product of the two estimates, so that a
    /// chest that gains on one side only comes last), the first one on a tie.
    /// </summary>
    private int Branch(Node node) {
        const double Floor = 1e-12;
        int best = -1;
        double bestScore = double.NegativeInfinity;

        for (int i = 0; i < hard.Length; i++) {
            if (node.assignment[i] != null) {
                continue;
            }

            double score = Math.Max(node.fullGains[i], Floor) * Math.Max(node.requestingGains[i], Floor);

            if (score > bestScore) {
                best = i;
                bestScore = score;
            }
        }

        return best;
    }

    /// <summary>
    /// Returns the stealable columns of the roots after the first one (the columns with a limit), each set larger than the one before: the pool
    /// (<see cref="PoolColumns"/>); the pool and the columns of the phase-1 plan of all chests full. A larger set gives a bound that is at least as
    /// high, but its LP can be much slower, so the smaller ones come first. A set that is not larger is skipped.
    /// </summary>
    private IEnumerable<bool[]> LargerRootColumns(CancellationToken token) {
        bool[] limited = LimitedColumns(model);

        if (hard.Length == 0) {
            // Without increments, the columns do not matter.
            yield break;
        }

        bool[] pool = PoolColumns(model, PolicyLp.LpBudgetShare * budget, token);

        if (Count(pool) > Count(limited)) {
            yield return pool;
        }

        bool[] union = [.. pool];
        double[] allFull = model.ChestAmounts(new bool[model.chests.Length]);

        using (Phase1Lp real = new(model, RangeCopy.Real)) {
            token.ThrowIfCancellationRequested();
            AddRunning(union, real.Evaluate(allFull).recipesPerSecond);
        }

        if (Count(union) > Count(pool)) {
            yield return union;
        }

        static int Count(bool[] columns) => columns.Count(c => c);
    }

    private static bool[] LimitedColumns(RangeModel model) => [.. model.columnLimits.Select(limit => limit != null)];

    /// <summary>
    /// Returns the columns from which the increments are likely to take: those of the cheapest plan of all chests full (what the factory runs
    /// then), and for each column with a limit those of a plan of all chests full that runs it as much as possible with as little else as
    /// possible (the chain that takes its products), and the columns with a limit.
    /// </summary>
    /// <param name="imbalance">The imbalance that the plans may have, per second.</param>
    private static bool[] PoolColumns(RangeModel model, double imbalance, CancellationToken token) {
        const double OtherWeight = 1e-4;
        bool[] columns = LimitedColumns(model);
        double[] allFull = model.ChestAmounts(new bool[model.chests.Length]);

        using (CostLp cost = new(model)) {
            token.ThrowIfCancellationRequested();
            AddRunning(columns, cost.Solve(allFull));
        }

        using Solver solver = Phase1Lp.CreateGlop(dualSimplex: true, Phase1Lp.IterationLimit(model));
        double factor = model.solverFactor;
        Constraint budget = solver.MakeConstraint(0, imbalance * factor, "budget");
        Constraint?[] rows = new Constraint?[model.rowCount];

        for (int row = 0; row < model.rowCount; row++) {
            if (model.rowKinds[row] == RangeRowKind.Free) {
                continue;
            }

            var (min, max) = model.RowBounds(row, allFull, RangeCopy.Real, -1);
            Constraint constraint = solver.MakeConstraint(min * factor, max * factor, model.rowNames[row]);
            Variable positive = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + row);
            Variable negative = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + row);
            constraint.SetCoefficient(positive, 1);
            constraint.SetCoefficient(negative, -1);
            budget.SetCoefficient(positive, 1);
            budget.SetCoefficient(negative, 1);
            rows[row] = constraint;
        }

        Variable[] rates = new Variable[model.columnCount];

        for (int column = 0; column < model.columnCount; column++) {
            rates[column] = solver.MakeNumVar(0, model.ColumnUpperBound(column, RangeCopy.Real) * factor, model.columnNames[column]);

            foreach (var (row, amount) in model.columnEntries[column]) {
                rows[row]!.SetCoefficient(rates[column], amount); // null-forgiving: entries are never on free rows.
            }
        }

        solver.Objective().SetMaximization();

        for (int limited = 0; limited < model.columnCount; limited++) {
            if (model.columnLimits[limited] is not > 0) {
                continue;
            }

            token.ThrowIfCancellationRequested();

            for (int column = 0; column < model.columnCount; column++) {
                solver.Objective().SetCoefficient(rates[column], column == limited ? 1 : -OtherWeight);
            }

            if (solver.Solve() == Solver.ResultStatus.OPTIMAL) {
                AddRunning(columns, [.. rates.Select(rate => rate.SolutionValue())]);
            }
        }

        return columns;
    }

    /// <summary>Adds the columns that run in a plan (if there is one) to <paramref name="columns"/>.</summary>
    private static void AddRunning(bool[] columns, double[]? plan) {
        for (int column = 0; column < columns.Length && plan != null; column++) {
            columns[column] |= plan[column] > 0;
        }
    }
}
