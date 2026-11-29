# [Feature Design] Output chest mode: full-load speed, sizing a factory for one chest at a time

**Status:** a working implementation exists in a fork as PR 4, on top of the three PRs of the *Output chest mode* proposal (#792); not yet submitted, and open to discussion. At the default setting, 100%, the analysis is the one of that proposal; the sheet only adds orange worst cases (§5.2).

**Prerequisite:** the *Output chest mode* proposal. Its terms (chest, full, requesting, scenario, base scenario, nominal value, worst case `^max`, imbalance, deadlock) are used here without repeating them.

**Mathematics:** explained step by step, for readers without a background in optimisation, in the companion document [*Full-load speed: the mathematics explained*](FullLoadSpeedMathExplained.md).

## 1. Summary

Output chest mode sizes the factory for every combination of full and requesting chests, including the moment when **every chest requests its maximum at the same time**, which usually needs the most. In a real base most chests are full most of the time, and that moment is rare. Many players would rather accept that chests refill more slowly when many of them are empty at once than build a factory for it.

This proposal adds one setting, the **full-load speed**, a percentage per sheet (default 100%) that each desired product can override:
* **Max** of a chest becomes the rate that the player wants from that chest **when it is the only one requesting**: it is reached while all other chests are full;
* when all chests request at once, each still gets at least **Min + full-load speed × (Max − Min)**, its *full-load amount*.

The analysis sizes the factory for both promises and for every mix of them. A low setting costs little on top of reaching each Max alone (on the test sheet of §4: 3446 buildings at 25%, against 3377 for each Max alone at 0% and 8432 at 100%).

The sheet also computes **design values** (`~design`): the numbers to design the factory for, which leave out the plan changes that happen only because other chests are full. A worst case far above its design value is shown in orange, at every setting: usually a by-product loop that is worth changing in the design. Below 100% the sheet can also show the design values as its main numbers.

New terms:

| Term | Meaning |
|---|---|
| full-load speed α | the setting: the share of its range that every chest gets at least when all chests request at once |
| full-load amount $g$ | Min + α × (Max − Min): what a chest gets at least when all chests request |
| at Max | a chest that requests alone, while all other chests are full, gets its Max |
| clean plan | the plan of a chest alone at Max in which intermediate goods may overflow, so a surplus needs no disposal |
| design value, `~design` | per row and flow: what the base scenario and each chest alone need, without what a chest needs only because the other chests are full |
| design view | the sheet with the design values as its main numbers |
| actual full-load speed | the share of its range that every chest gets at once with the worst-case building counts |

## 2. The problem

A factory sized for every chest at its Max at once can be much larger than the player wants to build. To get a smaller factory, a player may type amounts lower than they would like to get from the chests, and hope that while the other chests are full, the resources flow to the chest that requests, so that it still fills faster than its typed amount. YAFC cannot check that hope: it plans for the typed amounts, all at once, so in its plan no chest ever gets more than its typed amount, and the numbers of the sheet describe amounts that the player does not really want.

## 3. What the player sets

* **Full-load speed**, a field at the left of the output chest mode banner, so it stays in view while the sheet scrolls; default 100%.
* **Per chest:** the menu of a desired product has a full-load speed field of its own. The player can give a more important product a higher value, up to 100% ("always at full speed"); it overrides the sheet's value for that product. An empty field uses the sheet's value.
* **Max** is the rate when this chest requests alone; **Min** keeps its meaning (the amount of a full chest); Min = Max is still a fixed target.

Example: three products made from iron plates, each needing 2 plates per second at its Max: pipes (1 plate each, Max 2/s), gears (2 plates each, Max 1/s) and iron sticks (half a plate each, Max 4/s). With a full-load speed of 50%, the factory is sized so that each product alone reaches its Max while the other two chests are full, and all three together get at least half of their Max: 1 pipe, 0.5 gear and 2 sticks per second. The assemblers of each product are still built for its Max, as at 100%. The savings are in the shared rows: the smelting needs only 3 plates per second (all three at half speed) instead of 6.

## 4. What is guaranteed, and what it costs

The analysed scenarios are:
* every chest **full or at its full-load amount** (the base scenario: all chests at their full-load amounts), and
* each chest **alone at its Max**, with all other chests full.

The argument of output chest mode (convexity, §5 of that proposal) holds for this set too: machine counts that cover these scenarios cover every mix of them. This is a statement about capacity. How the game shares resources between lines that compete for them (belts, inserters, priorities) is up to the player: the full-load amount is reachable, not automatic.

A chest is at its Max only while all others are full, so a shared intermediate needs the larger of "all chests at their full-load amounts" and "one chest alone at its Max", not their sum (in the example of §3: the larger of 3 and 2 plates per second).

The cost, on a test sheet: a version of the sample sheet of output chest mode (Pyanodons, 49 chests) with its deadlocks fixed and each Max raised, 2 to 50 times, to what the player wants from that chest alone:

| Full-load speed | 0% | 10% | 25% | 50% | 100% |
|---|---|---|---|---|---|
| Sum of the worst-case building counts | 3377 | 3388 | 3446 | 4672 | 8432 |

Low settings cost little, because the capacity that each chest needs alone at its Max already covers all chests at a small share of their Max. The value at 0% is the price of reaching each Max at all; going below it needs lower Max values.

## 5. What the sheet shows

### 5.1 The base scenario and the worst cases
The base scenario is "all chests at their full-load amounts", so the nominal values are what the factory runs when every chest requests at once; the normal solve of the sheet uses these amounts. At low settings these numbers are small (at 0% with Min 0 they are those of all chests full, usually 0), and the design values of §5.2 are the useful ones. `^max` keeps its meaning (the worst case over the analysed scenarios). At 100% the numbers are those of output chest mode.

### 5.2 Design values
The design values are the numbers to design the factory for. At 100% they are almost exactly the nominal values: in a factory whose lines do not affect each other, "all chests at Max" needs the most of every row. Below 100% the nominal values are too small for that role, because a chest alone at its Max needs more.

For each chest alone at its Max, YAFC computes a *clean plan*: the same scenario, solved with the intermediate links allowed to overflow, so a surplus that the chest cannot avoid is discarded instead of forcing a disposal recipe or a by-product loop. For each row, flow and link, the design value is the largest of
* its value in the base scenario, and
* for each chest alone at its Max, the smaller of its value in that scenario and in that chest's clean plan,

that is, what each chest alone needs, without what it needs only because the other chests are full. Always nominal ≤ `~design` ≤ `^max`. A row that a chest needs only to get rid of a by-product while the other chests are full is left out; extra production that a chest must make because a full line no longer supplies one of its inputs stays in (overflow discards surpluses, it does not create inputs).

How the sheet shows them:
* `^max` is **orange** when it is far above `~design` (more than 1.5 times; for building counts only when one more building would be needed), at every setting. Also at 100%, where the design values differ from the nominal values only a little, they tell a recipe that disposes of a by-product only while another chest is full (orange) from one that a chest alone really needs (not orange). The tooltip gives nominal, `~design` and `^max`, and says that the plan changes when some chests are full (a by-product loses its consumer, or other recipes are used), so the design may be worth changing. Once `^max` stays close to `~design`, the player can build for `^max`.
* **Design view** (below 100%): the link *Show design values* next to the full-load speed shows `~design` as the main numbers, marked "~": the building count of each row with the amounts at its design rate, and the flows of the tables; `^max` stays under them. A blue label at the top of the banner says *"The sheet shows the design values: the numbers that you probably want to design the factory for."*; its tooltip adds that the rows come from different scenarios, so they are not one balanced plan. The button *Show nominal values* switches the sheet back to the nominal values. Like a scenario, the view is not saved and not in the undo history; after looking at another scenario, *Back to base scenario* returns to the design view if it was shown.
* At 100% the design values equal the nominal values on almost every row (7452 against 7448 buildings on the test sheet), so the sheet offers no design view and no *Show at maximum* there; it only adds the orange worst cases.

Measured on the test sheet: at 25% nominal 1862, `~design` 2410 and `^max` 3446 buildings, with 37 orange rows, the by-product loops that the design should look at; at 100% about 30 orange rows.

### 5.3 Scenarios and chests
* *Show alone* in the menu of a chest shows "this chest at its Max, all other chests full". When the chest's full-load amount is below its Max, the button is called *Show at maximum*. *Show with this chest full / requesting* follows the rule of the analysed scenarios: a chest that is left requesting alone is at its Max.
* In a scenario view a chest at its Max is green (a full chest stays grey), and the banner's tooltip names it. A deadlock of a chest alone at its Max reads *"With a chest alone at its maximum, the factory cannot be balanced."*
* The tooltip of a chest gives its full-load amount and, after the analysis, the amount that the sized factory actually reaches (§5.4).

### 5.4 Actual full-load speed
After a finished analysis without a deadlock, one LP finds how much every chest gets at once, within the worst-case building counts: the largest share λ of the rest of its range, above its full-load amount. The tooltips of the chest, the full-load speed field and the mode button show the result as a share of the whole range, $\alpha_i + \lambda(1 - \alpha_i)$, comparable with the setting. It is only information: the capacity built for the chests alone can let all chests together get more than their full-load amounts. On the test sheet the actual full-load speed equalled the setting at 25% and 50% (λ = 0), and was 15% at the settings 0% and 10%, where the capacity for the chests alone already gives every chest 15% at once.

## 6. A surplus into a chest that is not full

A chest that is not full accepts more than it asks for. If the factory must make more of a chest's product than the scenario asks for (for example as a by-product of another line), that is **not a deadlock as long as the chest gets at most its Max**, and the sizing includes the extra production. A full chest still takes exactly Min, so a surplus into a full chest is a deadlock, and so is more than Max. At 100% a requesting chest is already at Max, so nothing changes; below 100% chests sit below Max and often receive such a surplus, which would otherwise be a false deadlock.

The surplus is allowed **only when it is needed**: each scenario is first solved with the exact amounts, and only if that is not balanced, with the ranges. Without this rule YAFC's cheapest plan pushes a surplus into chests just because it is cheaper by its costs: on a sheet without deadlocks that changed the plan of the base scenario and raised the sum of the worst-case building counts by 11–13%. The normal solve of the sheet follows the same rule (only in output chest mode and only for chests below their Max; with the mode off or at 100% it is unchanged), and a chest's tooltip shows the actual amount when it gets more than it requests.

## 7. How it works

**Scenarios.** Each chest is full, requesting at its full-load amount $g_i = \text{Min}_i + \alpha_i(\text{Max}_i - \text{Min}_i)$, or, in the scenarios with all others full, at its Max. The amounts that these scenarios and their mixes cover form the convex hull of the box "each chest between Min and $g$" and the points "one chest at Max, the others at Min". A chest at 100% has no separate "at Max" state, so with every chest at 100% the scenarios, the LPs and the worst cases are exactly those of output chest mode.

**Deadlock search.** The same N + 1 single-chest LPs give the bound $\rho_0 + \max(\sum_i \alpha_i\rho_i,\ \max_i \rho_i)$: the first term covers the scenarios in which chests are at their full-load amounts (a fraction $\alpha_i$ of chest $i$'s plan), the second the scenarios with one chest alone at Max. The scenarios with a chest alone at Max are checked one by one in that step (on a sheet that is not homogeneous, in the real model, with the range of §6 on the requesting chests). If the bound is above the threshold and none of them deadlocks, the result is "not proven", as in output chest mode. The witness is simplified towards the base scenario: first the chest at Max goes back to its full-load amount, then the full chests start to request.

**Worst-case search.** After the base and the viewed scenarios, Stage B evaluates each chest alone at its Max and computes its clean plan (N scenarios and N LPs), then the simple scenarios (at most two chests changed from "all at the full-load amount" or from "all full"), then the Jacobian-guided search. All scenarios with a chest at Max are already evaluated at that point, so the search only jumps between scenarios of full chests and chests at their full-load amounts.

**Design values.** The clean plan is the normal LP of the scenario "this chest alone at Max, all others full", in which every intermediate link (a link that is not a chest and requires an exact balance) may produce more than it consumes, for free. The minimum with the real scenario keeps `~design` ≤ `^max`, and the maximum with the base scenario keeps it ≥ nominal. The clean plans depend neither on the full-load speed nor on a plan with all chests at Max.

## 8. Alternatives considered

* **Lower Max values typed by hand** (the workaround of §2): the numbers are not what the player wants, and nothing checks the hope.
* **A guaranteed minimum speed with a report of how much faster the chests can go:** it does not size the factory for any chest's Max.
* **A full-load amount typed for every chest:** one more number per chest; the sheet's percentage with a per-chest override covers the same needs.
* **At most k chests requesting at once:** sized for every scenario with at most k requesting chests. It saves little: 25% needs fewer buildings than k = 3 (3446 against 5158 on the test sheet) while it promises every chest 25% instead of 3/49 ≈ 6%, and nominal values at "k/N" are confusing.
* **Also sizing for one chest at Max while the others stay at their full-load amounts:** a shared intermediate then needs the sum of both demands, not the larger one. That capacity helps only when one line takes priority over all others, and it needed about 35% more buildings at 25% on the test sheet.
* **Other design values.** The largest value of the base scenario and each chest alone: equal to `^max` at 0% and almost equal at 25%, so it gives no guidance. Per-chest *shares* of the plan with all chests at Max (by finite differences): the shares alone exceeded `^max` in 9–18 rows, and subtracting the other chests' shares let a disposal into the design value whenever a full chest's by-product matched a demand exactly (a negative share), a realistic case with integer recipes. The overflow plan of §7 has neither problem.
* **The surplus of §6 always allowed:** +11–13% buildings and a changed plan of the base scenario. **The smallest surplus** (one more LP per scenario): no measurable difference in the worst cases, about 80% more time.

## 9. Implementation and complexity

PR 4 adds about 1100 lines of production code (including documentation comments) and 600 lines of tests; with output chest mode, about 5100 and 1900 in total. Two new files: `ChestState` (a scenario of the analysis, with the chest at Max) and `FullLoadShare` (the LP of §5.4). The rest extends the files of output chest mode: the scenarios and the single-chest bound in `DeadlockProver`, the ranges of §6 in `RangeModel`, `StateEvaluator` and `SolverModel`, the clean plans and design values in `SizingSearch` and `RangeSizing`, and the UI in `ProductionTableView`. Two new saved properties (§11.4). At 100% the results are those of output chest mode; the only extra work is the N LPs of the clean plans, for the orange worst cases.

## 10. Questions for maintainers
1. YAFC aims to limit the complexity of its code, and the full-load speed adds a second concept to output chest mode. Is it welcome? If it is, but PR 4 is too large, the design values (about a third of PR 4) could be left out; the sheet would then not show which worst cases are worth a change of the design.
2. Is the per-chest override needed, or is the sheet's value enough?
3. Is the name "full-load speed" clear?

## 11. Details

### 11.1 User interface
* **Full-load speed field:** values 0–100%; its tooltip explains the two promises of §1. The chest's field shows "sheet: X%" when it is empty.
* **Tooltips:** a chest's tooltip gives its full-load amount and, after the analysis, the amount that it actually gets (§5.4); in a scenario, that the chest is at its Max, or how much it gets when that is more than its full-load amount (§6; only the amount, since anything up to Max is within its range). For a "≥" chest (*Allow overproduction*) the tooltip also names an over-production: the part above Max, or above Min while the chest is full. The mode button and the field give the actual full-load speed.
* **Chest colors in a scenario:** at Max green, full grey; red only for an imbalance of the banner or a production below the amount of the shown scenario; magenta, YAFC's usual color for over-production, for an over-production of a "≥" chest.
* **Over-production of a "≥" chest:** like a surplus of §6, what a chest that is not full gets up to its Max is within its range, so only the part above Max counts as over-production (above Min while the chest is full): only that part is an extra product (with its `^max`) and colors the chest and its product icons magenta. At 100% the full-load amount is Max, so nothing changes.
* **Menu:** *Show at maximum* when the chest's full-load amount is below its Max, otherwise *Show alone* (offered when at least one other chest can be full). With *Show with this chest full / requesting*, a chest left requesting alone goes to its Max if its full-load amount is below it; with more requesting chests all are at their full-load amounts.
* **Design values in the UI:** the link *Show design values* is shown only in the base scenario and only when some chest is below 100%; the orange worst cases and the design values in the tooltips appear at every setting. The `^max` tooltip gives the nominal value, the design value and the worst case, and says when the design value is incomplete (a chest alone at its Max deadlocks) or not clean (the clean plan of a chest failed). The link summary gives the design value of a link. In a scenario view there are no design values.

### 11.2 Scenarios and the deadlock search
* Chest amounts: full Min, requesting $g_i$, at Max $\text{Max}_i$ only for the single chest that requests while all others are full. A chest with $g_i = \text{Max}_i$ is never "at Max" separately (the scenarios are normalised, so equal amounts are the same scenario). With $z_i$ (requesting) and $m_i$ (at Max), an equality chest row accepts $[y^\text{lo}_i, y^\text{hi}_i]$, $y^\text{lo}_i = \text{Min}_i + \Delta_i(\alpha_i z_i + (1-\alpha_i) m_i)$, $y^\text{hi}_i = \text{Min}_i + \Delta_i z_i$ (§6); "≥" chest rows keep their bound.
* Bound: $\rho_0 + \max(\sum_i \alpha_i\rho_i,\ \max_i\rho_i)$, from the same LPs as before, with exact amounts (the ranges can only lower Φ, so it stays an upper bound).
* Single chests: of the real single-chest scenarios only "alone at Max" is checked. "Alone at the full-load amount" needs no check: its amounts are the mix $(1-\alpha_i)\cdot$"all full" $+\ \alpha_i\cdot$"alone at Max", so by convexity its Φ is at most the larger of those two, which are checked (the range of §6 can only lower it; a test checks this for each kind of row). If the LP of a chest alone at Max fails even after the retry, the single-chest bound is unknown, so the result is "not proven".
* Witness simplification: the chest at Max back to its full-load amount, then each full chest to requesting (a chest that starts to request also moves the chest at Max back); as without a full-load speed, the passes repeat until nothing changes.

### 11.3 Worst-case search and the other LPs
* Evaluator: the normal LP with exact amounts; if its imbalance exceeds the threshold, the steps of output chest mode with the ranges (normal LP, phase-1 LP, LP with the imbalance limit). The normal solve of the sheet does the same and keeps the extra amount for the chest's tooltip.
* Jacobian search: each chest is moved by 1% of its range into the range (a requesting chest down, a full one up); the target scenario has a chest requesting where the derivative is positive; a chest at Max goes back to its full-load amount.
* Clean plans: the normal LP with the upper bound of every intermediate equality row (non-chest) removed. A failed clean plan leaves that chest's scenario as it is in the design values, and the tooltip says so.
* Actual full-load speed: maximise λ ∈ [0, 1] such that every chest row gets $g_i + \lambda(\text{Max}_i - g_i)$ (plus a surplus up to Max, §6), every column stays within its worst case found (and its limit), and the imbalance is within the threshold (solved in the scale of the other LPs). Shown per chest as $\alpha_i + \lambda(1 - \alpha_i)$, the share of the whole range from Min to Max (a range of percentages if the chests differ). Not computed while the search runs, after a deadlock, or when every chest is at 100%; not shown if the LP fails.

### 11.4 Data
* `ProductionTable.fullLoadSpeed` (float, default 1, root table) and `ProductionLink.fullLoadSpeed` (`float?`, null = the sheet's value), saved, with undo. A change restarts the analysis and, like an edited chest, keeps the scenario view: a chest that got its Max keeps it while it requests alone and its full-load amount is below its Max.
* `ProductionTable.showDesignValues` (the design view) is not saved.

### 11.5 Tests
Unit tests check that 100% gives the results of output chest mode, compare Stage A and Stage B with brute force on random sheets, check the design values against their formula on random sheets and on hand-built by-product cases (including the exact by-product match that per-chest shares get wrong), and cover the surplus rule, a simulated LP failure, saving and loading. The description of PR 4 lists the tests.

### 11.6 Measurements
Test sheet (49 chests, no deadlocks), at 25% unless stated.

| Measurement | Result |
|---|---|
| Nominal / `~design` / `^max` buildings | 1862 / 2410 / 3446, 37 orange rows |
| `~design` at 100% vs nominal | 7452 vs 7448 buildings, about 30 orange rows |
| Actual full-load speed | the setting at 25% and 50%; 15% at 0% and 10% |
| Whole analysis | 13–24 s; 17–19 s at 100% |
| Stage A | proven 0.7–3 s after the edit |
| Surplus always allowed | +11% (25%) and +13% (0%) worst-case buildings; nominal 1912 instead of 1862 |
| Smallest surplus (one more LP) | same worst cases within the noise of the search path, about 80% more time |
