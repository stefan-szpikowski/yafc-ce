# [Feature Design] Output chest mode: find deadlocks and worst-case sizes when output chests fill up

**Status:** a working implementation exists in a fork, as three stacked pull requests, not yet submitted: PR 1 (a refactor of the solve, no behaviour change), PR 2 (the mode and the deadlock search), PR 3 (the worst cases). The design, the scope and the split into PRs are open to discussion, and parts can be left out (§8). A follow-up proposal, *Full-load speed* (not yet published), builds on this one.

**Target:** YAFC-CE, projects `Yafc.Model` and `Yafc`. No new dependency: the MILP solver SCIP is part of the Google OR-Tools package that YAFC already uses.

**Mathematics:** explained step by step, for readers without a background in optimisation, in the companion document [*Output chest mode: the mathematics explained*](OutputChestModeMathExplained.md).

## 1. Summary

YAFC plans a factory for one situation: every desired product is made at exactly its requested rate, all the time. Real factories, and malls in particular, do not run like that. Each product goes into an output chest, and when a chest is full, its production line stops while the rest of the factory keeps running. With many by-products, as in overhaul mods like Pyanodons, this matters: a stopped line no longer consumes the by-products of shared processes (tar, slag, ash, ...), or no longer supplies an intermediate product that another line needs. The factory then jams or starves, although its YAFC sheet is perfectly balanced.

This proposal adds an optional, per-sheet **Output chest mode**. When the player switches it on:

* each desired product is an *output chest*, which is either **requesting** (it gets its amount, as today) or **full** (it gets its *minimum*, 0 by default);
* in the background, YAFC checks **every combination of full and requesting chests** (a *scenario*) for a **deadlock**: a scenario that the sheet cannot balance, because a by-product has nowhere to go or an ingredient has no source. A deadlock is reported with a short example that the sheet shows on request; otherwise YAFC usually *proves* that there is none, typically within a second;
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
| deadlock | a scenario whose imbalance is above the deadlock tolerance (by default 1 item per hour) |
| witness | the deadlocked scenario that the banner shows as the example |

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
* Honest answers: a reported deadlock is real; "proven" appears only with a proof; worst cases say "found" and come with the scenario that produced them.
* Works on large sheets (hundreds of rows, dozens of chests), in the background, without blocking the UI.

Non-goals:
* Time and logistics: buffer sizes, start-up, belt and inserter throughput, circuit logic, how the game shares resources between lines. The analysis is steady-state, like the rest of YAFC.
* Ranges for desired ingredients and for rows with a fixed building count. Desired ingredients stay fixed; a fixed building count becomes an upper limit in this mode (§5).
* Worst cases proven optimal, or a proof of "no deadlock" for every sheet: both problems are intractable in general (§6). The common case is proven at once; otherwise the player gets a proven bound.

## 4. What the player sees

### 4.1 Switching the mode on
A small magnifier button in the left corner of the column headers (left of "Recipe") switches the mode for the sheet. It is off by default, saved with the sheet and undoable. Its color shows the result (green: no deadlock, proven; red: deadlock found), and its tooltip explains the mode and gives the status.

Switching on keeps all amounts: each desired product becomes a chest with Min 0 and Max = its amount, shown as the range `min–max`. Its menu gets a **Minimum** field, the amount when the chest is full (Min = Max is a fixed target that never stops), and the amount box also accepts a range such as `0.5..2` (0 ≤ Min ≤ Max is enforced). Switching off restores today's view exactly; the minimums stay in the file for the next time.

### 4.2 The banner
In this mode a one-line banner above the sheet reports the result. Its color depends on the scenario that the sheet shows (normally the base scenario):

| Color | Meaning | Button |
|---|---|---|
| light yellow | base scenario: the analysis runs, or no deadlock was found but there is no proof | |
| light green | base scenario: no deadlock, proven | |
| orange | the shown scenario is balanced, but another scenario deadlocks | show that scenario |
| red | the shown scenario deadlocks; in the base scenario also a failed analysis | back to the base scenario (in a scenario view) |
| green | scenario view: the shown scenario is balanced and no other deadlock was found, proven or not (for example after the player fixed it) | back to the base scenario |

For example: *"The base scenario is balanced, but another scenario deadlocks. With some chests full, the factory cannot be balanced."* with the button *Show the failing scenario*. Its tooltip lists the full chests of the witness and the links that it cannot balance, such as *"Tar: a surplus of 0.014/s that nothing can consume"*. Without a deadlock the banner shows the status of the deadlock search and the progress of the worst-case search.

The witness is simplified before it is shown, so that it has few full chests (3 of 49 on the sample sheet) and looks like the sheet that the player knows. The banner names the goods that most likely cause the imbalance (§10.1).

### 4.3 Looking at a scenario
*Show the failing scenario* shows the sheet in that scenario: the full chests get their minimum and are drawn grey, the unbalanced links are marked like the existing infeasibility diagnostics (red, with the deadlock warnings), and the surplus appears among the extra products. The scenario is applied in memory only: it is not saved and not recorded in the undo history. The sheet never switches by itself, because a view that changes without an edit is confusing, and because the player must be able to look at the result of a fix.

The menu of a chest (unless its target is fixed) has *Show with this chest full* / *Show with this chest requesting*, which switches this chest in the shown scenario, and *Show alone*, which shows the scenario in which only this chest requests.

An edit never switches the view, also an edit of a chest: the same chests stay full, with their new amounts. After an edit the analysis runs again, and the banner keeps the previous result, marked "(updating…)". The last 10 scenarios that the player viewed are checked first, so the banner stays with a scenario that the player knows while it still deadlocks. When the player has fixed the shown scenario, the sheet stays on it and the banner turns green (or orange, if another scenario still deadlocks).

### 4.4 Worst cases
```
 Recipe          Buildings   Ingredients           Products
 Iron plate        6.0       [iron ore 12/s]       [iron plate 12/s]
                  ^7.2        ^14.4                 ^14.4
 Tar void          0         [tar 0/s]
                  ^3          ^1.8
```
Under every building count, every amount of a row's ingredients, products and fuel, and every flow of the summaries (inputs, extra products, electricity) and of collapsed nested tables, the sheet shows the worst case found as `^max`. A click on it shows the scenario that needs it. Goods that the shown scenario does not use (`tar 0` above) are listed when some scenario uses them.

The worst case of a summary, for example the iron ore that the whole sheet consumes, is the largest total that occurs in a single scenario. It can be less than the sum of the rows' worst cases, because the rows reach their worst cases in different scenarios. Scenarios that deadlock are not included, so while the banner reports a deadlock, the worst cases cover only the balanced scenarios, and the deadlock should be fixed first.

The nominal values are the plan of the base scenario, the same plan as with the mode off. The intended use: the player designs for the nominal values and adds capacity where a worst case is higher, or changes the design (a void, a sink, another recipe) where the worst case comes from a by-product that loses its consumer.

### 4.5 Deadlock tolerance
Three settings in Preferences say how large an imbalance must be to count as a deadlock: **items** (default 1 per hour), **fluids** (100 units per hour) and **energy** (electricity and heat, 100 MJ per hour). Fluids flow in hundreds of units per second and energy in megawatts, so their defaults are larger: 100 MJ per hour is under 30 kW, less than a single solar panel delivers. The tolerance keeps the player from being stopped by imbalances that do not matter in practice: less than an item per hour can be handled by hand or by a small buffer. On the sample sheet about 9% of the scenarios that the worst-case search visits have such an imbalance (0.006 to 0.9 items per hour), besides its real deadlocks (up to about 31 items per hour). The tolerance is not a performance device.

## 5. What is computed

The mathematics behind this section and the next one is explained in the companion document.

**The model.** YAFC already turns a sheet into a linear program (LP): one variable per recipe row (its recipes per second), one constraint per link (production minus consumption equals the amount, or is at least / at most the amount for links that allow over-production / over-consumption), and the cheapest plan by YAFC's costs. The analysis uses exactly this LP (after PR 1 a `SolverModel`, from which the analysis takes its own copy, `RangeModel`), with one change: **a row with a fixed building count is an upper limit**, 0 ≤ rate ≤ fixed rate. A fixed building count describes machines that the factory has; in a scenario that does not need their output, they stand still instead of running at full speed. With the equality, every sheet with a fixed row that feeds a chest would deadlock when all chests are full. With the mode off the equality stays.

**Scenarios.** In a scenario each chest is full (its amount is Min) or requesting (exactly Max). A deadlock therefore means "the requesting chests cannot be served at their full rates while the other chests are full". The model does not describe what the factory physically does then (a line halts); it tells the player that the design has such a scenario.

**Imbalance and deadlock.** The imbalance Φ of a scenario is the smallest total amount that the factory cannot balance: an LP may leave links unbalanced and minimises the total (the "phase 1" of the simplex method). Each link counts relative to the tolerance θ of its type:

$$\Phi(z)=\min\ \sum_\ell w_\ell\,(s^+_\ell+s^-_\ell)\quad\text{such that}\quad A r - s^+ + s^- = b(z),\ r\ge 0,\ s^\pm\ge 0,\qquad w_\ell=\theta_\text{item}/\theta_\ell ,$$

where $r$ are the recipe rates, $A$ the link coefficients of the recipes, $b(z)$ the link amounts in scenario $z$, and $s^\pm$ the surplus and shortage of each link (with the senses of one-sided links and the limits of fixed rows). A scenario **deadlocks** when $\Phi > \theta_\text{item}$, that is, when the imbalances, each divided by its tolerance, add up to more than 1. A scenario with a small imbalance ($0 < \Phi \le \theta_\text{item}$) is not a deadlock, and its plan counts for the worst cases like any other.

**Why full and requesting are enough.** Φ is a convex function of the chest amounts (the optimal value of an LP is convex in its right-hand side). Its largest value over all amounts in between (half-full chests, machines at 37%, time-sharing between scenarios) is therefore at a corner, where each chest is full or requesting. Likewise, machine counts that cover the corners also cover every mix of them. For a system without tolerance this is Rohn's theorem on strong solvability: a linear system with interval right-hand sides is solvable for every right-hand side if it is solvable at the corners (Rohn 1981). One caveat: the *cheapest* plan at a point in between can use a recipe that no corner uses. The sizing still suffices, but the sheet for that point would show a row that the analysis reported as 0 (rare: once in 34 random networks of the prototype).

**What is reported.**
* Deadlock search: "Deadlock found" with a witness, "No deadlock: proven", or "No deadlock found; not proven" with the proven bound "the imbalance of every scenario is at most K × the tolerance".
* Worst case of a row: its largest rate (shown as buildings) in YAFC's cheapest plan over the analysed scenarios, with the scenario that produced it; flows likewise. Deadlocked scenarios do not count for the worst cases.
* Nominal values: the base scenario, solved exactly like the normal solve, so the numbers match the mode off (except fixed rows, which may run below their count).

## 6. How it works

Both parts run in the background, in parallel, on their own copy of the LP (`RangeModel`).

### 6.1 Deadlock search (Stage A)
Whether a scenario can be balanced does not depend on costs, so this part ignores them.

**The key idea: single chests bound all combinations.** Call a sheet *homogeneous* when its only targets are the chests (every Min is 0, no fixed rows, no other constant amounts); the sample sheet is one. Then plans can be scaled and added: a plan that serves chest A alone plus a plan that serves chest B alone serves both chests, with at most the sum of their imbalances. With $\Phi_i$ the imbalance of the scenario "only chest $i$ requests":

$$\max_i \Phi_i\ \le\ \max_{\text{scenarios}} \Phi\ \le\ \sum_i \Phi_i .$$

So N + 1 ordinary LPs of the sheet (each chest alone, and all chests full, which is trivially balanced on a homogeneous sheet but needed on the others) usually decide:
* if a single chest deadlocks ($\Phi_i > \theta$), that scenario is the witness;
* if the sum is within the tolerance ($\sum_i \Phi_i \le \theta$), no scenario deadlocks: **proven**. This proof does not depend on solver tolerances, because the summed plans are explicit and their imbalance is computed directly.

On a homogeneous sheet without a tolerance, a deadlock would exist exactly when a single chest deadlocks; combinations matter only because many small imbalances can add up above the tolerance. In practice this test usually decides: on the sample sheet it finds the deadlock, and once the deadlock is fixed, it proves the whole sheet in under half a second. Sheets that are not homogeneous use a variant of the same argument (§10.2).

**Otherwise, a mixed-integer program (MILP).** In general, deciding whether any scenario deadlocks is NP-hard: it asks for the worst optimal value of an LP whose right-hand sides lie in intervals (Gabrel, Murat & Remli 2010; Hladík 2018). The single-chest bound and the MILP below make it fast on real sheets, not on every sheet. By LP duality, the imbalance of a scenario equals the value of the best *certificate*: a price for each link such that no recipe gains value, valued at the link amounts. Only the chest terms of that value depend on the scenario, so a MILP with one yes/no variable per chest searches all scenarios at once. This is the flexibility test of chemical process design (Halemane & Grossmann 1983; Swaney & Grossmann 1985) in its duality-based MILP form (Zhang, Grossmann & Lima 2016). Plain, this MILP is weak on real sheets (it did not finish in 60 s on the sample sheet). Tight bounds of the chests' prices, from 2N small LPs (optimisation-based bound tightening, Gleixner et al. 2017), make it practical: chests that can never add an imbalance drop out, and the rest get strong bounds. SCIP stops at the first deadlock, or proves that there is none (60 s budget; when it runs out, the status gives the proven bound). A deadlock that SCIP finds is confirmed by the phase-1 LP; its proof that there is none holds within SCIP's numerical tolerances, unlike the single-chest proof.

**The witness is simplified** before it is shown: each full chest in turn is switched back to requesting if the scenario still deadlocks, until no full chest can be switched back.

### 6.2 Worst-case search (Stage B)
The largest rate of a row in the *cheapest* plan over all scenarios is a problem on two levels (the cheapest plan inside, the worst scenario outside), with no shortcut like the single-chest bound: the cheapest plans of single chests do not add up to the cheapest plan of a scenario. So Stage B is an *anytime* search. It evaluates many scenarios, keeps for every row and flow the largest value with its scenario, and publishes the results while it runs; hence "worst case found".

A scenario is evaluated by YAFC's normal LP; if the imbalance of its solution, computed directly, is within the tolerance, that is the plan (about 1 ms). Otherwise a phase-1 LP measures Φ: a deadlock is reported and does not count for the worst cases, and a small imbalance is sized by the cheapest plan with that imbalance.

The order of the scenarios:
1. the base scenario, then the scenarios that the player viewed, so the first published worst cases already cover the scenario on the screen;
2. all *simple* scenarios: at most two chests changed from "all requesting" or from "all full" (about 2450 for 49 chests);
3. a **Jacobian-guided search**: from the scenario that produced a row's largest value, each chest is moved by 1% of its range to see in which direction every row grows; for each row the search jumps to the scenario in which every chest moves the way that increases that row, and it repeats from every scenario that raised a maximum.

On random networks the search found the true maximum for 99% of the rows. On chest subsets of the sample sheet without deadlocks it matched a full enumeration, and its Jacobian phase raised 120 rows above the simple scenarios. Stage B takes about 20 s on the sample sheet without deadlocks (about 8500 scenarios) and 50 s with them.

The worst cases come from different scenarios, so their sum (1990 buildings on the sample sheet without deadlocks) is larger than the plan of the base scenario (1432). "The smallest set of buildings that suffices in every scenario" is a different, robust design problem; its exact methods were tried and are far too slow (§7).

### 6.3 In the background
* The analysis of a sheet starts when YAFC solves the sheet: for every sheet with the mode on when a project is opened, then for the edited sheet. Each analysis keeps up to two CPU cores busy, one per stage: Stage A usually for a few seconds (at most about a minute), Stage B for 20–50 s on the sample sheet. It goes on when the player switches to another page, and its results stay with the sheet.
* An edit that changes the problem cancels the running analysis, and a new one starts after the next solve. Other changes, such as showing a scenario, leave it running.
* A deadlock that Stage B meets is reported if Stage A found none, and it stops the MILP of Stage A.
* Numerical safety: the status of YAFC's normal LP is never used to classify a scenario (its relaxed tolerance accepts some deadlocked scenarios). A failed LP is retried and otherwise "unknown", never "no deadlock". Every LP has an iteration limit as a guard against a stalled solver (GLOP once stalled for minutes on one LP).

## 7. Design decisions and alternatives

Decisions:
* **Fixed building counts are upper limits** in this mode (§5). With the equality the mode would report a deadlock on every sheet with a fixed row that feeds a chest. Edge case not modelled: a nuclear reactor burns fuel whether or not its heat is used.
* **Tolerances per type, summed.** A scenario deadlocks when the *sum* of its imbalances, each divided by its tolerance, is above 1, not only when a single link exceeds its tolerance, so an imbalance spread over many links is not missed. The weights are relative ($\theta_\text{item}/\theta_\ell$, so item links keep the weight 1); the equivalent form "weights $1/\theta_\ell$, threshold 1" multiplies all rows by 3600, which GLOP handles badly (failed LPs and missed deadlocks in the benchmark).
* **Classification by the phase-1 LP**, not by the normal LP's status (relaxed tolerance) and not by a single penalty LP (min cost + large penalty × imbalance). The penalty LP was faster but reported 1–2 false deadlocks near the tolerance.
* **The scenario view only on request**, never automatic (§4.3).

Alternatives considered and rejected:
* **Enumerating scenarios**, or grouping heuristics: 2^N scenarios; heuristics miss rare multi-chest deadlocks.
* **Splitting the chests into independent groups:** correct, but by-products such as ash (burnt fuel), coke and hydrogen couple almost everything; the sample sheet is one group. The single-chest bound of §6.1 is the extreme, always valid form of such a split.
* **The plain MILP alone**, or **row scaling** to speed it up: too slow on real sheets, and scaling produced false witnesses (the effective threshold fell below SCIP's tolerance).
* **Proving that the found building counts suffice for every scenario** (the MILP with the worst cases as limits, iterated as column-and-constraint generation): neither a witness nor a proof in 30–60 s on the sample sheet. The smallest robust set of buildings has the same subproblem.
* **Additive capacities** (the sum of the single-chest plans, sufficient by construction): 3434 buildings against 1990 for the worst cases found. Too loose to show.
* **Exact worst cases** by a strong-duality MILP, a KKT/big-M formulation, multiparametric LP or Benders decomposition: unbounded prices bring back big-M constants, Pyanodons coefficients (0.003 to 4000) make big-M badly conditioned, the number of regions grows exponentially, and Benders cuts are invalid when maximising over scenarios.
* **Random scenarios after the search:** 500 never improved a maximum on the sample sheet; not used.
* **Letting the player tag sinks and recyclers:** unnecessary, because the question is whether *any* balance exists.

## 8. Implementation and complexity

The mode is off by default and isolated: the analysis lives in a new folder, `Yafc.Model/Model/RangeAnalysis/`, and its UI mostly in `ProductionTableView`. No new dependency. In total about 4000 lines of production code (including documentation comments) and 1300 lines of tests; with the follow-up proposal, about 5100 and 1900.

The PRs can stop at any point: PR 2 alone is useful (deadlock search, without worst cases), PR 3 adds the worst cases, and the follow-up is optional.

| PR | Content |
|---|---|
| 1 | `ProductionTable.Solve` split into building a `SolverModel`, solving it and applying the solution; no behaviour change |
| 2 | the mode, minimums, tolerances, Stage A, the banner, the scenario view |
| 3 | Stage B, worst cases in the sheet, the cheapest deadlock description, scroll anchoring |

Changes outside the new folder: `ProductionTable` (the mode, the shown scenario, the chest rows of the LP), `ProductionTableContent` (`amountMin`; the amounts of a row at any rate), `Project` (three tolerances), `SolverModel` (PR 1), `ProductionTableView` (banner, chests, `^max`, scroll anchoring), `PreferencesScreen`, `ProductionLinkSummaryScreen`, `DropDownPanel` (a fix: a text edit is kept when its menu closes) and the English locale. PR 1 is useful on its own: the LP of a sheet becomes plain data that other analyses can reuse, and the solve gets its first unit tests.

## 9. Questions for maintainers
1. Can someone confirm SCIP and `InterruptSolve` on macOS? The native libraries of `Google.OrTools.runtime.osx-*` contain SCIP; Linux is tested and Windows is covered by the CI test. Without SCIP the common case is still proven (§6.1).
2. Is a per-sheet toggle right, or should the mode be a page type?
3. PR 1 is a standalone refactor. Is it welcome as the first PR?
4. Any objection to the new saved properties (§10.6)?
5. Is the scenario view acceptable: a sheet solved for a scenario that is not saved and not in the undo history, switched by the banner's buttons?
6. Is "No deadlock found; not proven, the imbalance is at most K × the tolerance" acceptable for sheets that the single-chest bound and the MILP do not decide in time?
7. Is a fixed building count as an upper limit in this mode acceptable, while the normal mode keeps the equality?

## 10. Details

### 10.1 User interface
* **Statuses** (banner and the tooltip of the magnifier): "Analysing…"; "Analysing: each chest alone…" (the N + 1 LPs); "Analysing: all combinations…" (the MILP, "up to a minute on large sheets"); "Deadlock found"; "No deadlock: proven"; "No deadlock found; not proven" (tooltip: "In every combination of chests the imbalance is at most K times the deadlock tolerance, but the full proof did not finish", or without K if no bound is known); "Analysis failed: ⟨message⟩". If SCIP is not available, the tooltip says that the full proof cannot run. The banner appends the sizing progress: "Worst cases: N scenarios analysed, still searching…" / "Worst cases: N scenarios analysed."
* **Magnifier color:** faint when off, neutral while running or not proven, green when proven, red for a deadlock or a failure.
* **Banner texts.** Base scenario: "With all chests requesting, the factory cannot be balanced." (red, the base scenario itself deadlocks) or "The base scenario is balanced, but another scenario deadlocks. With some chests full, the factory cannot be balanced." (orange, *Show the failing scenario*). In a scenario: "This scenario deadlocks, so worst cases skip it." (red; its tooltip adds that the sheet leaves the links of the banner unbalanced to show a plan, so the numbers of this scenario may be above the worst cases); "This scenario is balanced now, but another scenario deadlocks." (orange, *Show the failing scenario*); "This scenario is balanced now. No other deadlock was found." (green). Each scenario view has *Back to base scenario*. The tooltip of the text lists "Full chests: …" and each unbalanced link, "⟨good⟩: a surplus of X that nothing can consume" or "⟨good⟩: a shortage of X that nothing can supply".
* **Describing a deadlock.** Among the descriptions of the witness with the smallest imbalance, the banner names the cheapest goods by YAFC's cost analysis. (The existing infeasibility diagnostics also weigh the goods by their cost, but the other way round: they divide the imbalance by the cost, so they prefer to name expensive goods.) A requesting chest is named only if nothing else can carry the imbalance, because "a chest does not get its amount" describes every deadlock. If the sheet can turn the surplus into another good, the banner may name that good; this is correct (the factory runs if that much of it is voided), and a help icon explains it.
* **Chest menu.** *Show with this chest full* / *Show with this chest requesting* starts from the shown scenario, or from the base scenario; without full chests the sheet returns to the base scenario. *Show alone* is offered when at least one other chest can be full. Chests with Min = Max have neither (they do not change between scenarios). The amount box accepts `a..b`, `a-b` and `a–b`.
* **Chests in a scenario view:** a full chest is grey and its tooltip says "The chest is full in the scenario shown: Min instead of Max"; a chest whose link is unbalanced is red.
* **Solve of a deadlocked scenario.** The normal solve allows the imbalances of the banner, each larger by a margin: 1/1000 of the tolerance or 1e-5 of the link's production plus consumption, whichever is larger. With exactly the smallest imbalance, the solve has only solutions on the edge of its bounds, and its rounding errors can leave it without any; then YAFC's infeasibility diagnostics ignore the recipe costs. The marked links show the imbalance of the banner.
* **History:** the viewed scenarios (at most 10, the latest first) are kept in memory; after an edit of a chest, the shown and the viewed scenarios keep their full chests with the new amounts; a chest that was removed or became a fixed target (Min = Max) is no longer full, and a scenario without full chests is the base scenario.
* **`^max` details.** The worst case is a second line under the number, written `^` because the default font has no arrows: light grey when it equals the number above it, dark grey when it is larger, with "…" while the search runs. In the base scenario it is at least the shown amount (the base scenario is one of the analysed scenarios). Deadlocked scenarios have no plan to size, so the worst cases leave them out; while a deadlock is reported, the tooltip says so. When clicked, it stays at its place on the screen while the sheet switches to the scenario. Its tooltip gives the number of analysed scenarios, says that a rare scenario might need more and, for a total, that it is the largest total in one scenario. The accumulators of solar panels and lightning attractors (the only quantity that is not linear in the recipe rates) get the count at the row's worst-case building count. The link summary shows the worst case of the link.
* **Electricity and fuel** are ordinary goods in YAFC, made by ordinary generator rows, so they get worst cases like any other good; a linked electricity is an ordinary intermediate good. Generators follow the demand like any other recipe, so electricity takes part in a deadlock only through other goods: a fuel that is a by-product and must be burnt, or a fuel that comes only from a line whose chest is full.
* **Built building count.** YAFC lets the player enter how many buildings of a row are built, and warns when the plan needs more ("This recipe requires more buildings than are currently built."). In this mode the warning compares the built count with the worst case.
* **Goods with a flow of 0.** YAFC's flow calculation drops goods of a nested table whose users outside the table are idle; in this mode goods with a flow of exactly 0 are kept, so they do not disappear exactly when they matter. Summaries and collapsed tables list goods whose shown amount is 0 when some scenario uses them.
* **Scroll anchoring.** Showing a scenario adds or removes the banner, and the analysis changes the heights of rows. The view keeps the clicked worst case, otherwise the first visible row, at the same place on the screen after each new layout, like web browsers do; at the top of the sheet nothing moves. This applies to every production sheet.
* **Tolerances** are stored per second and edited per hour in Preferences. Each is at least 1/1000 of its default (0.001 items, 0.1 fluid units, 0.1 MJ per hour), also in a loaded file: below that the rounding errors of the solvers come close. On the sample sheets the analysis missed a deadlock at 1e-8 items per hour and reported rounding noise as deadlocks at 1e-10. Other special goods use the item tolerance.

### 10.2 Formulation
* Rows: `Match` (=), `AllowOverProduction` (≥), `AllowOverConsumption` (≤); links without both a producer and a consumer are free and dropped. Chest rows are always present, also with the amount 0: the normal solve drops a link without consumers when its amount is 0, which would let a stopped line keep producing into nowhere and hide exactly these deadlocks. The scenario view keeps them too. Fixed rows: $0 \le r_m \le f_m$ in this mode. A scenario $z \in \{0,1\}^N$ gives the chest amounts $y_i = \text{Min}_i + z_i\Delta_i$, $\Delta_i = \text{Max}_i - \text{Min}_i$.
* **Sheets that are not homogeneous** (Min > 0, fixed rows, constant links in nested tables, desired ingredients) use a *homogeneous copy* of the LP: chest rows get the amount $\Delta_i e_i$, every other row 0 (same senses), fixed columns are removed. With $r_0$ a phase-1 solution of the real model with all chests full and $r_i$ of the copy for chest $i$ alone, $r_0 + \sum_{i\in S} r_i$ is a plan for every scenario $S$ (removed columns stay at their value in $r_0$), so $\max_z \Phi \le \rho_0 + \sum_i \rho_i$, with $\rho$ the imbalance of each explicit solution, computed directly after the solution is clipped to the bounds of its columns ($0 \le r \le f$).
* **Dual:** $\Phi(z) = \max_{u\in D} u^\top b(z)$ with $D = \{u : A^\top u \le 0 \text{ for unlimited columns},\ -w_\ell \le u_\ell \le w_\ell\}$, sign-restricted on one-sided rows; a column with a limit $f_m$ adds $v_m \ge 0$, $A_m^\top u - v_m \le 0$ and $-f_m v_m$ in the objective. Only the chest rows depend on $z$: $\Phi^* = \max_{u\in D,\,z}\ u^\top b_\text{Min} - \sum_m f_m v_m + \sum_i \Delta_i p_i$, $p_i = u_{\ell(i)} z_i$, linearised exactly with $L_i \le u_{\ell(i)} \le U_i$: $p_i \le U_i z_i$, $p_i \ge L_i z_i$, $p_i \le u_{\ell(i)} - L_i(1-z_i)$, $p_i \ge u_{\ell(i)} - U_i(1-z_i)$ (the McCormick envelope, McCormick 1976, exact for binary $z_i$).
* **Tight bounds:** $U_i = \max_{u\in D} u_{\ell(i)}$, $L_i = \min_{u\in D} u_{\ell(i)}$; a failed LP keeps the box bound. A chest with $U_i \le 0$ is fixed full, one with $L_i \ge 0$ requesting. By duality $\Delta_i U_i$ is the imbalance of chest $i$ alone in the homogeneous copy, so the root relaxation is at least as strong as $\Phi(\text{Min}) + \sum_i \Delta_i \max(0, U_i)$. On the sample sheet the median $U_i$ is 0.0012 instead of the box bound 1.

### 10.3 Stage A, step by step
1. The viewed scenarios are re-checked with the phase-1 LP; the first one that still deadlocks is reported as it is, without simplification.
2. The base scenario, then "all chests full" ($r_0$, $\rho_0$); a deadlock there is the witness.
3. Each chest alone in the homogeneous copy ($r_i$, $\rho_i$). On a homogeneous sheet these are the real scenarios "only chest $i$ requests"; otherwise those N scenarios are solved too. A single-chest deadlock is the witness.
4. Proof: $\rho_0 + \sum_i \rho_i \le \theta_\text{item}$.
5. Otherwise the MILP: tight bounds (2N LPs), then SCIP stops at the first scenario with an objective of at least θ. The phase-1 LP confirms the witness ($\Phi > \theta$); a witness that it does not confirm (SCIP's tolerances) is excluded by a no-good cut, and the search goes on. INFEASIBLE proves, within SCIP's tolerances, that no scenario deadlocks. The MILP has a time budget of 60 s; when it runs out, the reported bound is $K\theta = \min(\text{SCIP's dual bound},\ \rho_0 + \sum_i \rho_i)$, and a bound within the tolerance is still a proof.
6. Witness simplification: in a fixed order, each full chest is switched to requesting if the scenario still deadlocks (one phase-1 LP per full chest, about 0.3 s for 49 chests). Φ is not monotonic in the set of full chests, so a chest kept full early in a pass might be switchable after later changes; the passes repeat until nothing changes (the later passes only check the chests that are still full). Then no single full chest of the witness can be switched back, although a smaller witness may exist. The deadlocks of Stage B are simplified the same way.
7. If SCIP is not available, step 5 is skipped with a visible message; the other steps and Stage B still run. A cancelled MILP is interrupted with `InterruptSolve`.

### 10.4 Stage B, step by step
* **Evaluator** of a scenario: (1) the normal LP, built exactly like the normal solve; its solution is used if its weighted imbalance, computed directly, is within the tolerance; (2) otherwise the phase-1 LP with strict tolerances: Φ > θ is a deadlock; (3) otherwise the cheapest plan with a weighted imbalance of at most Φ.
* The base scenario is solved first and cold, like the normal solve, so degenerate optima cannot make the nominal numbers differ from the mode off.
* The first worst cases are published after the base and the viewed scenarios, then at most once per second. The search stops after 20 000 solves of the normal LP.
* Jacobian search: the derivatives at a scenario are finite differences, one perturbed solve per chest (a requesting chest moved down, a full chest up, by 1% of its range), evaluated by the same evaluator as the scenarios, so a perturbed scenario with a small imbalance does not stall the search. For each row, a chest becomes requesting if its derivative is positive and full if it is negative.
* The search is deterministic for a given sheet, but it depends on its path and on which of several equally cheap plans the LP returns.

### 10.5 Robustness and scheduling
* A failed LP is retried once in a fresh GLOP instance with the other simplex. A result that is still not optimal is "unknown", never "balanced" and never "deadlock": Stage B skips the scenario, and in Stage A the single-chest bound is then unknown, so the MILP decides.
* Every GLOP solve has an iteration limit that grows with the size of the sheet and lies about ten times above what any LP needed on the sample sheets; a stopped solve is a failed one.
* The analysis does not read the live model while it runs in the background, only its own copy of the LP (`RangeModel`); results are applied on the model thread, like the solve result, and the UI reads immutable result objects.
* "Proven" comes only from explicit solutions whose imbalance is computed directly (§6.1, exact up to rounding) or from SCIP's INFEASIBLE in the witness form (within SCIP's tolerances).

### 10.6 Data
* The code calls the feature by the name of its method, *range analysis* (`rangeAnalysisEnabled`, `RangeAnalysis`, locale keys `range-analysis-*`); only the UI says "Output chest mode".
* Saved: `ProductionTable.rangeAnalysisEnabled` (bool, root table, default false), `ProductionLink.amountMin` (`float?`, null = 0; ignored with the mode off, kept in the file), and in `ProjectSettings` `deadlockToleranceItems`, `deadlockToleranceFluids` and `deadlockToleranceEnergy`. Changing a tolerance restarts the analysis. Files without these properties load as before; older versions of YAFC skip the new properties when they load a file (with a log entry) and drop them when they save it.
* Not saved and not in the undo history: the shown scenario, the history of viewed scenarios.

### 10.7 Tests
Unit tests with synthetic Lua data and hand-built models compare Stage A (the whole stage and the MILP alone) and Stage B with brute force over all scenarios on random sheets, homogeneous and general (Min > 0, constant links, fixed rows). Hand-built sheets cover typical deadlocks, the tolerance, the witness, the scenario view, cancellation and saving; a SCIP smoke test also runs in CI on Windows. The descriptions of the PRs list the tests.

### 10.8 Measurements
Sample sheet: Pyanodons, 322 recipe rows, 325 links (one is free and dropped, §10.2; the other 324 rows: 320 `=`, 4 `≥`; 233 item, 90 fluid and 1 energy row), 49 chests (all items, Max 0.001–2/s), no fixed rows, coefficients 0.003–4000. C#, OR-Tools 9.15.6755 with SCIP 10.0.0, Linux, one core. A variant without deadlocks allows a surplus of construction robots.

| Measurement | Result |
|---|---|
| Stage A, N + 1 LPs (benchmark) | ≈ 0.4 s; proves the variant without deadlocks, finds a single-chest witness on the original (only one chest requests; 1.01 items/h, just above the tolerance) |
| Deadlocks of the original | up to about 31 items per hour (a surplus of construction robots) |
| Stage A (implementation, from the edit, in parallel with Stage B) | the original: a deadlock after 1.7 s, witness with 3 full chests (a surplus of 2.3 construction robots per hour); the variant without deadlocks: proven after 0.7 s |
| Tight bounds of the prices | 0.7 s (98 LPs) |
| Witness MILP | 0.03 s with tight bounds, 0.04–0.7 s with box bounds |
| Full proof with box bounds, chest subsets | 10 chests 0.06–0.6 s; 20 chests 0.06–119 s; 30+ chests not finished in 60–120 s |
| Full proof with tight bounds | the 49-chest variant in 0.003 s (box bounds: not in 60 s); subsets usually much faster, once slower (0.7 s instead of 0.06 s) |
| MILP vs brute force over $2^{10}$ scenarios | always identical, with every weighting |
| Witness simplification (benchmark) | 48 full chests → 5, 0.3 s |
| Normal LP / phase-1 LP / LP with imbalance limit | 1.2 / 7 / 3 ms |
| Normal LP status with YAFC's tolerance | accepted 2 deadlocked scenarios; `ABNORMAL` for some balanced ones |
| Scenarios with $0 < \Phi \le \theta$ | about 9% of the visited scenarios |
| Stage B (implementation) | 49–51 s with deadlocks (8688 scenarios), 22 s without (8540); in the benchmark 46–84 s with deadlocks, depending on the tolerances |
| Stage B vs brute force on chest subsets | without deadlocks 100% of the maxima, with deadlocks 241/260 |
| Rows above their nominal value | 132 of 322 on the original (a void recipe: 0 → 52 buildings) |
| Sum of the worst cases, variant without deadlocks | 1990 buildings vs 1432 nominal |
| Independent groups of chests | one group; only 1 of the 324 links, if cut, would separate any chests |

Before the implementation, a Python prototype checked the mathematics on random layered networks: the MILP equal to brute force on 300/300 networks (also with minimums and capped recipes), the proof for 120 chests in 0.03 s, the simple scenarios alone right for 98.4% of the rows and the Jacobian search for 99.0% (48 of 60 networks fully right, about 118 solves). Its timings do not carry over to real sheets, whose by-products couple almost all rows.

### 10.9 Future work: alternative inputs ("Stage C")
Not implemented and not part of this proposal; it would be a separate Feature Design. Raw inputs are goods without a producer in the sheet. A later version could give each input a lock (locked = always available, the default); unlocking an input adds the scenarios in which it is missing. Stages A and B would run once per such input scenario, on a copy of the model without that input, and show the peak load on the fallback lines. A shortage caused only by the missing input would be reported as a dependency, not as a deadlock.

### 10.10 References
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
