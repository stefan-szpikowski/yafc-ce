using System;
using System.Collections.Generic;
using System.Linq;

namespace Yafc.Model;

/// <summary>How a deadlocked scenario relates to the last change of the sheet.</summary>
public enum DeadlockCauseKind {
    /// <summary>Unknown: no earlier analysis without a deadlock, or no single link that carries the effect of the change.</summary>
    Unknown,
    /// <summary>
    /// The scenario was balanced before the last changes; <see cref="ChestScenario.explanationRoot"/> is the link where their effect appears.
    /// </summary>
    LastChange,
    /// <summary>The scenario already deadlocked before the last changes (the earlier analysis did not find it).</summary>
    OlderThanLastChange,
}

/// <summary>
/// Finds the link through which the changes since the last analysis without a deadlock (the reference) made a scenario deadlock.
/// </summary>
/// <remarks>
/// If the scenario was balanced in the reference, its plan there, put into the changed sheet, leaves only the links that the changes touched
/// unbalanced: new links, links with other amounts or kinds, and the goods of recipes that changed or were removed. So the scenario can always
/// be described by imbalances on these links. If one of them can carry the imbalance alone, it is the root of the explanation, and the scenario
/// shows its imbalance there: the plan of the old sheet, and what of it no longer fits.
/// </remarks>
internal static class DeadlockCause {
    /// <summary>A link counts as touched if the old plan leaves at least this share of the threshold unbalanced on it.</summary>
    private const double TouchedImbalance = 1e-3;
    /// <summary>At most this many touched links are tried as the root, the most unbalanced first.</summary>
    private const int MaxCandidates = 10;

    /// <summary>
    /// Returns how the deadlock of <paramref name="state"/> in <paramref name="model"/> relates to the changes since
    /// <paramref name="reference"/>, and the explanation from the link that carries their effect, if there is one.
    /// </summary>
    public static (DeadlockCauseKind kind, DeadlockExplanation? explanation) Find(RangeModel reference, RangeModel model, ChestState state) {
        ChestState referenceState = MapState(reference, model, state);
        using Phase1Lp phase1 = new(reference, homogeneousCopy: false);
        StateSolution old = phase1.Evaluate(reference.ChestAmounts(referenceState), reference.ChestLimits(referenceState));

        if (old.status == StateClass.Deadlock) {
            return (DeadlockCauseKind.OlderThanLastChange, null);
        }

        if (old.status != StateClass.Balanced || old.recipesPerSecond == null) {
            return (DeadlockCauseKind.Unknown, null);
        }

        double[] plan = MapPlan(reference, model, old.recipesPerSecond);
        List<RangeRowImbalance> touched = [];
        _ = model.Imbalance(plan, model.ChestAmounts(state), model.ChestLimits(state), false, touched);

        foreach (var imbalance in touched.Where(i => Math.Abs(i.amount) >= model.threshold * TouchedImbalance)
            .OrderByDescending(i => Math.Abs(i.amount)).Take(MaxCandidates)) {

            if (DeadlockExplanation.Create(model, state, imbalance.row) is DeadlockExplanation explanation && explanation.rootImbalance != 0) {
                return (DeadlockCauseKind.LastChange, explanation);
            }
        }

        return (DeadlockCauseKind.Unknown, null);
    }

    /// <summary>
    /// Returns the state of <paramref name="reference"/> with the same chests full and requesting as <paramref name="state"/> of
    /// <paramref name="model"/>. A chest that the model no longer has requests, or is full in a state with a chest at its maximum.
    /// </summary>
    private static ChestState MapState(RangeModel reference, RangeModel model, ChestState state) {
        bool[] requesting = new bool[reference.chests.Length];
        int atMax = -1;

        for (int i = 0; i < requesting.Length; i++) {
            object key = ChestKey(reference, i);
            int chest = -1;

            for (int j = 0; j < model.chests.Length && chest < 0; j++) {
                if (Equals(ChestKey(model, j), key)) {
                    chest = j;
                }
            }

            requesting[i] = chest >= 0 ? state.IsRequesting(chest) : state.atMax < 0;

            if (chest >= 0 && chest == state.atMax) {
                atMax = i;
            }
        }

        return reference.Normalise(atMax >= 0 && requesting.Count(r => r) == 1 ? new ChestState(requesting, atMax) : new ChestState(requesting));
    }

    private static object ChestKey(RangeModel model, int chest) => (object?)model.chests[chest].link ?? model.rowNames[model.chests[chest].row];

    /// <summary>
    /// Returns the plan of <paramref name="reference"/> for the columns of <paramref name="model"/>: the same recipe rows run at the same rates
    /// (within their new limits), new recipes do not run.
    /// </summary>
    private static double[] MapPlan(RangeModel reference, RangeModel model, double[] referencePlan) {
        Dictionary<object, int> referenceColumns = [];

        for (int column = 0; column < reference.columnCount; column++) {
            _ = referenceColumns.TryAdd(ColumnKey(reference, column), column);
        }

        double[] plan = new double[model.columnCount];

        for (int column = 0; column < plan.Length; column++) {
            if (referenceColumns.TryGetValue(ColumnKey(model, column), out int old)) {
                plan[column] = Math.Min(referencePlan[old], model.ColumnUpperBound(column, false));
            }
        }

        return plan;
    }

    private static object ColumnKey(RangeModel model, int column) => (object?)model.columnRows?[column]?.RecipeRow ?? model.columnNames[column];
}
