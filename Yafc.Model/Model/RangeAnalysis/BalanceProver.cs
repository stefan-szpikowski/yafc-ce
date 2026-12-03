using System;
using System.Collections.Generic;
using System.Threading;

namespace Yafc.Model;

/// <summary>
/// The outcome of Stage A.
/// </summary>
internal enum StageAStatus {
    /// <summary>A state is unbalanced; see <see cref="StageAResult.witness"/>.</summary>
    Unbalanced,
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
internal sealed record StageAResult(StageAStatus status, bool[]? witness, StateSolution? witnessSolution, double bound);

/// <summary>
/// Stage A of the range analysis: finds a combination of full and requesting chests that the sheet cannot balance (an unbalanced state), or proves
/// that there is none.
/// See "Search for unbalanced scenarios (Stage A)" in Docs/OutputChestModeRFC.md.
/// </summary>
/// <remarks>
/// <list type="number">
/// <item>The single chests: the phase-1 LPs of the state "all chests full" (r₀, ρ₀) and of each chest alone in the homogeneous copy (rᵢ, ρᵢ).
/// For every state S, r₀ + Σ_{i∈S} rᵢ is an explicit solution, so ρ₀ + Σᵢ ρᵢ ≤ θ proves that no state is unbalanced.</item>
/// <item>On a sheet that is not homogeneous, each state with a single requesting chest is also checked in the real model. If the bound is
/// above θ and none of these states is unbalanced, the result is not proven.</item>
/// <item>Every witness is minimised: its full chests are moved back to requesting while the state is still unbalanced.</item>
/// </list>
/// </remarks>
internal static class BalanceProver {
    /// <param name="model">The model to analyse.</param>
    /// <param name="recheck">States to check first, in order: the scenario that the sheet shows and the scenarios that the player viewed before.
    /// The first one that is still unbalanced is returned without minimisation, so the player keeps working on scenarios they know.</param>
    /// <param name="token">Cancels the analysis by throwing <see cref="OperationCanceledException"/>.</param>
    public static StageAResult Run(RangeModel model, IReadOnlyList<bool[]>? recheck, CancellationToken token) {
        int n = model.chests.Length;
        using Phase1Lp real = new(model, homogeneousCopy: false);

        foreach (bool[] state in recheck ?? []) {
            token.ThrowIfCancellationRequested();

            if (state.Length == n) {
                StateSolution check = real.Evaluate(model.ChestAmounts(state));

                if (check.status == StateClass.Unbalanced) {
                    return new StageAResult(StageAStatus.Unbalanced, state, check, double.PositiveInfinity);
                }
            }
        }

        token.ThrowIfCancellationRequested();
        bool[] allRequesting = new bool[n];
        Array.Fill(allRequesting, true);
        StateSolution nominal = real.Evaluate(model.ChestAmounts(allRequesting));

        if (nominal.status == StateClass.Unbalanced) {
            return new StageAResult(StageAStatus.Unbalanced, allRequesting, nominal, double.PositiveInfinity);
        }

        bool[] allFull = new bool[n];
        StateSolution baseState = real.Evaluate(model.ChestAmounts(allFull));

        if (baseState.status == StateClass.Unbalanced) {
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

                if (model.isHomogeneous && single.status == StateClass.Unbalanced) {
                    // In a homogeneous model the copy is the model, and this is the state in which only chest i requests.
                    bool[] onlyThis = new bool[n];
                    onlyThis[i] = true;

                    return Minimise(model, real, onlyThis, single, token);
                }

                if (!model.isHomogeneous) {
                    bool[] onlyThis = new bool[n];
                    onlyThis[i] = true;
                    StateSolution state = real.Evaluate(model.ChestAmounts(onlyThis));

                    if (state.status == StateClass.Unbalanced) {
                        return Minimise(model, real, onlyThis, state, token);
                    }
                }
            }
        }

        return new StageAResult(bound <= model.threshold ? StageAStatus.Proven : StageAStatus.NotProven, null, null, bound);
    }

    /// <summary>
    /// Moves the full chests of an unbalanced state back to requesting (Max, the nominal state) one by one, in the order of the chests, keeping each
    /// change while the state is still unbalanced. The passes repeat until nothing changes, because the imbalance is not monotonic in the full chests:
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

                if (candidate.status == StateClass.Unbalanced) {
                    solution = candidate;
                    changed = true;
                }
                else {
                    state[i] = false;
                }
            }
        }

        return new StageAResult(StageAStatus.Unbalanced, state, solution, double.PositiveInfinity);
    }
}
