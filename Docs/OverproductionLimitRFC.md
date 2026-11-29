# [Feature Design] Overproduction limit: a desired product that may take a surplus

**Status:** a working implementation exists in a fork as PR 5, on top of PR 4 of the *Full-load speed* proposal (#⟨issue of the full-load speed⟩), which is on top of the three PRs of the *Output chest mode* proposal (#792); not yet submitted, and open to discussion. Without a limit set, nothing changes.

**Prerequisite:** the overproduction limit works with the output chest mode off too, but it extends the rule of the *Full-load speed* proposal (§6 there: a requesting chest takes a surplus that the factory cannot avoid), and it is built on its code. In the output chest mode, the terms of both proposals (chest, full, requesting, scenario, full-load amount, at Max, deadlock) are used here without repeating them.

## 1. Summary

A desired product gets an optional **overproduction limit** L, at least its amount. The factory must still make the amount, as before, but **when it cannot avoid making more** of this product, for example because by-products are turned into it, it may make up to L. It never has to.

In the output chest mode, the chest takes such a surplus while it is not full, up to L. It also takes a surplus up to L **when making it is much cheaper than usual**, for example while other chests are full and their by-products are free: the chest stores it, so the factory makes less later. Setting L is the player's consent to that: the worst cases (`^max`) include it, so the factory may get bigger, and the player sees by how much. A full chest takes no more, as before.

## 2. The problem

Sometimes processing a by-product yields more of a desired product. Then the factory makes more than the desired amount, depending on how much by-product there is. With an exact link, YAFC reports that the sheet cannot be balanced; with *Allow overproduction*, any amount is accepted, also amounts that the output cannot take (a belt, inserters, a train station). The player has no way to say "this output takes at most L".

The output chest mode makes this more visible: a requesting chest below 100% already takes a surplus up to its Max, but at 100%, or above Max, the same by-product is reported as a deadlock, although the chest would take it.

It also shows a second case: while some chests are full, their by-products are often discarded, although another chest could take more of a product made from them. The chest would store it, and the factory would make less of it later, when the by-product is not free. The player may want the factory to do that, and to be built for it.

## 3. What the player sets and sees

* The menu of a desired product has **Set overproduction limit**. It sets the limit to the amount (no surplus yet) and puts the cursor in its field.
* The limit is shown under the amount of the desired product as **"≤L"**, in a small grey field that edits it. An empty field removes the limit, and so does **Clear overproduction limit** in the menu.
* With **Allow overproduction**, the link has no upper limit, so the limit has no effect. It is kept (it works again when the box is unchecked), and "≤L" is faint text whose tooltip says why.
* A surplus above the amount, up to L, is shown like an overproduction: the desired product and the products of the recipes that make it are magenta, and the summary lists the surplus among the extra products (in the output chest mode, with its worst case `^max`). For a chest, that is only the surplus above its Max: what a requesting chest takes between its full-load amount and Max is within its range, so it is not an extra product (as without a limit). The tooltip of a desired product tells how much it actually gets; in the output chest mode, the chest's tooltip already says it.

Example: a sheet makes 1 plate per second of a product, and a by-product of another line can be turned into up to 0.5 more per second. With the limit 1.5/s, the sheet is balanced whether the by-product is there or not; without it, the player needs a void recipe or *Allow overproduction*, which hides a surplus that the output cannot take.

## 4. The rules

**An unavoidable surplus.** The sheet (and, in the output chest mode, each scenario) is first solved with the exact amounts, and only if that has no solution, with the limits. This is the rule of the *Full-load speed* proposal (§6 there), and for the same reason: otherwise YAFC's cheapest plan would put a surplus into the output only because it is a little cheaper by its costs.

**A voluntary surplus** (output chest mode only). A unit in a requesting chest above its amount is a unit that the factory does not have to make later: the chest fills sooner, and stays full longer instead of requesting. So it is worth what a unit of this product usually costs in this sheet (§9.2), less a discount δ = 20%. In a scenario with a full chest or a chest at its Max, a requesting chest with a limit takes a surplus up to L whenever making it costs less than that value. The cheapest plan then minimises the cost of the recipes less the value of the surplus. The discount keeps the factory from being built for a small saving, and from taking a surplus at a tie. By default nothing changes:

* The base scenario (all chests at their full-load amounts) has no voluntary surplus, so the nominal values do not change.
* A by-product that is discarded also in the base scenario does not make the product cheaper than usual, so L does not use it: to use it up all the time, the player raises the amount instead.
* A product that usually lowers the cost of the sheet (its recipe consumes a by-product that would need an expensive disposal) has no positive value, so it takes only an unavoidable surplus.

| Desired product | Takes |
|---|---|
| output chest mode off, or in a nested table | from its amount up to L |
| chest, full | exactly Min |
| chest, requesting | from its full-load amount up to L (also at 100%) |
| chest, alone at its Max | from Max up to L |
| fixed target (Min = Max) | from its amount up to L, in every scenario (it is never full) |

A requesting chest with a value takes the voluntary surplus from its full-load amount: the range up to Max is wanted even more than the range above it. Without a limit, a requesting chest below its Max still takes only an unavoidable surplus up to its Max, as in the *Full-load speed* proposal: the player did not agree to build for more. The limit only applies to exact links; desired ingredients have none. Fixed targets and desired products of nested tables are never full, so they take only an unavoidable surplus.

In the output chest mode the limit can remove deadlocks: a scenario whose surplus fits into L is not a deadlock any more, and it is sized with the surplus. More than L, or a surplus into a full chest, is still a deadlock. The voluntary surplus does not change which scenarios deadlock; it only changes the plans, and so the worst cases.

## 5. How it works

**Normal solve.** A row with a limit gets the upper bound L in the second solve that YAFC already makes when the exact amounts have no solution (the one that lets a requesting chest take a surplus up to its Max). In a scenario of the output chest mode, the chests with a value take up to L from the first solve on, with the objective less the value of the surplus, exactly as the analysis solves that scenario, with the same values.

**Analysis.** A chest with a limit takes up to L instead of Max while it is not full. The other rows with a limit (fixed targets and desired products of nested tables) are not chests, but their bounds also change between "exact" and "with the limits", so every LP of a scenario sets them together with the chest rows. The proof of the single-chest bound keeps the exact amounts, which is still an upper bound (the limits can only lower the imbalance). A sheet with a limit is not treated as homogeneous, so each chest alone at its Max is checked with its limits.

**Values.** The analysis computes the value of each chest with a limit once per change of the sheet: one LP of the base scenario, and one with that chest full.

The limit adds no scenarios: the analysis visits the same scenarios, and only the scenarios that are not balanced are solved once more with the limits. On a large Pyanodon sheet (about 320 recipes, 46 chests), a limit on one chest left the time unchanged (15 s); a limit on every chest (L = 3 × Max) took 40 s instead of 15 s, and raised the sum of the worst cases by 4%.

## 6. Alternatives considered

* **A void recipe with a fixed building count** (in the output chest mode, a fixed building count is a limit): needs a mod that defines a void recipe, and models an outlet that never fills, unlike a chest.
* **A limit on "Allow overproduction"** (overproduction up to X, with any chest state): a full chest would still take the surplus, which does not happen in the game; if the surplus really goes elsewhere, that is a separate outlet, better modelled as one.
* **An upper limit on the chest only, in the output chest mode:** the same rule, but without the mode the player could not use it. The limit on the desired product covers both.
* **A desired product with amount 0 and a limit** (an outlet only for a by-product): amount 0 means "not a desired product" in YAFC (it is what *Remove desired product* sets), so it would need a new representation. Left out for now.
* **Only the unavoidable surplus** (the first version of this proposal): YAFC uses the extra only when the exact amounts have no solution. A by-product that may be discarded (*Allow overproduction*) then never goes into the chest, because discarding it is free and the surplus costs something. Also, an exact plan can be several times more expensive than a plan with a surplus.
* **The surplus decided by the recipe costs alone** (a surplus is worth nothing): the same problem, the free discard always wins.
* **Discarding a by-product only as a last resort** (first minimise what is discarded, then the cost): on a large sheet, this rebuilt the factory around the by-product, with 13 times the worst cases, also without any limit. Every "at any cost" rule did that in our tests; a finite trade-off with the cost is needed.
* **The surplus valued at the prices of YAFC's cost analysis:** these prices assume the best recipes of the whole game, so in a real sheet the usual cost of a product was 1.5 to 30 times its price (median about 5). The surplus was then almost never worth making, except from imported ingredients, which the sheet gets for free.
* **The value from the marginal cost** (the cost of one more unit in the base scenario) instead of the average over the full-load amount: almost the same results on our sheets, but a stored unit saves a whole stretch of production, not the last unit, and the marginal cost jumps where the plan changes.
* **The discount as a setting:** the limit already controls how much the factory may grow; a second control seemed unnecessary. A smaller discount makes the factory bigger: with L = 3 × Max on every chest, 5% gave +19% to the sum of the worst cases, 10% +7%, 20% +4%, and 0% changed the nominal values (a tie in the base scenario, now excluded).

## 7. Implementation and complexity

PR 5 adds about 530 lines of production code (including documentation comments; about 435 net) and 300 lines of tests. No new files: one saved property on `ProductionLink`, the second bound and the voluntary surplus of a scenario in `ProductionTable` and `SolverModel`, the rows with a limit and the values of the surplus in `RangeModel`, the LPs of the analysis (`Phase1Lp`, `StateEvaluator`, `FullLoadShare`) and the search (`SizingSearch`), and the UI in `ProductionTableView`.

## 8. Questions for maintainers

1. Is the limit useful without the output chest mode, so that it could be offered separately? It needs the second solve of PR 4, which would have to come with it, and it then takes only an unavoidable surplus.
4. Is a fixed discount of 20% acceptable, or should it be a setting?
2. Is "≤L" under the amount clear enough, or should the limit be shown only in the menu?
3. Should a desired product with amount 0 and a limit (an outlet only for a by-product) be possible?

## 9. Details

### 9.1 User interface
* **Menu:** *Set overproduction limit* when there is no limit, otherwise *Clear overproduction limit*. Only for desired products (amount above 0), in any table. The tooltip says that the factory may make up to the limit when it cannot avoid making more; for a chest that can be full, that it may also take a surplus much cheaper than usual while it is not full, and that this can make the factory bigger.
* **Field:** "≤L" with the limit in the unit of the product; typing a number with or without "≤" or "<" sets it, an empty field removes it. A limit below the amount is kept as typed and shown as the amount (it allows no surplus). Its tooltip is the menu's.
* **Flows:** a link with a limit keeps its goods in the flow of its table, like a link that allows overproduction: in the output chest mode always (so the worst case of the surplus is known), otherwise while it takes a surplus. The extra product is the flow less the amount, as for any desired product, but for a chest with a limit less its Max in every scenario, not the amount of the scenario; the analysis computes its worst case the same way. Magenta marks a surplus above that amount in the shown state.
* **Tooltips of the amounts:** a desired product that is not a chest says how much it gets when that is more than its amount; a chest says it in its own notes, as in the *Full-load speed* proposal, and names only the surplus above its Max (up to Max it is within its range). The tooltip of `^max` is unchanged.

### 9.2 Analysis
* The upper bound of a chest while it is not full is its surplus limit S: L, or Max without a limit (the rule of the *Full-load speed* proposal). A requesting chest takes $[g_i, S_i]$ when $S_i > g_i$, the chest alone at Max $[\text{Max}_i, S_i]$, a full chest $[\text{Min}_i, \text{Min}_i]$.
* The actual full-load speed of the *Full-load speed* proposal lets the chests and the rows with a limit take their surplus up to their limits.
* **Value of a chest** with the limit $L_i > \text{Max}_i$ on an exact row: with $C(\cdot)$ the cost of the cheapest exact plan of the base scenario with chest i at the given amount and $r_i$ its usual amount ($g_i$, or $\text{Max}_i$ if $g_i = \text{Min}_i$), $v_i = (1 - \delta)\,\frac{C(r_i) - C(\text{Min}_i)}{r_i - \text{Min}_i}$, $\delta = 0.2$; no value if it is not positive or if a plan is not balanced. In the base scenario, by convexity of $C$, one more unit costs at least the average, so $v_i$ is below it and the voluntary surplus never pays there; it is excluded anyway, to be safe from ties.
* **Valued states:** every state except the base scenario. A requesting chest with a value takes $[g_i, L_i]$ ($[\text{Max}_i, L_i]$ at Max) in the first solve, other chests and rows their exact amounts; the objective is $\sum_c (\text{cost}_c - \sum_i v_i a_{ic})\, r_c$, where $a_{ic}$ is what column c puts into chest i. Where a chest takes an exact amount this only adds a constant. If that is not balanced, the next steps use the surplus limits of the first item, with the same objective.
* The design values use the same objective and bounds in their clean plans, so the surplus of a chest alone at its Max is part of its design value. A surplus taken in scenarios with several requesting chests is not, so it can make a worst case orange.

### 9.3 Data
* `ProductionLink.overproductionLimit` (`float?`, null = none), saved, with undo. Older versions of YAFC skip it when they load a project, and lose it when they save it.

### 9.4 Tests
Unit tests compare Stage A, Stage B and the design values with brute force on random sheets with limits on chests and on other rows, and cover the surplus of a requesting chest and of a fixed target, the normal solve with the mode off, a full chest in a scenario, *Allow overproduction*, and saving and loading. For the voluntary surplus, they cover the value, a surplus taken from a by-product that is free while another chest is full, a saving below the discount, the base scenario and a full chest (no surplus), and a product that usually lowers the cost (no value).

Without limits, the analysis of four sample sheets (with and without deadlocks, at 25% and 100%, with Min above 0 on some chests) gives the same results as before, row by row.
