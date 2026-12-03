# [Feature Design] Output chest mode: find unbalanced scenarios and worst-case sizes when output chests fill up

**Status:** a working implementation exists in a fork, as three stacked pull requests, not yet submitted: PR 1 (a refactor of the solve, no behaviour change), PR 2 (the mode and the search for unbalanced scenarios), PR 3 (the worst cases). The design, the scope and the split into PRs are open to discussion, and parts can be left out (§8). A follow-up proposal, *Full-load speed* (not yet published), builds on this one.

**Target:** YAFC-CE, projects `Yafc.Model` and `Yafc`. No new dependency: the analysis uses the LP solver GLOP of the Google OR-Tools package that YAFC already uses.

**Mathematics:** explained step by step, for readers without a background in optimisation, in the companion document [*Output chest mode: the mathematics explained*](OutputChestModeMathExplained.md).

## 1. Summary

YAFC plans a factory for one situation: every desired product is made at exactly its requested rate, all the time. Real factories, and malls in particular, do not run like that. Each product goes into an output chest, and when a chest is full, its production line stops while the rest of the factory keeps running. With many by-products, as in overhaul mods like Pyanodons, this matters: a stopped line no longer consumes the by-products of shared processes (tar, slag, ash, ...), or no longer supplies an intermediate product that another line needs. The factory then jams or starves, although its YAFC sheet is perfectly balanced.

This proposal adds an optional, per-sheet **Output chest mode**. When the player switches it on:

* each desired product is an *output chest*, which is either **requesting** (it gets its amount, as today) or **full** (it gets its *minimum*, 0 by default);
* in the background, YAFC checks **every combination of full and requesting chests** (a *scenario*) for an **unbalanced scenario**: a scenario that the sheet cannot balance, because a by-product has nowhere to go or an ingredient has no source, so part of the factory stops or slows down. Such a scenario is reported with a short example that the sheet shows on request; otherwise YAFC usually *proves* that there is none, typically within a second. YAFC tells a **stall**, in which a desired product gets nothing at all, from a **slowdown**, in which every product gets something but not all get their amounts; for a slowdown the banner gives the share that every product gets at an equal split;
* under every building count and every flow, electricity and fuel included, the sheet shows the **worst case found** over the scenarios (`^max`), so the player sees where machines, belts, pipes or power plants need more than in the base scenario.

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
| witness | the unbalanced scenario that the banner shows as the example |

## 2. The problem

A small example. Recipe A makes product A and the by-product tar; recipe B consumes the tar and makes product B. The sheet is balanced. Now the chest of B fills up: B stops, the tar has nowhere to go, and A stops too, although its own chest is not full. The other way round, if B needs the tar and the chest of A is full, B starves.

In a real sheet such chains are hidden among hundreds of rows. The numbers in this document come from a Pyanodons mall sheet with 322 recipe rows, 325 links and 49 desired products, called *the sample sheet* below. With YAFC today the player cannot answer:

1. **Can the factory jam or starve?** On the sample sheet it can: some scenarios leave up to about 31 items per hour that nothing can consume. Trying scenarios by hand is hopeless. 49 chests give 2⁴⁹ ≈ 5.6 × 10¹⁴ scenarios, and the dangerous ones are rarely "all on" or "all off".
2. **How many machines are needed?** When a by-product loses its consumer, the cheapest plan switches to other recipes. On the sample sheet 132 of the 322 rows need more machines in some scenario than in the base scenario; one void recipe goes from 0 to 52 buildings.
3. **How much input, power and belt capacity is needed?** The same holds for every flow.

## 3. Goals and non-goals

Goals:
* Opt-in, per sheet. Nothing changes when the mode is off, and switching it off and on again loses nothing.
* The sheet looks almost the same: every number keeps its nominal value and gets its worst case under it.
* Honest answers: a reported unbalanced scenario is real; "proven" appears only with a proof; worst cases say "found" and come with the scenario that produced them.
* Works on large sheets (hundreds of rows, dozens of chests), in the background, without blocking the UI.

Non-goals:
* Time and logistics: buffer sizes, start-up, belt and inserter throughput, circuit logic, how the game shares resources between lines. The analysis is steady-state, like the rest of YAFC.
* Ranges for desired ingredients and for rows with a fixed building count. Desired ingredients stay fixed; a fixed building count becomes an upper limit in this mode (§5).
* Worst cases proven optimal, or a proof that every scenario balances, for every sheet: both problems are intractable in general (§6). The common case is proven at once; otherwise the player gets a proven bound.

## 4. What the player sees

### 4.1 Switching the mode on
A small magnifier button in the left corner of the column headers (left of "Recipe") switches the mode for the sheet. It is off whenever a project is loaded: the mode is switched on demand, so it is not saved and not in the undo history. Its color shows the result (green: all scenarios balance, proven; red: a stall or a slowdown found), and its tooltip explains the mode and gives the status.

Switching on keeps all amounts: each desired product becomes a chest with Min 0 and Max = its amount, shown as the range `min–max`. Its menu gets a **Minimum** field, the amount when the chest is full (Min = Max is a fixed target that never stops), and the amount box also accepts a range such as `0.5..2` (0 ≤ Min ≤ Max is enforced). Switching off restores today's view exactly; the minimums stay in the file for the next time.

### 4.2 The banner
In this mode a one-line banner above the sheet reports the result. Its color depends on the scenario that the sheet shows (normally the base scenario):

| Color | Meaning | Button |
|---|---|---|
| red | the shown scenario stalls (or is unbalanced in an unknown way), or the analysis failed | |
| orange | the shown scenario slows down | |
| yellow | the shown scenario is balanced, but another scenario is unbalanced, or none was found but there is no proof | show that scenario |
| grey | the analysis runs and found no unbalanced scenario yet, or the shown scenario is not analysed yet | |
| green | all scenarios balance, proven | |

The color describes the shown scenario, so a slowdown found elsewhere does not make the banner of a balanced scenario orange. The banner of the base scenario always has a light color, so that it does not blend with a scenario that the player opened, which has the strong color and the button *Back to base scenario*.

For example: *"The base scenario is balanced, but with some chests full, the factory stalls."* or *"... slows down."* with the button *Show the stall scenario* (or *Show the slowdown scenario*). When the base scenario is itself unbalanced, its description is the first row, and the link, with the description of its target, is a row of its own. The share of a slowdown appears only in the view of that scenario: *"This scenario slows down, so worst cases skip it: at an equal split, each desired product gets 13.5% of its amount."* Its tooltip lists the full chests of the witness, the products that are not produced (or, for a slowdown, the slowest ones) and the links that it cannot balance, such as *"Tar: a surplus of 0.014/s that nothing can consume"*. Without an unbalanced scenario the banner shows the status of the search and the progress of the worst-case search.

The witness is simplified before it is shown, so that it has few full chests and looks like the sheet that the player knows. The banner names the goods that most likely cause the imbalance (§10.1).

**Which witness.** Stalls come first: if any scenario stalls, the banner shows the stall with the fewest full chests, never a slowdown. Otherwise it shows the worst slowdown found, the one with the lowest share. A quick analysis shows only its final witness; one that takes longer than 2 s shows the best witness so far and replaces it as better ones come. Once the player has opened a witness from the banner, its link keeps leading to it; if a worse slowdown turns up later, a second link, *Show a worse scenario*, leads to that one. In a scenario view it has a row of its own, "Found another scenario with a bigger slowdown." (or "… in which the factory stalls."); in the base scenario the two links side by side have tooltips: "The scenario with a slowdown that you viewed last." and "A scenario with a bigger slowdown than the one you viewed last." An edit starts a new analysis and forgets the opened witness.

### 4.3 Looking at a scenario
*Show the stall scenario* (or *Show the slowdown scenario*) shows the sheet in that scenario: the full chests get their minimum and are drawn grey, the unbalanced links are marked like the existing infeasibility diagnostics (red, with the deadlock warnings), and the surplus appears among the extra products. The scenario is applied in memory only: it is not saved and not recorded in the undo history. The sheet never switches by itself, because a view that changes without an edit is confusing, and because the player must be able to look at the result of a fix.

The menu of a chest (unless its target is fixed) has *Show with this chest full* / *Show with this chest requesting*, which switches this chest in the shown scenario, and *Show alone*, which shows the scenario in which only this chest requests. A scenario picked this way is checked at once with one LP, without restarting the analysis, and the banner describes it like any other.

An edit never switches the view, also an edit of a chest: the same chests stay full, with their new amounts. After an edit the analysis runs again, and the banner keeps the previous result, marked "(updating…)". The last 10 scenarios that the player viewed are candidates for the worst slowdown. When the player has fixed the shown scenario, the sheet stays on it and the banner turns green (or orange, if another scenario is still unbalanced).

### 4.4 Worst cases
```
 Recipe          Buildings   Ingredients           Products
 Iron plate        6.0       [iron ore 12/s]       [iron plate 12/s]
                  ^7.2        ^14.4                 ^14.4
 Tar void          0         [tar 0/s]
                  ^3          ^1.8
```
Under every building count, every amount of a row's ingredients, products and fuel, and every flow of the summaries (inputs, extra products, electricity) and of collapsed nested tables, the sheet shows the worst case found as `^max`. A click on it shows the scenario that needs it. Goods that the shown scenario does not use (`tar 0` above) are listed when some scenario uses them.

The worst case of a summary, for example the iron ore that the whole sheet consumes, is the largest total that occurs in a single scenario. It can be less than the sum of the rows' worst cases, because the rows reach their worst cases in different scenarios. Unbalanced scenarios are not included, so while the banner reports one, the worst cases cover only the balanced scenarios, and the imbalance should be fixed first.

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
* Search for unbalanced scenarios: "Stall found" or "Slowdown found" with a witness, "All scenarios balance: proven", or "No stall; no slowdown found, not proven".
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

**Otherwise: not proven.** In general, deciding whether any scenario is unbalanced is NP-hard: it asks for the worst optimal value of an LP whose right-hand sides lie in intervals (Gabrel, Murat & Remli 2010; Hladík 2018). When the single chests do not decide, Stage A looks for the worst slowdown among a few candidates: the viewed scenarios, the base scenario, all chests full and each chest alone. If none of them is unbalanced, the status is "No stall; no slowdown found, not proven", and Stage B still reports every unbalanced scenario that it meets. This happens mostly on sheets that are not homogeneous: the homogeneous copy has no fixed rows, so a sheet whose fixed row takes a surplus is not proven. A full proof for such sheets, a mixed-integer program, was tried and is left to a separate proposal (§10.9).

**A slowdown is simplified** before it is shown: each full chest in turn is switched back to requesting if the scenario stays unbalanced and its share does not rise (beyond the noise of the solver; a lower share is kept), until no full chest can be switched back. The simpler example is as bad as the one found.

### 6.2 Worst-case search (Stage B)
The largest rate of a row in the *cheapest* plan over all scenarios is a problem on two levels (the cheapest plan inside, the worst scenario outside), with no shortcut like the single-chest bound: the cheapest plans of single chests do not add up to the cheapest plan of a scenario. So Stage B is an *anytime* search. It evaluates many scenarios, keeps for every row and flow the largest value with its scenario, and publishes the results while it runs; hence "worst case found".

A scenario is evaluated by YAFC's normal LP; if the imbalance of its solution, computed directly, is within the threshold, that is the plan (about 1 ms). Otherwise a phase-1 LP measures Φ: an unbalanced scenario does not count for the worst cases, and Stage A ranks it (§10.3); a balanced scenario that the normal LP failed to solve (a numerical failure) is sized by the cheapest plan with that imbalance.

The order of the scenarios:
1. the base scenario, then the scenarios that the player viewed, so the first published worst cases already cover the scenario on the screen;
2. all *simple* scenarios: at most two chests changed from "all requesting" or from "all full" (about 2450 for 49 chests);
3. a **Jacobian-guided search**: from the scenario that produced a row's largest value, each chest is moved by 1% of its range to see in which direction every row grows; for each row the search jumps to the scenario in which every chest moves the way that increases that row, and it repeats from every scenario that raised a maximum.

On random networks the search found the true maximum for 99% of the rows. On chest subsets of the balanced variant of the sample sheet it matched a full enumeration, and its Jacobian phase raised 120 rows above the simple scenarios. Stage B takes about 20 s on the balanced variant of the sample sheet (about 8500 scenarios) and 27 s on the original.

The worst cases come from different scenarios, so their sum (1990 buildings on the balanced variant of the sample sheet) is larger than the plan of the base scenario (1432). "The smallest set of buildings that suffices in every scenario" is a different, robust design problem; its exact methods were tried and are far too slow (§7).

### 6.3 In the background
* The analysis of a sheet starts when YAFC solves the sheet: for every sheet with the mode on when a project is opened, then for the edited sheet. Each analysis keeps up to two CPU cores busy, one per stage: Stage A usually for one to a few seconds, Stage B for 20–30 s on the sample sheet. It goes on when the player switches to another page, and its results stay with the sheet.
* An edit that changes the problem cancels the running analysis, and a new one starts after the next solve. Other changes, such as showing a scenario, leave it running.
* Unbalanced scenarios that Stage B meets are ranked like the candidates of Stage A: a worse slowdown becomes the witness, unless there is a stall.
* Numerical safety: the status of YAFC's normal LP is never used to classify a scenario (its relaxed tolerance accepts some unbalanced scenarios). A failed LP is retried and otherwise "unknown", never "balanced". Every LP has an iteration limit as a guard against a stalled solver (GLOP once stalled for minutes on one LP).

## 7. Design decisions and alternatives

Decisions:
* **Fixed building counts are upper limits** in this mode (§5). With the equality the mode would report an unbalanced scenario on every sheet with a fixed row that feeds a chest. Edge case not modelled: a nuclear reactor burns fuel whether or not its heat is used.
* **No tolerance, a threshold relative to the amounts** (§4.5). An earlier version had tolerances per type in Preferences (1 item, 100 fluid units, 100 MJ per hour), summed with weights. They were removed: the imbalances below them were not rounding errors but the same flaws, scaled with the requested amounts; the weight of fluids made a surplus look smaller when the sheet could turn it into a fluid; and a fixed threshold fails at large scales (at 1000 times the amounts of a sample sheet, a threshold of $10^{-6}$ items per hour reported rounding errors as imbalances, and the search took 320 s instead of 22 s).
* **Scaled LPs.** The LPs of the analysis solve for rates scaled so that the amounts add up to 100 per second. GLOP's tolerances are absolute: with tiny amounts it reported a real imbalance as 0.
* **Classification by the phase-1 LP**, not by the normal LP's status (relaxed tolerance) and not by a single penalty LP (min cost + large penalty × imbalance). The penalty LP was faster but reported 1–2 false imbalances near the tolerance.
* **The scenario view only on request**, never automatic (§4.3).

Alternatives considered and rejected:
* **Enumerating scenarios**, or grouping heuristics: 2^N scenarios; heuristics miss rare unbalanced scenarios of several chests.
* **Splitting the chests into independent groups:** correct, but by-products such as ash (burnt fuel), coke and hydrogen couple almost everything; the sample sheet is one group. The single-chest bound of §6.1 is the extreme, always valid form of such a split.
* **Proving that the found building counts suffice for every scenario** (a MILP like the one of §10.9, with the worst cases as limits, iterated as column-and-constraint generation): neither a witness nor a proof in 30–60 s on the sample sheet. The smallest robust set of buildings has the same subproblem.
* **Additive capacities** (the sum of the single-chest plans, sufficient by construction): 3434 buildings against 1990 for the worst cases found. Too loose to show.
* **Exact worst cases** by a strong-duality MILP, a KKT/big-M formulation, multiparametric LP or Benders decomposition: unbounded prices bring back big-M constants, Pyanodons coefficients (0.003 to 4000) make big-M badly conditioned, the number of regions grows exponentially, and Benders cuts are invalid when maximising over scenarios.
* **Random scenarios after the search:** 500 never improved a maximum on the sample sheet; not used.
* **Letting the player tag sinks and recyclers:** unnecessary, because the question is whether *any* balance exists.

## 8. Implementation and complexity

The mode is off by default and isolated: the analysis lives in a new folder, `Yafc.Model/Model/RangeAnalysis/`, and its UI mostly in `ProductionTableView`. No new dependency. In total about 4000 lines of production code (including documentation comments) and 1300 lines of tests; with the follow-up proposal, about 5100 and 1900.

The PRs can stop at any point: PR 2 alone is useful (search for unbalanced scenarios, without worst cases), PR 2b tells stalls from slowdowns, PR 3 adds the worst cases, and the follow-up is optional.

| PR | Content |
|---|---|
| 1 | `ProductionTable.Solve` split into building a `SolverModel`, solving it and applying the solution; no behaviour change |
| 2 | the mode, minimums, Stage A, the banner, the scenario view |
| 2b | stalls and slowdowns: the stall search, the worst slowdown and its share, their texts and links in the banner |
| 3 | Stage B, worst cases in the sheet, the cheapest description of an imbalance, scroll anchoring |

Changes outside the new folder: `ProductionTable` (the mode, the shown scenario, the chest rows of the LP), `ProductionTableContent` (`amountMin`; the amounts of a row at any rate), `SolverModel` (PR 1), `ProductionTableView` (banner, chests, `^max`, scroll anchoring), `ProductionLinkSummaryScreen`, `DropDownPanel` (a fix: a text edit is kept when its menu closes) and the English locale. PR 1 is useful on its own: the LP of a sheet becomes plain data that other analyses can reuse, and the solve gets its first unit tests.

## 9. Questions for maintainers
1. Is a per-sheet toggle right, or should the mode be a page type?
2. PR 1 is a standalone refactor. Is it welcome as the first PR?
3. Any objection to the new saved property (§10.6)?
4. Is the scenario view acceptable: a sheet solved for a scenario that is not saved and not in the undo history, switched by the banner's buttons?
5. Is "No stall; no slowdown found, not proven" acceptable for the sheets that the single chests do not decide (mostly sheets with fixed rows), until a full proof (§10.9) is proposed?
6. Is a fixed building count as an upper limit in this mode acceptable, while the normal mode keeps the equality?

## 10. Details

### 10.1 User interface
* **Statuses** (banner and the tooltip of the magnifier): "Analysing…"; "Analysing: each chest alone…" (the N + 1 LPs); "Stall found"; "Slowdown found"; "All scenarios balance: proven"; "No stall; no slowdown found, not proven" (tooltip: "No scenario stalls, and this is proven. No slowdown was found, but checking each chest alone does not prove that every combination of full chests runs at full speed."); "No unbalanced scenario found; not proven" if a cone LP failed; "Analysis failed: ⟨message⟩". The banner appends the sizing progress: "Worst cases: N scenarios analysed, still searching…" / "Worst cases: N scenarios analysed."
* **Magnifier color:** faint when off, neutral while running or not proven, green when proven, red for an unbalanced scenario or a failure.
* **Banner texts.** In the base scenario: "With all chests requesting, the factory stalls." or "... slows down: at an equal split, each desired product gets ⟨share⟩ of its amount." (red for a stall, orange for a slowdown: the base scenario itself is unbalanced; a help icon explains the equal split), then a row for each link: "With some chests full, the factory stalls." with *Show the stall scenario*. Base scenario balanced: "The base scenario is balanced, but with some chests full, the factory stalls." or "... slows down." (yellow, *Show the stall scenario* / *Show the slowdown scenario*). In a scenario: "This scenario stalls, so worst cases skip it." (red) or "This scenario slows down, so worst cases skip it: at an equal split, ..." (orange), "This scenario cannot be balanced, so worst cases skip it." (red) while the kind is unknown; the tooltip adds that the sheet leaves the links of the banner unbalanced to show a plan, so the numbers of the scenario may be above the worst cases; "This scenario is balanced, but with some chests full, the factory stalls." (yellow); "This scenario is balanced. No other unbalanced scenario was found." (grey while the analysis runs, then green if proven, else yellow). Each scenario view has *Back to base scenario*. The banner never lists chests; the tooltip of the text lists "Full chests: …", "Not produced: …" or "Slowest: …" (the goals that cannot get 1 percentage point more while the others keep the share), and each unbalanced link, "⟨good⟩: a surplus of X that nothing can consume" or "⟨good⟩: a shortage of X that nothing can supply". The tooltip of the chest of a product that is not produced says so too. After an edit that changes the problem the banner shows "Analysing…" at once.
* **Describing an imbalance.** Among the descriptions of the witness with the smallest imbalance, the banner names the cheapest goods by YAFC's cost analysis. (The existing infeasibility diagnostics also weigh the goods by their cost, but the other way round: they divide the imbalance by the cost, so they prefer to name expensive goods.) A requesting chest is named only if nothing else can carry the imbalance, because "a chest does not get its amount" describes every unbalanced scenario. If the sheet can turn the surplus into another good, the banner may name that good; this is correct (the factory runs if that much of it is voided), and a help icon explains it.
* **Chest menu.** *Show with this chest full* / *Show with this chest requesting* starts from the shown scenario, or from the base scenario; without full chests the sheet returns to the base scenario. *Show alone* is offered when at least one other chest can be full. Chests with Min = Max have neither (they do not change between scenarios). The amount box accepts `a..b`, `a-b` and `a–b`.
* **Chests in a scenario view:** a full chest is grey and its tooltip says "The chest is full in the scenario shown: Min instead of Max"; a chest whose link is unbalanced is red.
* **Solve of a unbalanced scenario.** The normal solve allows the imbalances of the banner, each larger by a margin: the threshold or 1e-5 of the link's production plus consumption, whichever is larger. With exactly the smallest imbalance, the solve has only solutions on the edge of its bounds, and its rounding errors can leave it without any; then YAFC's infeasibility diagnostics ignore the recipe costs. The marked links show the imbalance of the banner.
* **History:** the viewed scenarios (at most 10, the latest first) are kept in memory; after an edit of a chest, the shown and the viewed scenarios keep their full chests with the new amounts; a chest that was removed or became a fixed target (Min = Max) is no longer full, and a scenario without full chests is the base scenario.
* **`^max` details.** The worst case is a second line under the number, written `^` because the default font has no arrows: light grey when it equals the number above it, dark grey when it is larger, with "…" while the search runs. In the base scenario it is at least the shown amount (the base scenario is one of the analysed scenarios). Unbalanced scenarios have no plan to size, so the worst cases leave them out; while an unbalanced scenario is reported, the tooltip says so. When clicked, it stays at its place on the screen while the sheet switches to the scenario. Its tooltip gives the number of analysed scenarios, says that a rare scenario might need more and, for a total, that it is the largest total in one scenario. The accumulators of solar panels and lightning attractors (the only quantity that is not linear in the recipe rates) get the count at the row's worst-case building count. The link summary shows the worst case of the link.
* **Electricity and fuel** are ordinary goods in YAFC, made by ordinary generator rows, so they get worst cases like any other good; a linked electricity is an ordinary intermediate good. Generators follow the demand like any other recipe, so electricity takes part in an imbalance only through other goods: a fuel that is a by-product and must be burnt, or a fuel that comes only from a line whose chest is full.
* **Built building count.** YAFC lets the player enter how many buildings of a row are built, and warns when the plan needs more ("This recipe requires more buildings than are currently built."). In this mode the warning compares the built count with the worst case.
* **Goods with a flow of 0.** YAFC's flow calculation drops goods of a nested table whose users outside the table are idle; in this mode goods with a flow of exactly 0 are kept, so they do not disappear exactly when they matter. Summaries and collapsed tables list goods whose shown amount is 0 when some scenario uses them.
* **Scroll anchoring.** Showing a scenario adds or removes the banner, and the analysis changes the heights of rows. The view keeps the clicked worst case, otherwise the first visible row, at the same place on the screen after each new layout, like web browsers do; at the top of the sheet nothing moves. This applies to every production sheet.
* **Reported imbalances.** The banner lists the links whose imbalance is above the threshold (the others carry rounding errors), or the largest one if the imbalance is spread over links that are each below it. The description of an imbalance may move at most half the threshold to cheaper goods.

### 10.2 Formulation
* Rows: `Match` (=), `AllowOverProduction` (≥), `AllowOverConsumption` (≤); links without both a producer and a consumer are free and dropped. Chest rows are always present, also with the amount 0: the normal solve drops a link without consumers when its amount is 0, which would let a stopped line keep producing into nowhere and hide exactly these imbalances. The scenario view keeps them too. Fixed rows: $0 \le r_m \le f_m$ in this mode. A scenario $z \in \{0,1\}^N$ gives the chest amounts $y_i = \text{Min}_i + z_i\Delta_i$, $\Delta_i = \text{Max}_i - \text{Min}_i$.
* **Sheets that are not homogeneous** (Min > 0, fixed rows, constant links in nested tables, desired ingredients) use a *homogeneous copy* of the LP: chest rows get the amount $\Delta_i e_i$, every other row 0 (same senses), fixed columns are removed. With $r_0$ a phase-1 solution of the real model with all chests full and $r_i$ of the copy for chest $i$ alone, $r_0 + \sum_{i\in S} r_i$ is a plan for every scenario $S$ (removed columns stay at their value in $r_0$), so $\max_z \Phi \le \rho_0 + \sum_i \rho_i$, with $\rho$ the imbalance of each explicit solution, computed directly after the solution is clipped to the bounds of its columns ($0 \le r \le f$).

### 10.3 Stage A, step by step
1. Stalls: one cone LP per goal, a chest alone (all other chests full) or, for another goal, all chests full. Every goal that stalls there is simplified in one pass (a full chest with Min > 0 is open in the cone either way, so it is switched without an LP; the chests that the best stall so far keeps full are tried first, and the pass stops when it keeps as many full). The stall with the fewest full chests is the witness, described with every goal that stalls in it. The cone LPs use the primal simplex: on a sample sheet the dual one ran into the iteration limit on two of them.
2. Proof: "all chests full" ($r_0$, $\rho_0$) and each chest alone in the homogeneous copy ($r_i$, $\rho_i$; on a homogeneous sheet these are the cone LPs of step 1): $\rho_0 + \sum_i \rho_i \le \theta$ proves that every scenario balances.
3. Slowdowns: the viewed scenarios, the base scenario, all chests full and, on a sheet that is not homogeneous, each chest alone are evaluated by the phase-1 LP; for each unbalanced one, the share LP gives $\lambda^*$. The lowest share (an earlier candidate wins a tie) is the witness, otherwise the result is not proven.
4. Slowdown simplification: in a fixed order, each full chest is switched to requesting if the scenario stays unbalanced and its share is at most the witness's share plus $10^{-6}$; a lower share becomes the witness's share. Neither Φ nor the share is monotonic in the set of full chests, so the passes repeat until nothing changes. Then no single full chest can be switched back without making the slowdown milder, although a smaller witness may exist.
5. The slowest goals: one more LP fixes the share at $\lambda^*$ and lets every goal gain up to 1 percentage point; the goals that gain less than half of it limit $\lambda^*$.
6. Progress: each simpler stall, and the worst slowdown before its simplification, is passed to the banner after 2 s (§4.2).
7. Ranking: after these steps, unless a scenario stalls or the result is proven, the thread of Stage A takes the unbalanced scenarios that Stage B meets, as they come. Each gets the share LP; a lower share than the witness's (beyond $10^{-6}$), or any unbalanced scenario of a result that is not proven, is simplified as in step 4, described as in step 5 and published as the new witness. Without the proof that nothing stalls (a cone LP failed), such a scenario may turn out to stall; then the ranking stops.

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
* "Proven" comes only from explicit solutions whose imbalance is computed directly (§6.1, exact up to rounding).

### 10.6 Data
* The code calls the feature by the name of its method, *range analysis* (`rangeAnalysisEnabled`, `RangeAnalysis`, locale keys `range-analysis-*`); only the UI says "Output chest mode".
* Saved: `ProductionLink.amountMin` (`float?`, null = 0; ignored with the mode off, kept in the file). Files without it load as before; older versions of YAFC skip it when they load a file (with a log entry) and drop it when they save it.
* Not saved and not in the undo history: the mode (`ProductionTable.rangeAnalysisEnabled`, off after loading), the shown scenario, the history of viewed scenarios.

### 10.7 Tests
Unit tests with synthetic Lua data and hand-built models compare Stage A and Stage B with brute force over all scenarios on random sheets, homogeneous and general (Min > 0, constant links, fixed rows). Hand-built sheets cover typical imbalances, the threshold at scales from $10^{-12}$ to $10^{9}$, the witness, the scenario view, cancellation and saving. The descriptions of the PRs list the tests.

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

Before the implementation, a Python prototype checked the mathematics on random layered networks: the simple scenarios alone right for 98.4% of the rows and the Jacobian search for 99.0% (48 of 60 networks fully right, about 118 solves). Its timings do not carry over to real sheets, whose by-products couple almost all rows.

### 10.9 Future work: a full proof for every sheet
Not part of this proposal; it was implemented and measured, and would be a separate pull request. By LP duality, the imbalance of a scenario equals the value of the best *certificate*: a price for each link such that no recipe gains value, valued at the link amounts. Only the chest terms of that value depend on the scenario, so a mixed-integer program (MILP) with one yes/no variable per chest searches all scenarios at once: the flexibility test of chemical process design (Halemane & Grossmann 1983; Swaney & Grossmann 1985) in its duality-based form (Zhang, Grossmann & Lima 2016), with the products of prices and chest variables linearised exactly (McCormick 1976). Plain, it did not finish in 60 s on the sample sheet; tight bounds of the chests' prices from 2N small LPs (optimisation-based bound tightening, Gleixner et al. 2017) proved the 49-chest variant in 0.003 s, and the MILP agreed with brute force on all tested networks. Open points: SCIP is native code, so a crash would take YAFC down; its tolerances limit the smallest imbalance that it can prove absent; and it needs a time budget, after which the status is not proven.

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
