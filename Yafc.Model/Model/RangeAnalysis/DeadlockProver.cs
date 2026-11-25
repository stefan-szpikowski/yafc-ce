using System;
using System.Collections.Generic;
using System.Threading;

namespace Yafc.Model;

/// <summary>
/// The outcome of Stage A.
/// </summary>
internal enum StageAStatus {
    /// <summary>A state deadlocks; see <see cref="StageAResult.witness"/>.</summary>
    Deadlock,
    /// <summary>No state deadlocks, and this is proven.</summary>
    Proven,
    /// <summary>No deadlock was found, but the single chests do not prove that there is none; <see cref="StageAResult.bound"/> limits the
    /// imbalance of every state.</summary>
    NotProven,
}

/// <summary>
/// The result of <see cref="DeadlockProver.Run"/>.
/// </summary>
/// <param name="status">The outcome.</param>
/// <param name="witness">For a deadlock: the deadlocked state.</param>
/// <param name="witnessSolution">For a deadlock: the phase-1 solution of the witness state, which names the unbalanced links.</param>
/// <param name="bound">A proven upper bound of the imbalance of every state, per second (infinite if unknown).</param>
internal sealed record StageAResult(StageAStatus status, ChestState? witness, StateSolution? witnessSolution, double bound);

/// <summary>
/// Stage A of the range analysis: finds a combination of full and requesting chests that the sheet cannot balance (a deadlock), or proves
/// that there is none.
/// See "Deadlock search (Stage A)" in Docs/OutputChestModeRFC.md.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>The single chests: the phase-1 LPs of the state "all chests full" (r₀, ρ₀) and of each chest alone at its maximum in the homogeneous
/// copy (rᵢ, ρᵢ). With αᵢ the full-load share of chest i, the state with the chests S at their full-load amounts has the explicit solution
/// r₀ + Σ_{i∈S} αᵢ rᵢ, and the state with chest k alone at its maximum r₀ + r_k, so ρ₀ + max(Σᵢ αᵢ ρᵢ, maxᵢ ρᵢ) ≤ θ proves that no state
/// deadlocks. The states with one chest at its maximum are checked exactly here.</item>
/// <item>On a sheet that is not homogeneous, each state with a single chest at its maximum is also checked in the real model; it also
/// covers the state in which only that chest requests, at its full-load amount. If the bound is above θ and none of these states deadlocks,
/// the result is not proven.</item>
/// <item>Every witness is minimised towards the base scenario: the chest at its maximum is moved back to its full-load amount, and the full
/// chests back to requesting, while the state still deadlocks.</item>
/// </list>
/// </remarks>
internal static class DeadlockProver {
    /// <param name="model">The model to analyse.</param>
    /// <param name="recheck">States to check first, in order: the scenario that the sheet shows and the scenarios that the player viewed before.
    /// The first one that still deadlocks is returned without minimisation, so the player keeps working on scenarios they know.</param>
    /// <param name="token">Cancels the analysis by throwing <see cref="OperationCanceledException"/>.</param>
    public static StageAResult Run(RangeModel model, IReadOnlyList<ChestState>? recheck, CancellationToken token) {
        int n = model.chests.Length;
        using Phase1Lp real = new(model, homogeneousCopy: false);

        foreach (ChestState state in recheck ?? []) {
            token.ThrowIfCancellationRequested();

            if (state.count == n) {
                StateSolution check = real.Evaluate(model.ChestAmounts(state), model.ChestLimits(state));

                if (check.status == StateClass.Deadlock) {
                    return new StageAResult(StageAStatus.Deadlock, state, check, double.PositiveInfinity);
                }
            }
        }

        token.ThrowIfCancellationRequested();
        ChestState allRequesting = ChestState.AllRequesting(n);
        StateSolution nominal = real.Evaluate(model.ChestAmounts(allRequesting), model.ChestLimits(allRequesting));

        if (nominal.status == StateClass.Deadlock) {
            return new StageAResult(StageAStatus.Deadlock, allRequesting, nominal, double.PositiveInfinity);
        }

        ChestState allFull = ChestState.AllFull(n);
        StateSolution baseState = real.Evaluate(model.ChestAmounts(allFull), model.ChestLimits(allFull));

        if (baseState.status == StateClass.Deadlock) {
            return Minimise(model, real, allFull, baseState, token);
        }

        double bound = baseState.status == StateClass.Balanced ? baseState.residual : double.PositiveInfinity;
        double requestingBound = 0, largestAlone = 0;

        using (Phase1Lp copy = new(model, homogeneousCopy: true)) {
            for (int i = 0; i < n; i++) {
                token.ThrowIfCancellationRequested();
                RangeChest chest = model.chests[i];
                double[] amounts = new double[n];
                amounts[i] = chest.delta;
                StateSolution single = copy.Evaluate(amounts);

                if (single.status == StateClass.Unknown) {
                    bound = double.PositiveInfinity;
                }
                else {
                    requestingBound += chest.fullLoadShare * single.residual;
                    largestAlone = Math.Max(largestAlone, single.residual);
                }

                ChestState atMax = model.Normalise(allFull.WithAtMax(i));

                if (model.isHomogeneous) {
                    // In a homogeneous model the copy is the model, and this is the state in which only chest i requests, at its maximum.
                    if (single.status == StateClass.Deadlock) {
                        return Minimise(model, real, atMax, single, token);
                    }
                }
                else {
                    // Only this chest requesting, at its full-load amount, deadlocks only if this state or "all chests full" does:
                    // on an exact row the requesting chest takes anything from its full-load amount up to its maximum, on an "at least" row its
                    // bound is lower than at its maximum, and on an "at most" row higher than when it is full. Minimise moves the chest back to
                    // its full-load amount if the state still deadlocks there.
                    StateSolution state = real.Evaluate(model.ChestAmounts(atMax), model.ChestLimits(atMax));

                    if (state.status == StateClass.Deadlock) {
                        return Minimise(model, real, atMax, state, token);
                    }
                }
            }
        }

        // A chest alone at its full-load amount is covered by the first term, so the maximum may include the chests without an excess too.
        bound += Math.Max(requestingBound, largestAlone);

        return new StageAResult(bound <= model.threshold ? StageAStatus.Proven : StageAStatus.NotProven, null, null, bound);
    }

    /// <summary>
    /// Moves a deadlocked state towards the base scenario (all chests at their full-load amounts), keeping each change while the state still
    /// deadlocks: first the chest at its maximum back to its full-load amount, then the full chests back to requesting one by
    /// one, in the order of the chests. A chest that starts to request also moves the chest at its maximum back to its full-load amount, because
    /// a chest is only at its maximum while all others are full. The passes repeat until nothing changes, because the imbalance is not monotonic
    /// in the full chests: a later change can allow an earlier one. Then no single chest of the result can be moved back.
    /// </summary>
    internal static StageAResult Minimise(RangeModel model, Phase1Lp real, ChestState witness, StateSolution solution, CancellationToken token) {
        ChestState state = witness;
        bool changed = true;

        bool TryMove(ChestState moved) {
            token.ThrowIfCancellationRequested();
            StateSolution candidate = real.Evaluate(model.ChestAmounts(moved), model.ChestLimits(moved));

            if (candidate.status != StateClass.Deadlock) {
                return false;
            }

            state = moved;
            solution = candidate;

            return true;
        }

        while (changed) {
            changed = state.atMax >= 0 && TryMove(state.WithAtMax(-1));

            for (int i = 0; i < state.count; i++) {
                if (!state.IsRequesting(i)) {
                    changed |= TryMove(state.With(i, true));
                }
            }
        }

        return new StageAResult(StageAStatus.Deadlock, state, solution, double.PositiveInfinity);
    }
}
