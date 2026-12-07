# [Feature Design] Output chest mode: find unbalanced scenarios and worst-case sizes when output chests fill up

**Status:** a working implementation exists in a fork, as stacked pull requests: PR 1 (a refactor of the solve, no behaviour change; merged as #796), PR 2 and 2b (the mode and the search for unbalanced scenarios), PR 3 (the worst cases) and PR 3b (the narrowing of the worst slowdown). The design, the scope and the split into PRs are open to discussion, and parts can be left out (§8). A follow-up proposal, *Full-load speed* (not yet published), builds on this one.

**Target:** YAFC-CE, projects `Yafc.Model` and `Yafc`. No new dependency: the analysis uses the LP solver GLOP of the Google OR-Tools package that YAFC already uses.

**Mathematics:** explained step by step, for readers without a background in optimisation, in the companion document [*Output chest mode: the mathematics explained*](OutputChestModeMathExplained.md).

## 1. Summary

YAFC plans a factory for one situation: every desired product is made at exactly its requested rate, all the time. Real factories, and malls in particular, do not run like that. Each product goes into an output chest, and when a chest is full, its production line stops while the rest of the factory keeps running. With many by-products, as in overhaul mods like Pyanodons, this matters: a stopped line no longer consumes the by-products of shared processes (tar, slag, ash, ...), or no longer supplies an intermediate product that another line needs. The factory then jams or starves, although its YAFC sheet is perfectly balanced.

This proposal adds an optional, per-sheet **Output chest mode**. When the player switches it on:

* each desired product is an *output chest*, which is either **requesting** (it gets its amount, as today) or **full** (it gets its *minimum*, 0 by default);
* in the background, YAFC checks **every combination of full and requesting chests** (a *scenario*) for an **unbalanced scenario**: a scenario that the sheet cannot balance, because a by-product has nowhere to go or an ingredient has no source, so part of the factory stops or slows down. Such a scenario is reported with a short example that the sheet shows on request; otherwise YAFC usually *proves* that there is none, typically within a second. YAFC tells a **stall**, in which a desired product gets nothing at all, from a **slowdown**, in which every product gets something but not all get their amounts; for a slowdown the sheet gives the share that every product gets at an equal split. Where the quick proof does not decide, YAFC **narrows the worst slowdown**: it proves that no scenario slows down below a share, and raises that share until it meets the worst scenario found, or reaches 100%, which proves that every scenario balances;
* for every building count and every flow, electricity and fuel included, the sheet shows the **worst case found** over the scenarios (`^max`), so the player sees where machines, belts, pipes or power plants need more than in the base scenario.

With the mode off, nothing changes. The analysis uses YAFC's own linear program of the sheet (recipes, modules, beacons, links, costs), so it agrees with the sheet, and it never blocks the UI.

Terms used below:

| Term | Meaning |
|---|---|
| chest | a desired product of the sheet's main table, in output chest mode (desired products of nested tables keep their fixed amounts) |
| full / requesting | the chest gets its minimum (Min) / its amount (Max) |
| scenario | a choice of full and requesting chests; in the **base scenario** all chests request |
| nominal value | a number of the base scenario: the number that YAFC shows today |
| worst case, `^max` | the largest value found over the analysed scenarios |
| sizing | finding how many machines each row needs, and how much of each good flows; here: the worst cases over the scenarios |
| imbalance | the amount per second that the factory cannot balance in a scenario: a surplus that nothing consumes or a shortage that nothing supplies |
| unbalanced scenario | a scenario whose imbalance is above the rounding errors of the solvers (§4.5): part of the factory stops or slows down in it |
| stall | an unbalanced scenario in which a desired product (or another fixed target) gets nothing at all: its line stops |
| slowdown | an unbalanced scenario without a stall: every product gets something, but not all get their amounts |
| share at an equal split | for a slowdown: the largest share of its amount that every desired product can get at the same time |
| witness | the unbalanced scenario that the sheet reports as the example |

## 2. The problem

A small example. Recipe A makes product A and the by-product tar; recipe B consumes the tar and makes product B. The sheet is balanced. Now the chest of B fills up: B stops, the tar has nowhere to go, and A stops too, although its own chest is not full. The other way round, if B needs the tar and the chest of A is full, B starves.

In a real sheet such chains are hidden among hundreds of rows. The numbers in this document come from a Pyanodons mall sheet with 322 recipe rows, 325 links and 49 desired products, called *the sample sheet* below. With YAFC today the player cannot answer:

1. **Can the factory jam or starve?** On the sample sheet it can: some scenarios leave up to about 31 items per hour that nothing can consume. Trying scenarios by hand is hopeless. 49 chests give 2⁴⁹ ≈ 5.6 × 10¹⁴ scenarios, and the dangerous ones are rarely "all on" or "all off".
2. **How many machines are needed?** When a by-product loses its consumer, the cheapest plan switches to other recipes. On the sample sheet 132 of the 322 rows need more machines in some scenario than in the base scenario; one void recipe goes from 0 to 52 buildings.
3. **How much input, power and belt capacity is needed?** The same holds for every flow.

## 3. Goals and non-goals

Goals:
* Opt-in, per sheet. Nothing changes when the mode is off, and switching it off and on again loses nothing.
* The sheet looks almost the same: every number keeps its nominal value and gets its worst case.
* Honest answers: a reported unbalanced scenario is real; "proven" appears only with a proof; worst cases say "found" and come with the scenario that produced them.
* Works on large sheets (hundreds of rows, dozens of chests), in the background, without blocking the UI.
* Interactive: after a change of the sheet, the player gets information useful enough to keep working on it as soon as possible, without waiting for the end of the analysis. Meanwhile the analysis keeps updating what the sheet shows.

Non-goals:
* Time and logistics: buffer sizes, start-up, belt and inserter throughput, circuit logic, how the game shares resources between lines. The analysis is steady-state, like the rest of YAFC.
* Ranges for desired ingredients and for rows with a fixed building count. Desired ingredients stay fixed; a fixed building count becomes an upper limit in this mode (§5).
* Worst cases proven optimal, or a proof that every scenario balances, for every sheet within a fixed time: both problems are intractable in general (§6). The common case is proven at once; otherwise the player gets a proven bound of the worst slowdown, which tightens while the analysis runs.

## 4. What the player sees

### 4.1 Switching the mode on
The player switches the mode per sheet. It is off whenever a project is loaded: the mode is switched on demand, so it is not saved and not in the undo history.

Switching on keeps all amounts: each desired product becomes a chest with Min 0 and Max = its amount. The player can set the **minimum** of a chest, the amount when the chest is full (Min = Max is a fixed target that never stops; 0 ≤ Min ≤ Max is enforced). Switching off restores today's view exactly; the minimums stay in the file for the next time.

### 4.2 The result
In this mode the sheet shows the result of the analysis for the scenario that it shows (normally the base scenario): whether that scenario stalls, slows down or is balanced, whether another scenario is unbalanced, and whether "all scenarios balance" is proven, not proven or still being analysed. The result describes the shown scenario, so a slowdown found elsewhere does not make a balanced scenario look slowed down. While the analysis runs, the sheet shows its progress.

Where the quick proof does not decide, the result also says how bad any scenario can be: "no slowdown below 87%, proven". The bound rises while the analysis runs (§6.2). When it meets the share of the witness, the witness is proven to be the worst slowdown; when it reaches 100%, every scenario is proven to balance.

For an unbalanced scenario, the sheet reports the full chests of the witness, the products that are not produced (or, for a slowdown, its share at an equal split and the slowest products) and the links that it cannot balance, with their amounts, such as "tar: a surplus of 0.014/s that nothing can consume". The witness is simplified before it is shown, so that it has few full chests and looks like the sheet that the player knows, and the description names the goods that most likely cause the imbalance (§10.1).

**Which witness.** Stalls come first: if any scenario stalls, the witness is the stall with the fewest full chests, never a slowdown. Otherwise it is the worst slowdown found, the one with the lowest share. A quick analysis shows only its final witness; one that takes longer than 2 s shows the best witness so far and replaces it as better ones come. Once the player has opened a witness, the sheet keeps offering it; if a worse slowdown turns up later, the sheet offers that one too. An edit starts a new analysis and forgets the opened witness.

### 4.3 Looking at a scenario
On request, the sheet shows the witness: the full chests get their minimum, and the plan leaves the unbalanced links unbalanced, marked like the existing infeasibility diagnostics. The worst cases skip unbalanced scenarios (§4.4), so the numbers of this view can be above them. The scenario is applied in memory only: it is not saved and not recorded in the undo history. The sheet never switches by itself, because a view that changes without an edit is confusing, and because the player must be able to look at the result of a fix.

The player can also pick a scenario: switch a chest between full and requesting in the shown scenario, or show a chest alone, the scenario in which only this chest requests. A scenario picked this way is checked at once with one LP, without restarting the analysis, and its result is reported like any other.

An edit never switches the view, also an edit of a chest: the same chests stay full, with their new amounts. After an edit the analysis runs again, and the previous result stays shown, marked as outdated, until the new one comes. The last 10 scenarios that the player viewed are candidates for the worst slowdown. When the player has fixed the shown scenario, the sheet stays on it and reports it as balanced (and any other unbalanced scenario).

### 4.4 Worst cases
```
 Recipe          Buildings   Ingredients           Products
 Iron plate        6.0       [iron ore 12/s]       [iron plate 12/s]
                  ^7.2        ^14.4                 ^14.4
 Tar void          0         [tar 0/s]
                  ^3          ^1.8
```
For every building count and every flow (the ingredients, products and fuel of each row, and the totals of the sheet and of nested tables), the sheet shows the worst case found, `^max`, together with the nominal value. On request it shows the scenario that needs it.

The worst case of a summary, for example the iron ore that the whole sheet consumes, is the largest total that occurs in a single scenario. It can be less than the sum of the rows' worst cases, because the rows reach their worst cases in different scenarios. Unbalanced scenarios are not included, so while one is reported, the worst cases cover only the balanced scenarios, and the imbalance should be fixed first.

The nominal values are the plan of the base scenario, the same plan as with the mode off. The intended use: the player designs for the nominal values and adds capacity where a worst case is higher, or changes the design (a void, a sink, another recipe) where the worst case comes from a by-product that loses its consumer.

### 4.5 No tolerance
Any imbalance makes a scenario unbalanced, however small; only the rounding errors of the solvers are ignored. A scenario is unbalanced when its imbalance is above a billionth ($10^{-9}$) of the sum of the sheet's amounts (the chests at their maximum and the other fixed amounts), and there is no setting for it. The imbalance of a design flaw grows with the amounts, and so do the rounding errors, so the answer is the same at any scale; a tolerance in items per hour would hide a flaw at one scale and report it at another. A player who accepts a small surplus says so in the sheet, as today: a link that allows over-production, or a void recipe. On the sample sheets, at 0.001 to 1000 times their amounts, the rounding errors stayed below $6 \cdot 10^{-11}$ of the amounts and the smallest real imbalance was $3.5 \cdot 10^{-9}$ of them. Small imbalances are real: on the sample sheet they come from the same flaws as its large imbalances (down to 0.0004 items per hour, in scenarios that use little of the flawed line).

## 5. What is computed

The mathematics behind this section and the next one is explained in the companion document.

**The model.** YAFC already turns a sheet into a linear program (LP): one variable per recipe row (its recipes per second), one constraint per link (production minus consumption equals the amount, or is at least / at most the amount for links that allow over-production / over-consumption), and the cheapest plan by YAFC's costs. The analysis uses exactly this LP (after PR 1 a `SolverModel`, from which the analysis takes its own copy, `RangeModel`), with one change: **a row with a fixed building count is an upper limit**, 0 ≤ rate ≤ fixed rate. A fixed building count describes machines that the factory has; in a scenario that does not need their output, they stand still instead of running at full speed. With the equality, every sheet with a fixed row that feeds a chest would be unbalanced when all chests are full. With the mode off the equality stays.

**Scenarios.** In a scenario each chest is full (its amount is Min) or requesting (exactly Max). An unbalanced scenario therefore means "the requesting chests cannot be served at their full rates while the other chests are full". The model does not describe what the factory physically does then (a line halts, or lines slow down); it tells the player that the design has such a scenario.

**Imbalance.** The imbalance Φ of a scenario is the smallest total amount that the factory cannot balance: an LP may leave links unbalanced and minimises the total (the "phase 1" of the simplex method). Each link counts in its own units:

$$\Phi(z)=\min\ \sum_\ell (s^+_\ell+s^-_\ell)\quad\text{such that}\quad A r - s^+ + s^- = b(z),\ r\ge 0,\ s^\pm\ge 0 ,$$

where $r$ are the recipe rates, $A$ the link coefficients of the recipes, $b(z)$ the link amounts in scenario $z$, and $s^\pm$ the surplus and shortage of each link (with the senses of one-sided links and the limits of fixed rows). A scenario is **unbalanced** when $\Phi > \theta$, with the threshold $\theta = 10^{-9}$ times the sum of the amounts (§4.5).

**Stall or slowdown.** A *goal* is a row that the zero plan does not satisfy, so the factory must deliver to it: a chest, a fixed target, a desired ingredient that it must consume. In an unbalanced scenario a goal gets between 0 and its amount (a full chest at most its minimum). A goal **stalls** if it cannot get anything at all. That is decided near the zero plan: the *tangent cone* of the LP at "nothing runs" keeps only the constraints that the zero plan meets exactly (the rows with room to spare and the limits of fixed rows drop out, the other goals are open in their direction), and the goal stalls exactly when its amount is unbalanced in the cone, $\Phi > \theta$ as above. The cone is a relaxation of the LP, so a stall is always unbalanced. Closing a chest (full with Min 0) only narrows the cone, so a goal stalls in some scenario exactly when it stalls with all other chests full: one LP per goal finds every possible stall, and "no stall" is always proven. An unbalanced scenario without a stall is a **slowdown**. Its severity is the *share at an equal split* $\lambda^*$: the largest $\lambda$ such that every goal gets at least $\lambda$ times its amount, with the total imbalance within $\theta$. The game will not share like that, but $\lambda^*$ is what the factory can deliver to all goals at once, and it ranks the slowdowns.

**Why full and requesting are enough.** Φ is a convex function of the chest amounts (the optimal value of an LP is convex in its right-hand side). Its largest value over all amounts in between (half-full chests, machines at 37%, time-sharing between scenarios) is therefore at a corner, where each chest is full or requesting. Likewise, machine counts that cover the corners also cover every mix of them. For a system without tolerance this is Rohn's theorem on strong solvability: a linear system with interval right-hand sides is solvable for every right-hand side if it is solvable at the corners (Rohn 1981). One caveat: the *cheapest* plan at a point in between can use a recipe that no corner uses. The sizing still suffices, but the sheet for that point would show a row that the analysis reported as 0 (rare: once in 34 random networks of the prototype).

**What is reported.**
* Search for unbalanced scenarios: a stall or a slowdown found, with a witness; all scenarios balance, proven; or no stall and no slowdown found, not proven. Without a stall, also a proven lower bound of $\lambda^*$ over all scenarios (§6.2).
* Worst case of a row: its largest rate (shown as buildings) in YAFC's cheapest plan over the analysed scenarios, with the scenario that produced it; flows likewise. Unbalanced scenarios do not count for the worst cases.
* Nominal values: the base scenario, solved exactly like the normal solve, so the numbers match the mode off (except fixed rows, which may run below their count).

## 6. How it works

Both parts run in the background, in parallel, on their own copy of the LP (`RangeModel`).

### 6.1 Search for unbalanced scenarios (Stage A)
Whether a scenario can be balanced does not depend on costs, so this part ignores them.

**Stalls first.** One cone LP per goal (§5) finds every goal that can stall. Each such stall is simplified: a full chest is switched back to requesting if the goal still stalls; one pass suffices, because opening a chest only widens the cone. The stall with the fewest full chests is the witness. On the sample sheet 44 of its 49 goals can stall, and the simplest stall has 8 full chests; finding it takes about 3 s.

**The key idea: single chests bound all combinations.** Call a sheet *homogeneous* when its only targets are the chests (every Min is 0, no fixed rows, no other constant amounts); the sample sheet is one. Then plans can be scaled and added: a plan that serves chest A alone plus a plan that serves chest B alone serves both chests, with at most the sum of their imbalances. With $\Phi_i$ the imbalance of the scenario "only chest $i$ requests":

$$\max_i \Phi_i\ \le\ \max_{\text{scenarios}} \Phi\ \le\ \sum_i \Phi_i .$$

So N + 1 ordinary LPs of the sheet (each chest alone, and all chests full, which is trivially balanced on a homogeneous sheet but needed on the others) usually decide:
* if a single chest alone is unbalanced ($\Phi_i > \theta$), that chest stalls (on a homogeneous sheet the cone of a chest alone is this LP);
* if the sum is within the threshold ($\sum_i \Phi_i \le \theta$), no scenario is unbalanced: **proven**. This proof does not depend on solver tolerances, because the summed plans are explicit and their imbalance is computed directly.

So on a homogeneous sheet an unbalanced scenario exists exactly when a chest can stall, and slowdowns occur there only together with a stall in another scenario; combinations could only matter if imbalances below the threshold added up above it. In practice this test usually decides: on the sample sheet it finds the unbalanced scenario, and once the flaw is fixed, it proves the whole sheet in under half a second. Sheets that are not homogeneous use a variant of the same argument (§10.2), which also checks each real scenario "only chest $i$ requests".

**Otherwise: the worst slowdown found, then narrowed.** In general, deciding whether any scenario is unbalanced is NP-hard: it asks for the worst optimal value of an LP whose right-hand sides lie in intervals (Gabrel, Murat & Remli 2010; Hladík 2018). When the single chests do not decide, Stage A looks for the worst slowdown among a few candidates: the viewed scenarios, the base scenario, all chests full and each chest alone. Then it narrows the worst slowdown from below (§6.2). This happens mostly on sheets that are not homogeneous: the homogeneous copy has no fixed rows, so the single chests do not prove a sheet whose fixed row takes a surplus.

**A slowdown is simplified** before it is shown: each full chest in turn is switched back to requesting if the scenario stays unbalanced and its share does not rise (beyond the noise of the solver; a lower share is kept), until no full chest can be switched back. The simpler example is as bad as the one found.

### 6.2 Narrowing the worst slowdown (Stage A, second part)
When the single chests decide neither way, Stage A goes on: it proves a lower bound of the share $\lambda^*$ over all scenarios and raises it, until it meets the share of the worst slowdown found (which is then proven the worst one) or 1 (every scenario is proven to balance). It is an *anytime* proof: every bound published on the way is proven. A bound above 0 does not exclude a stall, because $\lambda^*$ is measured with the threshold; stalls are decided by the cone LPs of §6.1.

**One plan for many scenarios.** The proof of §6.1 serves every scenario with a sum of fixed pieces, $r_0 + \sum_{i \text{ requesting}} r_i$. The narrowing lets an LP choose the pieces: a base plan $r_0$ for all chests full and one *increment* $r_i$ per chest, which may also take from the base plan, such that in every scenario the plan $r(z) = r_0 + \sum_i z_i r_i$ stays within the bounds of the columns and gives every goal at least $\lambda$ times its amount, with the imbalance within the budget, and $\lambda$ as large as possible. The bounds of a row are affine in the scenario, so a row holds in every scenario when it holds in its worst one, and that is found chest by chest: an increment counts only where it hurts (one auxiliary variable per row and chest). The LP stays linear, with one copy of the sheet per chest. In robust optimisation this is an affinely adjustable plan (Ben-Tal et al. 2004); over the cube of scenarios its robust counterpart is exact and small. It generalises the proof of §6.1, whose fixed pieces are one choice of the LP.

**Easy chests stay full.** The single-chest plan $r_i$ of the homogeneous copy can be added to any plan of any scenario: it keeps every other row (up to its imbalance $\rho_i$) and adds exactly the range of chest $i$. So requesting chest $i$ never lowers $\lambda^*$, if the imbalance budget grows by $\rho_i$. The *easy* chests, those with the smallest $\rho_i$ up to half the threshold together, stay full in the narrowing, which gets the rest of the threshold as its budget; its bound then holds for every scenario. Only the other, *hard* chests make the problem large.

**Splitting.** One affine plan for all scenarios can be too rigid. So the scenarios are split into groups, a *branch and bound* on the hard chests: fixing a chest to full or to requesting gives two groups, and each gets its own plan. A group that fixes every chest is one scenario, and its LP is exact. Fixing a chest only relaxes the LP of the parent (a full chest drops its terms, a requesting one makes them exact), so a group's bound is at least its parent's, and one LP instance serves all groups by changing bounds, with a warm start. The bound of the sheet is the lowest bound of the groups.
* The group with the lowest bound is split first (best first): every search must split it, and so no other group is split in vain (Dechter & Pearl 1985).
* The chest to split on is the one whose fixing, by the duals of the group's LP, gains the most on both sides (the product of the two estimates, as in branching rules of integer programming; Achterberg, Koch & Martin 2005). Splitting on the scenarios that bind is also the rule of Postek & den Hertog (2016).
* A group is closed when a scenario in it is as bad as its bound: the scenario that the duals point to (each open chest on the side that binds: requesting if fixing it full would gain more, full otherwise) is evaluated with the share LP. A group is also closed when its bound reaches the worst known scenario. The scenarios found this way are ranked like those of Stage B, so the narrowing also finds worse witnesses.

**Larger roots first.** If the increments may take from every column of the base plan, the LP is slow on large sheets (one LP did not finish in 500 s). The increments therefore take only from the columns with a limit (fixed rows) in the first LP of the whole set of scenarios, the *root*. Then the root is solved again with more columns: those of the cheapest plan of all chests full and, for each column with a limit, of a plan of all chests full that runs it as much as possible; then also those of the phase-1 plan of all chests full. Each set contains the previous one, so its bound is at least as high, but its LP can be much slower; the narrowing stops early when the bound meets the witness. Each larger set gets a new LP: a warm start after relaxing the bounds was much slower (51 s against 8 s on a sample sheet). The branch and bound goes on with the LP of the first set.

**Proven, not trusted.** The bound is not taken from the solver. The plans are explicit, so for every group the worst imbalance over its scenarios is computed directly: for each row its worst case over the increments, plus the error of clipping the plan to the bounds of its columns. The bound is the largest $\lambda$ (at most the LP's) for which this stays within the budget. The LP may spend only half of the budget, so that its rounding errors fit into the other half. A failed LP proves nothing new: the group keeps the bound of its parent.

**Without a time limit.** The narrowing runs until it finishes or an edit cancels it (a running LP is interrupted), on the thread of Stage A, alongside Stage B. The number of groups can grow exponentially with the number of hard chests. On the sample sheets most cases finished within a minute and the others within a few minutes, except where no scenario was known that meets the bound (§10.8).

### 6.3 Worst-case search (Stage B)
The largest rate of a row in the *cheapest* plan over all scenarios is a problem on two levels (the cheapest plan inside, the worst scenario outside), with no shortcut like the single-chest bound: the cheapest plans of single chests do not add up to the cheapest plan of a scenario. So Stage B is an *anytime* search. It evaluates many scenarios, keeps for every row and flow the largest value with its scenario, and publishes the results while it runs; hence "worst case found".

A scenario is evaluated by YAFC's normal LP; if the imbalance of its solution, computed directly, is within the threshold, that is the plan (about 1 ms). Otherwise a phase-1 LP measures Φ: an unbalanced scenario does not count for the worst cases, and Stage A ranks it (§10.3); a balanced scenario that the normal LP failed to solve (a numerical failure) is sized by the cheapest plan with that imbalance.

The order of the scenarios:
1. the base scenario, then the scenarios that the player viewed, so the first published worst cases already cover the scenario on the screen;
2. all *simple* scenarios: at most two chests changed from "all requesting" or from "all full" (about 2450 for 49 chests);
3. a **Jacobian-guided search**: from the scenario that produced a row's largest value, each chest is moved by 1% of its range to see in which direction every row grows; for each row the search jumps to the scenario in which every chest moves the way that increases that row, and it repeats from every scenario that raised a maximum.

On random networks the search found the true maximum for 99% of the rows. On chest subsets of the balanced variant of the sample sheet it matched a full enumeration, and its Jacobian phase raised 120 rows above the simple scenarios. Stage B takes about 20 s on the balanced variant of the sample sheet (about 8500 scenarios) and 27 s on the original.

The worst cases come from different scenarios, so their sum (1990 buildings on the balanced variant of the sample sheet) is larger than the plan of the base scenario (1432). "The smallest set of buildings that suffices in every scenario" is a different, robust design problem; its exact methods were tried and are far too slow (§7).

### 6.4 In the background
* The analysis of a sheet starts when YAFC solves the sheet: for every sheet with the mode on when a project is opened, then for the edited sheet. Each analysis keeps up to two CPU cores busy, one per stage: Stage A usually for one to a few seconds, Stage B for 20–30 s on the sample sheet. Where the single chests do not decide, the narrowing (§6.2) keeps the core of Stage A busy until it finishes, which can take minutes on a large sheet, or longer. It goes on when the player switches to another page, and its results stay with the sheet.
* An edit that changes the problem cancels the running analysis, and a new one starts after the next solve. Other changes, such as showing a scenario, leave it running.
* Unbalanced scenarios that Stage B or the narrowing meet are ranked like the candidates of Stage A: a worse slowdown becomes the witness, unless there is a stall.
* Numerical safety: the status of YAFC's normal LP is never used to classify a scenario (its relaxed tolerance accepts some unbalanced scenarios). A failed LP is retried and otherwise "unknown", never "balanced". Every LP has an iteration limit as a guard against a stalled solver (GLOP once stalled for minutes on one LP).

## 7. Design decisions and alternatives

Decisions:
* **Fixed building counts are upper limits** in this mode (§5). With the equality the mode would report an unbalanced scenario on every sheet with a fixed row that feeds a chest. Edge case not modelled: a nuclear reactor burns fuel whether or not its heat is used.
* **No tolerance, a threshold relative to the amounts** (§4.5). An earlier version had tolerances per type in Preferences (1 item, 100 fluid units, 100 MJ per hour), summed with weights. They were removed: the imbalances below them were not rounding errors but the same flaws, scaled with the requested amounts; the weight of fluids made a surplus look smaller when the sheet could turn it into a fluid; and a fixed threshold fails at large scales (at 1000 times the amounts of a sample sheet, a threshold of $10^{-6}$ items per hour reported rounding errors as imbalances, and the search took 320 s instead of 22 s).
* **Scaled LPs.** The LPs of the analysis solve for rates scaled so that the amounts add up to 100 per second. GLOP's tolerances are absolute: with tiny amounts it reported a real imbalance as 0.
* **Classification by the phase-1 LP**, not by the normal LP's status (relaxed tolerance) and not by a single penalty LP (min cost + large penalty × imbalance). The penalty LP was faster but reported 1–2 false imbalances near the tolerance.
* **The scenario view only on request**, never automatic (§4.3).
* **The narrowing without a time limit** (§6.2). Its bound is useful while it rises, it never blocks the UI, and an edit cancels it. A time limit would only stop it where it is needed most.
* **The narrowing proves with GLOP alone.** Its LPs are ordinary LPs, and its bound is checked on explicit plans, so the solver's tolerances cannot make it wrong.

Alternatives considered and rejected:
* **Enumerating scenarios**, or grouping heuristics: 2^N scenarios; heuristics miss rare unbalanced scenarios of several chests.
* **Splitting the chests into independent groups:** correct, but by-products such as ash (burnt fuel), coke and hydrogen couple almost everything; the sample sheet is one group. The single-chest bound of §6.1 is the extreme, always valid form of such a split.
* **A mixed-integer program for unbalanced scenarios** (instead of the narrowing): by LP duality, the imbalance of a scenario equals the value of the best *certificate*, a price for each link such that no recipe gains value, valued at the link amounts. Only the chest terms depend on the scenario, so a MILP with one yes/no variable per chest searches all scenarios at once: the flexibility test of chemical process design (Halemane & Grossmann 1983; Swaney & Grossmann 1985) in its duality-based form (Zhang, Grossmann & Lima 2016), with the products of prices and chest variables linearised exactly (McCormick 1976). It was implemented with SCIP. Plain, it did not finish in 60 s on the sample sheet; with tight bounds of the chests' prices (Gleixner et al. 2017) it proved the 49-chest variant in 0.003 s. Rejected: SCIP is native code, so a crash would take YAFC down; its tolerances limit the smallest imbalance that it can prove absent; it gives no bound before it ends, so it needs a time budget, after which nothing is known; and it does not rank slowdowns.
* **Dantzig–Wolfe decomposition of the narrowing's LP** (Dantzig & Wolfe 1960), with the increments as columns shared by all groups: tried; without dual stabilisation the master LP stalled (many columns with a positive reduced cost, no progress) and grew slower than the direct LP. Left as future work (§10.9).
* **Proving that the found building counts suffice for every scenario** (a MILP like the one above, with the worst cases as limits, iterated as column-and-constraint generation): neither a witness nor a proof in 30–60 s on the sample sheet. The smallest robust set of buildings has the same subproblem.
* **Additive capacities** (the sum of the single-chest plans, sufficient by construction): 3434 buildings against 1990 for the worst cases found. Too loose to show.
* **Exact worst cases** by a strong-duality MILP, a KKT/big-M formulation, multiparametric LP or Benders decomposition: unbounded prices bring back big-M constants, Pyanodons coefficients (0.003 to 4000) make big-M badly conditioned, the number of regions grows exponentially, and Benders cuts are invalid when maximising over scenarios.
* **Random scenarios after the search:** 500 never improved a maximum on the sample sheet; not used.
* **Letting the player tag sinks and recyclers:** unnecessary, because the question is whether *any* balance exists.

## 8. Implementation and complexity

The mode is off by default and isolated: the analysis lives in a new folder, `Yafc.Model/Model/RangeAnalysis/`, and its UI mostly in `ProductionTableView`. No new dependency. PR 2 to 3b add about 5200 lines of production code (including documentation comments) and 2200 lines of tests; the follow-up proposal about 1200 and 650 more.

The PRs can stop at any point: PR 2 alone is useful (search for unbalanced scenarios, without worst cases), PR 2b tells stalls from slowdowns, PR 3 adds the worst cases, PR 3b the narrowing of the worst slowdown, and the follow-up is optional.

| PR | Content |
|---|---|
| 1 | `ProductionTable.Solve` split into building a `SolverModel`, solving it and applying the solution; no behaviour change |
| 2 | the mode, minimums, Stage A and its result, the scenario view |
| 2b | stalls and slowdowns: the stall search, the worst slowdown and its share, their report |
| 3 | Stage B, worst cases in the sheet, the cheapest description of an imbalance |
| 3b | the narrowing of the worst slowdown: the policy LP with its direct check, the branch and bound, the proven bound in the result |

Changes outside the new folder: `ProductionTable` (the mode, the shown scenario, the chest rows of the LP), `ProductionTableContent` (`amountMin`; the amounts of a row at any rate), `SolverModel` (PR 1), `ProductionTableView` (the display of the mode), `ProductionLinkSummaryScreen`, `DropDownPanel` (a fix: a text edit is kept when its menu closes) and the English locale. PR 1 is useful on its own: the LP of a sheet becomes plain data that other analyses can reuse, and the solve gets its first unit tests.

## 9. Questions for maintainers
1. Is a per-sheet toggle right, or should the mode be a page type?
2. PR 1 is a standalone refactor. Is it welcome as the first PR?
3. Any objection to the new saved property (§10.6)?
4. Is the scenario view acceptable: a sheet solved for a scenario that is not saved and not in the undo history, switched on request?
5. Is it acceptable that the narrowing (§6.2) runs without a time limit, keeping one CPU core busy until it finishes or the sheet changes, and that on some sheets it ends with a proven bound below the worst slowdown found, or does not end at all?
6. Is a fixed building count as an upper limit in this mode acceptable, while the normal mode keeps the equality?

## 10. Details

### 10.1 Reporting and the scenario view
* **Describing an imbalance.** Among the descriptions of the witness with the smallest imbalance, the analysis names the cheapest goods by YAFC's cost analysis. (The existing infeasibility diagnostics also weigh the goods by their cost, but the other way round: they divide the imbalance by the cost, so they prefer to name expensive goods.) A requesting chest is named only if nothing else can carry the imbalance, because "a chest does not get its amount" describes every unbalanced scenario. If the sheet can turn the surplus into another good, the description may name that good; this is correct (the factory runs if that much of it is voided), and the player is told so. The description may move at most half the threshold to cheaper goods.
* **Reported imbalances.** The description lists the links whose imbalance is above the threshold (the others carry rounding errors), or the largest one if the imbalance is spread over links that are each below it.
* **Solve of an unbalanced scenario.** The normal solve allows the reported imbalances, each larger by a margin: the threshold or 1e-5 of the link's production plus consumption, whichever is larger. With exactly the smallest imbalance, the solve has only solutions on the edge of its bounds, and its rounding errors can leave it without any; then YAFC's infeasibility diagnostics ignore the recipe costs.
* **Picking a scenario.** Switching a chest starts from the shown scenario, or from the base scenario; without full chests the sheet returns to the base scenario. Chests with Min = Max cannot be switched (they do not change between scenarios).
* **History:** the viewed scenarios (at most 10, the latest first) are kept in memory; after an edit of a chest, the shown and the viewed scenarios keep their full chests with the new amounts; a chest that was removed or became a fixed target (Min = Max) is no longer full, and a scenario without full chests is the base scenario.
* **Worst cases.** In the base scenario `^max` is at least the nominal value (the base scenario is one of the analysed scenarios). The accumulators of solar panels and lightning attractors (the only quantity that is not linear in the recipe rates) get the count at the row's worst-case building count.
* **Electricity and fuel** are ordinary goods in YAFC, made by ordinary generator rows, so they get worst cases like any other good; a linked electricity is an ordinary intermediate good. Generators follow the demand like any other recipe, so electricity takes part in an imbalance only through other goods: a fuel that is a by-product and must be burnt, or a fuel that comes only from a line whose chest is full.
* **Built building count.** YAFC lets the player enter how many buildings of a row are built, and warns when the plan needs more. In this mode the warning compares the built count with the worst case.

### 10.2 Formulation
* Rows: `Match` (=), `AllowOverProduction` (≥), `AllowOverConsumption` (≤); links without both a producer and a consumer are free and dropped. Chest rows are always present, also with the amount 0: the normal solve drops a link without consumers when its amount is 0, which would let a stopped line keep producing into nowhere and hide exactly these imbalances. The scenario view keeps them too. Fixed rows: $0 \le r_m \le f_m$ in this mode. A scenario $z \in \{0,1\}^N$ gives the chest amounts $y_i = \text{Min}_i + z_i\Delta_i$, $\Delta_i = \text{Max}_i - \text{Min}_i$.
* **Sheets that are not homogeneous** (Min > 0, fixed rows, constant links in nested tables, desired ingredients) use a *homogeneous copy* of the LP: chest rows get the amount $\Delta_i e_i$, every other row 0 (same senses), fixed columns are removed. With $r_0$ a phase-1 solution of the real model with all chests full and $r_i$ of the copy for chest $i$ alone, $r_0 + \sum_{i\in S} r_i$ is a plan for every scenario $S$ (removed columns stay at their value in $r_0$), so $\max_z \Phi \le \rho_0 + \sum_i \rho_i$, with $\rho$ the imbalance of each explicit solution, computed directly after the solution is clipped to the bounds of its columns ($0 \le r \le f$).

### 10.3 Stage A, step by step
1. Stalls: one cone LP per goal, a chest alone (all other chests full) or, for another goal, all chests full. Every goal that stalls there is simplified in one pass (a full chest with Min > 0 is open in the cone either way, so it is switched without an LP; the chests that the best stall so far keeps full are tried first, and the pass stops when it keeps as many full). The stall with the fewest full chests is the witness, described with every goal that stalls in it. The cone LPs use the primal simplex: on a sample sheet the dual one ran into the iteration limit on two of them.
2. Proof: "all chests full" ($r_0$, $\rho_0$) and each chest alone in the homogeneous copy ($r_i$, $\rho_i$; on a homogeneous sheet these are the cone LPs of step 1): $\rho_0 + \sum_i \rho_i \le \theta$ proves that every scenario balances.
3. Slowdowns: the viewed scenarios, the base scenario, all chests full and, on a sheet that is not homogeneous, each chest alone are evaluated by the phase-1 LP; for each unbalanced one, the share LP gives $\lambda^*$. The lowest share (an earlier candidate wins a tie) is the witness, otherwise the result is not proven.
4. Slowdown simplification: in a fixed order, each full chest is switched to requesting if the scenario stays unbalanced and its share is at most the witness's share plus $10^{-6}$; a lower share becomes the witness's share. Neither Φ nor the share is monotonic in the set of full chests, so the passes repeat until nothing changes. Then no single full chest can be switched back without making the slowdown milder, although a smaller witness may exist.
5. The slowest goals: one more LP fixes the share at $\lambda^*$ and lets every goal gain up to 1 percentage point; the goals that gain less than half of it limit $\lambda^*$.
6. Progress: each simpler stall, and the worst slowdown before its simplification, is published after 2 s (§4.2).
7. Ranking: after these steps, unless a scenario stalls or the result is proven, another thread takes the unbalanced scenarios that Stage B and the narrowing meet, as they come. Each gets the share LP; a lower share than the witness's (beyond $10^{-6}$), or any unbalanced scenario of a result that is not proven, is simplified as in step 4, described as in step 5 and published as the new witness. Without the proof that nothing stalls (a cone LP failed), such a scenario may turn out to stall; then the ranking stops.
8. Narrowing (§6.2), at the same time as step 7, on the thread of Stage A:
   * Split: the residuals $\rho_i$ of the single chests in the homogeneous copy, in increasing order; a chest is easy while their sum stays within $\theta/2$. The budget of the hard chests is $\theta_D = \theta - \sum_{\text{easy}} \rho_i$, of which the LP spends half.
   * Policy LP: the copies of the base plan and of each hard chest's increment (an increase and a decrease part per column); the exact rows (an equality without a chest) hold in every copy, and only the base plan has imbalance variables. Each other row gets its production in each copy and, for each bound of the row, one term per hard chest: $\min(0, q_i)$ for a lower bound and $\max(0, q_i)$ for an upper bound, where $q_i$ is the production of increment $i$ less what chest $i$ adds to the bound (only on its own row, where $\lambda$ times the change of its amount enters). A group fixes chest $i$ full by dropping the link $w_i \le q_i$, and requesting by dropping $w_i \le 0$. The columns: $r_0 - \sum_i r_i^- \ge 0$ and $r_0 + \sum_i r_i^+ \le f$.
   * Roots: the decreases allowed on the columns with a limit; then on the pool (the cheapest plan of all chests full, and for each column with a limit a plan of all chests full with the imbalance budget that maximises it with a weight of $10^{-4}$ on the other columns); then on the pool and the phase-1 plan of all chests full. A set that is not larger is skipped; each set is a new LP. GLOP with the dual simplex and a feasibility tolerance of $10^{-11}$ (the default $10^{-8}$ per row summed over the copies exceeded the budget).
   * Check: the explicit plans give, per row, the lowest and the highest production of the other copies and the production of the own chest's increment; the worst violation of the row's bounds over the own chest's two cases is summed over the rows, plus the clipping error of each column (its excess over its bounds times the sum of its coefficients). The bound is the largest $\lambda$ up to the LP's value, by bisection, with this sum within $\theta_D$.
   * Branch and bound: best first by bound, deeper first on a tie; branching on the open chest with the largest product of its two dual estimates (the duals of the links times the terms, and the reduced costs of the terms' bounds times the excess of $q_i$); a child is closed when it fixes every chest, when the share of its dual scenario (with the LP's budget, like with like) is within $10^{-6}$ of its bound, or when its bound reaches the lowest such share of a known scenario. The bound of the sheet, the lowest bound of the open and the closed groups, is published when it rises; 1 makes the result "proven".

### 10.4 Stage B, step by step
* **Evaluator** of a scenario: (1) the normal LP, built exactly like the normal solve; its solution is used if its imbalance, computed directly, is within the threshold; (2) otherwise the phase-1 LP with strict tolerances: Φ > θ means unbalanced; (3) otherwise the normal LP failed only numerically (not seen on the sample sheets at their own scale): the cheapest plan with an imbalance of at most Φ, or the phase-1 plan if that LP fails too.
* The base scenario is solved first and cold, like the normal solve, so degenerate optima cannot make the nominal numbers differ from the mode off.
* The first worst cases are published after the base and the viewed scenarios, then at most once per second. The search stops after 20 000 solves of the normal LP.
* Jacobian search: the derivatives at a scenario are finite differences, one perturbed solve per chest (a requesting chest moved down, a full chest up, by 1% of its range), evaluated by the same evaluator as the scenarios, so a perturbed scenario with a small imbalance does not stall the search. For each row, a chest becomes requesting if its derivative is positive and full if it is negative.
* The search is deterministic for a given sheet, but it depends on its path and on which of several equally cheap plans the LP returns.

### 10.5 Robustness and scheduling
* A failed LP is retried once in a fresh GLOP instance with the other simplex. A result that is still not optimal is "unknown", never "balanced" and never "unbalanced": Stage B skips the scenario, and in Stage A the single-chest bound is then unknown, so the result is not proven.
* Every GLOP solve has an iteration limit that grows with the size of the sheet and lies about ten times above what any LP needed on the sample sheets; a stopped solve is a failed one.
* The analysis does not read the live model while it runs in the background, only its own copy of the LP (`RangeModel`); results are applied on the model thread, like the solve result, and the UI reads immutable result objects.
* "Proven" comes only from explicit solutions whose imbalance is computed directly (§6.1 and §6.2, exact up to rounding). The bound of the narrowing is checked the same way; a failed or interrupted LP proves nothing new.
* An edit interrupts a running LP of the narrowing. GLOP forgets an interruption that comes before the solve starts, so it is repeated until the solve returns.

### 10.6 Data
* The code calls the feature by the name of its method, *range analysis* (`rangeAnalysisEnabled`, `RangeAnalysis`, locale keys `range-analysis-*`); only the UI says "Output chest mode".
* Saved: `ProductionLink.amountMin` (`float?`, null = 0; ignored with the mode off, kept in the file). Files without it load as before; older versions of YAFC skip it when they load a file (with a log entry) and drop it when they save it.
* Not saved and not in the undo history: the mode (`ProductionTable.rangeAnalysisEnabled`, off after loading), the shown scenario, the history of viewed scenarios.

### 10.7 Tests
Unit tests with synthetic Lua data and hand-built models compare Stage A, the narrowing and Stage B with brute force over all scenarios on random sheets, homogeneous and general (Min > 0, constant links, fixed rows). For the narrowing: every published bound is at most the lowest share of all scenarios, and the final one reaches the lowest share of the scenarios with the easy chests full, with the LP's budget; a failing solver proves nothing. Hand-built sheets cover typical imbalances, the threshold at scales from $10^{-12}$ to $10^{9}$, the witness, the scenario view, cancellation and saving. The descriptions of the PRs list the tests.

### 10.8 Measurements
Sample sheet: Pyanodons, 322 recipe rows, 325 links (one is free and dropped, §10.2; the other 324 rows: 320 `=`, 4 `≥`; 233 item, 90 fluid and 1 energy row), 49 chests (all items, Max 0.001–2/s), no fixed rows, coefficients 0.003–4000. C#, OR-Tools 9.15.6755, Linux, one core. A balanced variant allows a surplus of construction robots.

| Measurement | Result |
|---|---|
| Stage A, N + 1 LPs (benchmark) | ≈ 0.4 s; proves the balanced variant, finds a single-chest witness on the original (only one chest requests; 1.01 items/h) |
| Imbalances of the original | up to about 31 items per hour (a surplus of construction robots) |
| Stage A (implementation, without Stage B) | the original: 44 of 49 goals can stall; the simplest stall has 8 full chests, and 15 products stop in it, after 3 s (without trying the chests of the best stall first 6 s, without stopping the passes early 9 s); the balanced variant: proven after 0.35 s; other sample sheets and variants (minimums, fixed rows): as before, 0.3 s more for the cone LPs |
| Stage A on a sheet with a fixed row | a slowdown to 13.5% with 36 full chests, after 1.8 s |
| Witness simplification (benchmark) | 48 full chests → 5, 0.3 s |
| Normal LP / phase-1 LP / LP with imbalance limit | 1.2 / 7 / 3 ms |
| Normal LP status with YAFC's tolerance | accepted 2 unbalanced scenarios; `ABNORMAL` for some balanced ones |
| Threshold (sample sheets at 0.001–1000 times their amounts) | rounding errors below $6 \cdot 10^{-11}$ of the amounts, the smallest real imbalance $3.5 \cdot 10^{-9}$ of them; same results at every scale |
| Stage B (implementation) | 27 s on the original (6114 scenarios), 22 s on the balanced variant (8540) |
| Ranking of the unbalanced scenarios of Stage B | the sheet with a fixed row: 1016 scenarios in 7.9 s (in parallel with Stage B, 40 s), none worse than the witness of Stage A; another sample sheet with five fixed rows, which Stage A does not prove: a slowdown to 79% (4 full chests) among 1033 scenarios, in 7.4 s |
| Stage B vs brute force on chest subsets | balanced variant 100% of the maxima, original 241/260 |
| Rows above their nominal value | 132 of 322 on the original (a void recipe: 0 → 52 buildings) |
| Sum of the worst cases, balanced variant | 1990 buildings vs 1432 nominal |
| Independent groups of chests | one group; only 1 of the 324 links, if cut, would separate any chests |
| Narrowing (implementation, alone, without Stage B; limit 300 s), the sheet with a fixed row, 30 hard chests | the slowdown to 13.49% proven the worst after 2.8 s; variants: with a surplus of robots 47.94% after 46 s, with every Min at 10% of Max 64.89% after 16 s, with random minimums 48.13% after 33 s or every scenario proven balanced after 3.4 s, with every Min at 50% proven balanced after 0.9 s |
| Narrowing, a sample sheet with a fixed row and 49 hard chests | the slowdown to 6.23% proven the worst after 12 s; with 5 or 20 more fixed rows after 140 s or 208 s; with every Min at 25% and 20 fixed rows, a worse slowdown than Stage A's (23.3% instead of 30.8%), proven the worst after 9.3 s; with random minimums and 5 fixed rows, the bound reached the worst slowdown that Stage B finds (32.2%) after 89 s, but without Stage B's witness the search did not close in 300 s |
| Narrowing, the sample sheet with minimums (44 hard chests) | every scenario proven balanced after 7.6–12 s; with random minimums, a bound of 87.1% after 21 s and no progress until 300 s (Stage B finds no unbalanced scenario there either) |
| Narrowing, the LPs of the root | 0.7–6 s with the columns with a limit; up to about 135 s with a larger set of columns (49 hard chests); an edit interrupts a running LP within 0.1 s |

Before the implementation, a Python prototype checked the mathematics on random layered networks: the simple scenarios alone right for 98.4% of the rows and the Jacobian search for 99.0% (48 of 60 networks fully right, about 118 solves). Its timings do not carry over to real sheets, whose by-products couple almost all rows.

### 10.9 Future work: a faster narrowing for large sheets
The narrowing's LP has one copy of the sheet per hard chest, and GLOP solves it slowly when there are many hard chests and many columns from which the increments may take. A Dantzig–Wolfe decomposition would keep one small master LP with the base plan and a pool of increments, priced by LPs of the size of the sheet, and the pool would serve all groups of the branch and bound (branch and price). A prototype stalled without dual stabilisation (§7); with it (for example Wentges smoothing, with a bounded mass of the increments) it may scale to sheets that the direct LP cannot finish.

### 10.10 Future work: alternative inputs ("Stage C")
Not implemented and not part of this proposal; it would be a separate Feature Design. Raw inputs are goods without a producer in the sheet. A later version could give each input a lock (locked = always available, the default); unlocking an input adds the scenarios in which it is missing. Stages A and B would run once per such input scenario, on a copy of the model without that input, and show the peak load on the fallback lines. A shortage caused only by the missing input would be reported as a dependency, not as an unbalanced scenario.

### 10.11 References
* J. Rohn, *Strong solvability of interval linear programming problems*, Computing 26 (1981), 79–82.
* J. Rohn, *Solvability of systems of interval linear equations and inequalities*, chapter 2 of M. Fiedler, J. Nedoma, J. Ramík, J. Rohn, K. Zimmermann, *Linear Optimization Problems with Inexact Data*, Springer (2006).
* V. Gabrel, C. Murat, N. Remli, *Linear programming with interval right hand sides*, International Transactions in Operational Research 17 (2010), 397–408.
* M. Hladík, *The worst case finite optimal value in interval linear programming*, Croatian Operational Research Review 9 (2018), 245–254.
* K. P. Halemane, I. E. Grossmann, *Optimal process design under uncertainty*, AIChE Journal 29 (1983), 425–433.
* R. E. Swaney, I. E. Grossmann, *An index for operational flexibility in chemical process design. Part I: Formulation and theory*, AIChE Journal 31 (1985), 621–630.
* Q. Zhang, I. E. Grossmann, R. M. Lima, *On the relation between flexibility analysis and robust optimization for linear systems*, AIChE Journal 62 (2016), 3109–3123.
* G. P. McCormick, *Computability of global solutions to factorable nonconvex programs: Part I. Convex underestimating problems*, Mathematical Programming 10 (1976), 147–175.
* A. Gleixner, T. Berthold, B. Müller, S. Weltge, *Three enhancements for optimization-based bound tightening*, Journal of Global Optimization 67 (2017), 731–757.
* B. Zeng, L. Zhao, *Solving two-stage robust optimization problems using a column-and-constraint generation method*, Operations Research Letters 41 (2013), 457–461.
* A. Ben-Tal, A. Goryashko, E. Guslitzer, A. Nemirovski, *Adjustable robust solutions of uncertain linear programs*, Mathematical Programming 99 (2004), 351–376.
* K. Postek, D. den Hertog, *Multistage adjustable robust mixed-integer optimization via iterative splitting of the uncertainty set*, INFORMS Journal on Computing 28 (2016), 553–574.
* T. Achterberg, T. Koch, A. Martin, *Branching rules revisited*, Operations Research Letters 33 (2005), 42–54.
* R. Dechter, J. Pearl, *Generalized best-first search strategies and the optimality of A\**, Journal of the ACM 32 (1985), 505–536.
* G. B. Dantzig, P. Wolfe, *Decomposition principle for linear programs*, Operations Research 8 (1960), 101–111.
