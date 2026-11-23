using System.Collections.Generic;
using System.Linq;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// A set of columns and rows that shares no row with the rest of the (reduced) problem, and the chests on its rows.
/// </summary>
internal sealed record Group(int[] columns, HashSet<int> rows, int[] chests);

/// <summary>
/// Splits the deadlock problem into independent groups of chests.
/// </summary>
/// <remarks>
/// A row ℓ is <i>decoupling</i> if (1) it is Match or AllowOverProduction and its bound is never negative, (2) it has at least one producer,
/// (3) every producer is not fixed and produces no other constrained row, and (4) every producer consumes only free rows and decoupling rows
/// that were found earlier (least fixed point, so there are no cycles).
/// Removing the decoupling rows does not change Φ of any state: in a solution of the reduced problem, process the decoupling rows from the
/// last found to the first. A shortage on ℓ is removed by running a producer of ℓ more, a surplus by running the producers less (possible
/// because the bound is not negative); both change only ℓ, free rows and the inputs of the producers, which are decoupling rows found earlier
/// and processed later. The other rows keep their violations. Without the decoupling rows, the problem splits into groups that share no rows,
/// so Φ(z) is the sum of the groups' Φ, and the chests on decoupling rows can never take part in a deadlock.
/// </remarks>
internal static class Decomposition {
    /// <summary>
    /// The decoupling rows, in the order they were found.
    /// </summary>
    public static List<int> DecouplingRows(BenchModel model) {
        List<int>[] producers = [.. Enumerable.Range(0, model.rowCount).Select(_ => new List<int>())];
        HashSet<int> chestRows = [.. model.chests.Select(c => c.row)];

        for (int column = 0; column < model.columnCount; column++) {
            foreach (var (row, amount) in model.columnEntries[column]) {
                if (amount > 0 && model.rowKinds[row] != RowKind.Free) {
                    producers[row].Add(column);
                }
            }
        }

        bool Candidate(int row) {
            if (model.rowKinds[row] is not (RowKind.Equal or RowKind.AtLeast) || producers[row].Count == 0) {
                return false;
            }

            if (!chestRows.Contains(row) && model.rowMin[row] < 0) {
                return false;
            }

            return producers[row].All(column => !model.IsFixed(column)
                && model.columnEntries[column].All(e => e.amount < 0 || e.row == row || model.rowKinds[e.row] == RowKind.Free));
        }

        HashSet<int> found = [];
        List<int> order = [];
        bool changed = true;

        while (changed) {
            changed = false;

            for (int row = 0; row < model.rowCount; row++) {
                if (found.Contains(row) || !Candidate(row)) {
                    continue;
                }

                bool inputsDecouple = producers[row].All(column => model.columnEntries[column]
                    .All(e => e.amount > 0 || model.rowKinds[e.row] == RowKind.Free || found.Contains(e.row)));

                if (inputsDecouple) {
                    found.Add(row);
                    order.Add(row);
                    changed = true;
                }
            }
        }

        return order;
    }

    /// <summary>
    /// For each constrained row that is not decoupling, the first condition it fails.
    /// </summary>
    public static Dictionary<int, string> Reasons(BenchModel model, ISet<int> decoupling) {
        Dictionary<int, string> reasons = [];
        HashSet<int> chestRows = [.. model.chests.Select(c => c.row)];

        for (int row = 0; row < model.rowCount; row++) {
            if (model.rowKinds[row] == RowKind.Free || decoupling.Contains(row)) {
                continue;
            }

            int[] producers = [.. Enumerable.Range(0, model.columnCount).Where(c => model.columnEntries[c].Any(e => e.row == row && e.amount > 0))];

            reasons[row] = model.rowKinds[row] is not (RowKind.Equal or RowKind.AtLeast) ? "AllowOverConsumption link"
                : !chestRows.Contains(row) && model.rowMin[row] < 0 ? "negative amount"
                : producers.Length == 0 ? "no producer"
                : producers.Any(model.IsFixed) ? "fixed-building producer"
                : producers.Any(c => model.columnEntries[c].Any(e => e.amount > 0 && e.row != row && model.rowKinds[e.row] != RowKind.Free))
                    ? "a producer has another linked product (by-product)"
                : "an input of a producer is coupled";
        }

        return reasons;
    }

    /// <summary>
    /// The groups of columns connected by the constrained rows that are not in <paramref name="removedRows"/>. Groups without chests are
    /// omitted: their feasibility does not depend on the chest states.
    /// </summary>
    public static List<Group> Groups(BenchModel model, ISet<int> removedRows) {
        int[] parent = [.. Enumerable.Range(0, model.columnCount + model.rowCount)];

        int Find(int x) {
            while (parent[x] != x) {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }

            return x;
        }

        bool Kept(int row) => model.rowKinds[row] != RowKind.Free && !removedRows.Contains(row);

        for (int column = 0; column < model.columnCount; column++) {
            foreach (var (row, _) in model.columnEntries[column]) {
                if (Kept(row)) {
                    parent[Find(column)] = Find(model.columnCount + row);
                }
            }
        }

        Dictionary<int, (List<int> columns, HashSet<int> rows, List<int> chests)> groups = [];

        (List<int> columns, HashSet<int> rows, List<int> chests) Get(int root) {
            if (!groups.TryGetValue(root, out var group)) {
                group = ([], [], []);
                groups[root] = group;
            }

            return group;
        }

        for (int column = 0; column < model.columnCount; column++) {
            Get(Find(column)).columns.Add(column);
        }

        for (int row = 0; row < model.rowCount; row++) {
            if (Kept(row)) {
                Get(Find(model.columnCount + row)).rows.Add(row);
            }
        }

        for (int i = 0; i < model.chests.Length; i++) {
            if (Kept(model.chests[i].row)) {
                Get(Find(model.columnCount + model.chests[i].row)).chests.Add(i);
            }
        }

        return [.. groups.Values.Where(g => g.chests.Count > 0)
            .Select(g => new Group([.. g.columns], g.rows, [.. g.chests]))
            .OrderByDescending(g => g.chests.Length)];
    }
}
