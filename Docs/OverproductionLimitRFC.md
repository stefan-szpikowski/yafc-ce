# [Feature Design] Overproduction limit: a desired product that may take an unavoidable surplus

**Status:** a working implementation exists in a fork as PR 5, on top of PR 4 of the *Full-load speed* proposal (#⟨issue of the full-load speed⟩), which is on top of the three PRs of the *Output chest mode* proposal (#792); not yet submitted, and open to discussion. Without a limit set, nothing changes.

**Prerequisite:** the overproduction limit works with the output chest mode off too, but it extends the rule of the *Full-load speed* proposal (§6 there: a requesting chest takes a surplus that the factory cannot avoid), and it is built on its code. In the output chest mode, the terms of both proposals (chest, full, requesting, scenario, full-load amount, at Max, deadlock) are used here without repeating them.

## 1. Summary

A desired product gets an optional **overproduction limit** L, at least its amount. The factory must still make the amount, as before, but **when it cannot avoid making more** of this product, for example because by-products are turned into it, it may make up to L. It never has to: YAFC uses the extra only when the exact amount has no solution.

In the output chest mode, the chest takes such a surplus while it is not full, up to L. A full chest takes no more, as before.

## 2. The problem

Sometimes processing a by-product yields more of a desired product. Then the factory makes more than the desired amount, depending on how much by-product there is. With an exact link, YAFC reports that the sheet cannot be balanced; with *Allow overproduction*, any amount is accepted, also amounts that the output cannot take (a belt, inserters, a train station). The player has no way to say "this output takes at most L".

The output chest mode makes this more visible: a requesting chest below 100% already takes a surplus up to its Max, but at 100%, or above Max, the same by-product is reported as a deadlock, although the chest would take it.

## 3. What the player sets and sees

* The menu of a desired product has **Set overproduction limit**. It sets the limit to the amount (no surplus yet) and puts the cursor in its field.
* The limit is shown under the amount of the desired product as **"≤L"**, in a small grey field that edits it. An empty field removes the limit, and so does **Clear overproduction limit** in the menu.
* With **Allow overproduction**, the link has no upper limit, so the limit has no effect. It is kept (it works again when the box is unchecked), and "≤L" is faint text whose tooltip says why.
* The tooltip of a desired product tells how much it actually gets when it takes a surplus; in the output chest mode, the chest's tooltip already says it.

Example: a sheet makes 1 plate per second of a product, and a by-product of another line can be turned into up to 0.5 more per second. With the limit 1.5/s, the sheet is balanced whether the by-product is there or not; without it, the player needs a void recipe or *Allow overproduction*, which hides a surplus that the output cannot take.

## 4. The rules

The surplus is allowed **only when it is needed**: the sheet (and, in the output chest mode, each scenario) is first solved with the exact amounts, and only if that has no solution, with the limits. This is the rule of the *Full-load speed* proposal (§6 there), and for the same reason: otherwise YAFC's cheapest plan would put a surplus into the output only because it is a little cheaper by its costs.

| Desired product | Takes |
|---|---|
| output chest mode off, or in a nested table | from its amount up to L |
| chest, full | exactly Min |
| chest, requesting | from its full-load amount up to L (also at 100%) |
| chest, alone at its Max | from Max up to L |
| fixed target (Min = Max) | from its amount up to L, in every scenario (it is never full) |

Without a limit, a requesting chest below its Max still takes a surplus up to its Max, as in the *Full-load speed* proposal. The limit only applies to exact links; desired ingredients have none.

In the output chest mode the limit can only remove deadlocks: a scenario whose surplus fits into L is not a deadlock any more, and it is sized with the surplus. More than L, or a surplus into a full chest, is still a deadlock.

## 5. How it works

**Normal solve.** A row with a limit gets the upper bound L in the second solve that YAFC already makes when the exact amounts have no solution (the one that lets a requesting chest take a surplus up to its Max).

**Analysis.** A chest with a limit takes up to L instead of Max while it is not full. The other rows with a limit (fixed targets and desired products of nested tables) are not chests, but their bounds also change between "exact" and "with the limits", so every LP of a scenario sets them together with the chest rows. The proof of the single-chest bound keeps the exact amounts, which is still an upper bound (the limits can only lower the imbalance). A sheet with a limit is not treated as homogeneous, so each chest alone at its Max is checked with its limits.

The limit adds no scenarios: the analysis visits the same scenarios, and only the scenarios that are not balanced with the exact amounts are solved once more with the limits.

## 6. Alternatives considered

* **A void recipe with a fixed building count** (in the output chest mode, a fixed building count is a limit): needs a mod that defines a void recipe, and models an outlet that never fills, unlike a chest.
* **A limit on "Allow overproduction"** (overproduction up to X, with any chest state): a full chest would still take the surplus, which does not happen in the game; if the surplus really goes elsewhere, that is a separate outlet, better modelled as one.
* **An upper limit on the chest only, in the output chest mode:** the same rule, but without the mode the player could not use it. The limit on the desired product covers both.
* **A desired product with amount 0 and a limit** (an outlet only for a by-product): amount 0 means "not a desired product" in YAFC (it is what *Remove desired product* sets), so it would need a new representation. Left out for now.

## 7. Implementation and complexity

PR 5 adds about 310 lines of production code (including documentation comments; about 240 net) and 210 lines of tests. No new files: one saved property on `ProductionLink`, the second bound in `ProductionTable` and `SolverModel`, the rows with a limit in `RangeModel`, the LPs of the analysis (`Phase1Lp`, `StateEvaluator`, `FullLoadShare`), and the UI in `ProductionTableView`.

## 8. Questions for maintainers

1. Is the limit useful without the output chest mode, so that it could be offered separately? It needs the second solve of PR 4, which would have to come with it.
2. Is "≤L" under the amount clear enough, or should the limit be shown only in the menu?
3. Should a desired product with amount 0 and a limit (an outlet only for a by-product) be possible?

## 9. Details

### 9.1 User interface
* **Menu:** *Set overproduction limit* (tooltip: the limit is used only when the factory cannot avoid making more, and never has to be reached) when there is no limit, otherwise *Clear overproduction limit*. Only for desired products (amount above 0), in any table.
* **Field:** "≤L" with the limit in the unit of the product; typing a number with or without "≤" or "<" sets it, an empty field removes it. A limit below the amount is kept as typed and shown as the amount (it allows no surplus). The tooltip repeats the menu's explanation and, for a chest, that a full chest takes no more.
* **Tooltips of the amounts:** a desired product that is not a chest says how much it gets when that is more than its amount; a chest says it in its own notes, as in the *Full-load speed* proposal. The tooltip of `^max` is unchanged.

### 9.2 Analysis
* The upper bound of a chest while it is not full is its surplus limit S: L, or Max without a limit (the rule of the *Full-load speed* proposal). A requesting chest takes $[g_i, S_i]$ when $S_i > g_i$, the chest alone at Max $[\text{Max}_i, S_i]$, a full chest $[\text{Min}_i, \text{Min}_i]$.
* The actual full-load speed of the *Full-load speed* proposal lets the chests and the rows with a limit take their surplus up to their limits.
* The design values need no change: their clean plans already let every intermediate link overflow.

### 9.3 Data
* `ProductionLink.overproductionLimit` (`float?`, null = none), saved, with undo. Older versions of YAFC skip it when they load a project, and lose it when they save it.

### 9.4 Tests
Unit tests compare Stage A, Stage B and the design values with brute force on random sheets with limits on chests and on other rows, and cover the surplus of a requesting chest and of a fixed target, the normal solve with the mode off, a full chest in a scenario, *Allow overproduction*, and saving and loading.

Without limits, the analysis of four sample sheets (with and without deadlocks, at 25% and 100%, with Min above 0 on some chests) gives the same results as before, row by row.
