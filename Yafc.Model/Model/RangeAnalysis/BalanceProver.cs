using System;
using System.Collections.Generic;
using System.Threading;

namespace Yafc.Model;

/// <summary>
/// The outcome of Stage A.
/// </summary>
internal enum StageAStatus {
    /// <summary>A goal stalls (it gets nothing) in a state; see <see cref="StageAResult.witness"/>.</summary>
    Stall,
    /// <summary>No goal stalls, but a state is unbalanced: its goals get less than their amounts; see <see cref="StageAResult.witness"/>.</summary>
    Slowdown,
    /// <summary>No state is unbalanced, and this is proven.</summary>
    Proven,
    /// <summary>No unbalanced state was found, but the single chests do not prove that there is none; <see cref="StageAResult.bound"/> limits the
    /// imbalance of every state.</summary>
    NotProven,
}

/// <summary>
/// The result of <see cref="BalanceProver.Run"/>.
/// </summary>
/// <param name="status">The outcome.</param>
/// <param name="witness">For an unbalanced state: for each chest, <see langword="true"/> if it requests (Max), <see langword="false"/> if it is full (Min).</param>
/// <param name="witnessSolution">For an unbalanced state: the phase-1 solution of the witness state, which names the unbalanced links.</param>
/// <param name="bound">A proven upper bound of the imbalance of every state, per second (infinite if unknown).</param>
/// <param name="stalledGoal">For <see cref="StageAStatus.Stall"/>: the goal row that stalls in the witness.</param>
/// <param name="noStallProven"><see langword="true"/> if no goal stalls in any state, and this is proven.</param>
internal sealed record StageAResult(StageAStatus status, bool[]? witness, StateSolution? witnessSolution, double bound, int stalledGoal = -1,
    bool noStallProven = false);

/// <summary>
/// Stage A of the range analysis: finds a combination of full and requesting chests that the sheet cannot balance (an unbalanced state), or proves
/// that there is none.
/// See "Search for unbalanced scenarios (Stage A)" in Docs/OutputChestModeRFC.md.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>Stalls first: a goal stalls in a state when it cannot get anything at all, which the tangent cone of the state decides
/// (<see cref="RangeCopy.Cone"/>). Closing a chest (full with the minimum 0) only narrows the cone, so a goal can stall in some state exactly
/// when it stalls in its narrowest state: a chest alone (all other chests full), or all chests full for a goal that is not a chest. One cone LP
/// per goal finds all goals that can stall. Each one is minimised (<see cref="MinimiseStall"/>), and the witness is the one with the fewest
/// full chests.</item>
/// <item>The single chests: the phase-1 LPs of the state "all chests full" (r₀, ρ₀) and of each chest alone in the homogeneous copy (rᵢ, ρᵢ).
/// For every state S, r₀ + Σ_{i∈S} rᵢ is an explicit solution, so ρ₀ + Σᵢ ρᵢ ≤ θ proves that no state is unbalanced. On a homogeneous sheet
/// the cone of a chest alone is its homogeneous copy, so the stall test already solved these LPs.</item>
/// <item>On a sheet that is not homogeneous, each state with a single requesting chest is also checked in the real model. If the bound is
/// above θ and none of these states is unbalanced, the result is not proven.</item>
/// <item>Every slowdown witness is minimised: its full chests are moved back to requesting while the state is still unbalanced.</item>
/// </list>
/// </remarks>
internal static class BalanceProver {
    /// <param name="model">The model to analyse.</param>
    /// <param name="recheck">States to check first, in order: the scenario that the sheet shows and the scenarios that the player viewed before.
    /// Without a stall, the first one that is still unbalanced is returned without minimisation, so the player keeps working on scenarios they
    /// know.</param>
    /// <param name="token">Cancels the analysis by throwing <see cref="OperationCanceledException"/>.</param>
    public static StageAResult Run(RangeModel model, IReadOnlyList<bool[]>? recheck, CancellationToken token) {
        int n = model.chests.Length;
        using Phase1Lp real = new(model, RangeCopy.Real);
        double[] singleResiduals = new double[n];

        if (FindStall(model, real, singleResiduals, token, out bool noStallProven) is StageAResult stall) {
            return stall;
        }

        foreach (bool[] state in recheck ?? []) {
            token.ThrowIfCancellationRequested();

            if (state.Length == n) {
                StateSolution check = real.Evaluate(model.ChestAmounts(state));

                if (check.status == StateClass.Unbalanced) {
                    return new StageAResult(StageAStatus.Slowdown, state, check, double.PositiveInfinity, noStallProven: noStallProven);
                }
            }
        }

        token.ThrowIfCancellationRequested();
        bool[] allRequesting = new bool[n];
        Array.Fill(allRequesting, true);
        StateSolution nominal = real.Evaluate(model.ChestAmounts(allRequesting));

        if (nominal.status == StateClass.Unbalanced) {
            return new StageAResult(StageAStatus.Slowdown, allRequesting, nominal, double.PositiveInfinity, noStallProven: noStallProven);
        }

        bool[] allFull = new bool[n];
        StateSolution baseState = real.Evaluate(model.ChestAmounts(allFull));

        if (baseState.status == StateClass.Unbalanced) {
            return Minimise(model, real, allFull, baseState, noStallProven, token);
        }

        double bound = baseState.status == StateClass.Balanced ? baseState.residual : double.PositiveInfinity;

        if (model.isHomogeneous) {
            // The homogeneous copy is the model, and FindStall solved each chest alone; none of them stalls, and below the threshold they are
            // balanced.
            foreach (double residual in singleResiduals) {
                bound += residual;
            }
        }
        else {
            using Phase1Lp copy = new(model, RangeCopy.Homogeneous);

            for (int i = 0; i < n; i++) {
                token.ThrowIfCancellationRequested();
                double[] amounts = new double[n];
                amounts[i] = model.chests[i].delta;
                StateSolution single = copy.Evaluate(amounts);
                bound += single.status == StateClass.Unknown ? double.PositiveInfinity : single.residual;
                bool[] onlyThis = new bool[n];
                onlyThis[i] = true;
                StateSolution state = real.Evaluate(model.ChestAmounts(onlyThis));

                if (state.status == StateClass.Unbalanced) {
                    return Minimise(model, real, onlyThis, state, noStallProven, token);
                }
            }
        }

        return new StageAResult(bound <= model.threshold ? StageAStatus.Proven : StageAStatus.NotProven, null, null, bound,
            noStallProven: noStallProven);
    }

    /// <summary>
    /// Finds the goals that can stall, and returns the stall with the fewest full chests after <see cref="MinimiseStall"/>, or
    /// <see langword="null"/> if no goal can stall.
    /// </summary>
    /// <param name="singleResiduals">Receives the residual of the cone of each chest alone (infinite if unknown); on a homogeneous sheet, the
    /// residual of the homogeneous copy. It stays 0 for a chest that is not a goal: the zero plan balances it.</param>
    /// <param name="noStallProven">Set to <see langword="true"/> if no goal can stall, and this is proven.</param>
    private static StageAResult? FindStall(RangeModel model, Phase1Lp real, double[] singleResiduals, CancellationToken token,
        out bool noStallProven) {

        int n = model.chests.Length;
        using Phase1Lp cone = new(model, RangeCopy.Cone);
        List<(int goal, bool[] state)> stalls = [];
        noStallProven = true;

        foreach (int goal in model.goalRows) {
            token.ThrowIfCancellationRequested();
            int chest = model.chestOfRow[goal];
            bool[] state = new bool[n];

            if (chest >= 0) {
                state[chest] = true;
            }

            StateSolution solution = cone.Evaluate(model.ChestAmounts(state), goal);

            if (chest >= 0) {
                singleResiduals[chest] = solution.status == StateClass.Unknown ? double.PositiveInfinity : solution.residual;
            }

            if (solution.status == StateClass.Unbalanced) {
                stalls.Add((goal, state));
            }

            noStallProven &= solution.status != StateClass.Unknown;
        }

        (int goal, bool[] state, int full)? best = null;

        foreach (var (goal, state) in stalls) {
            if (best?.full <= 1) {
                // Only a stall in the base scenario (all chests requesting) is simpler.
                bool[] allRequesting = new bool[n];
                Array.Fill(allRequesting, true);

                if (cone.Evaluate(model.ChestAmounts(allRequesting), goal).status == StateClass.Unbalanced) {
                    best = (goal, allRequesting, 0);
                    break;
                }

                continue;
            }

            bool[] minimal = MinimiseStall(model, cone, goal, state, token);
            int full = Array.FindAll(minimal, requesting => !requesting).Length;

            if (best == null || full < best.Value.full) {
                best = (goal, minimal, full);
            }
        }

        if (best is not (int stalledGoal, bool[] witness, _)) {
            return null;
        }

        noStallProven = false;
        token.ThrowIfCancellationRequested();

        return new StageAResult(StageAStatus.Stall, witness, real.Evaluate(model.ChestAmounts(witness)), double.PositiveInfinity, stalledGoal);
    }

    /// <summary>
    /// Moves the full chests of a state in which <paramref name="goal"/> stalls back to requesting, one by one, keeping each change while the
    /// goal still stalls. Opening a chest only widens the cone, so one pass gives a state in which no single full chest can be moved back. A full
    /// chest with a minimum above 0 is open in the cone either way, so it is moved without an LP.
    /// </summary>
    internal static bool[] MinimiseStall(RangeModel model, Phase1Lp cone, int goal, bool[] stalled, CancellationToken token) {
        bool[] state = (bool[])stalled.Clone();

        for (int i = 0; i < state.Length; i++) {
            if (state[i]) {
                continue;
            }

            state[i] = true;

            if (model.chests[i].min == 0) {
                token.ThrowIfCancellationRequested();
                state[i] = cone.Evaluate(model.ChestAmounts(state), goal).status == StateClass.Unbalanced;
            }
        }

        return state;
    }

    /// <summary>
    /// Moves the full chests of an unbalanced state back to requesting (Max, the nominal state) one by one, in the order of the chests, keeping each
    /// change while the state is still unbalanced. The passes repeat until nothing changes, because the imbalance is not monotonic in the full chests:
    /// a chest that had to stay full can become movable after a later change. Then no single full chest of the result can be moved back.
    /// </summary>
    internal static StageAResult Minimise(RangeModel model, Phase1Lp real, bool[] witness, StateSolution solution, bool noStallProven,
        CancellationToken token) {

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

                if (candidate.status == StateClass.Unbalanced) {
                    solution = candidate;
                    changed = true;
                }
                else {
                    state[i] = false;
                }
            }
        }

        return new StageAResult(StageAStatus.Slowdown, state, solution, double.PositiveInfinity, noStallProven: noStallProven);
    }
}
