# Output chest mode: the mathematics explained

This document explains, step by step, the mathematics behind YAFC's *Output chest mode* (proposal #⟨issue of the output chest mode⟩). It is written for players and other curious readers who have no background in optimisation; school algebra is enough.

What you will meet on the way: linear programming (how YAFC plans a factory), convex functions (why a few scenarios stand for all of them), duality (how to *prove* that something is impossible), integer programming (how to search billions of scenarios without trying them), and a heuristic search for worst cases. All of them are standard tools of operations research, the field that plans refineries, airline schedules and power grids.

## 1. A factory is a set of balance equations

We will use one small example throughout, *the tar factory*:

* recipe **coking** makes 1 coke and 1 tar per run;
* recipe **resin** turns 1 tar into 1 resin;
* the player wants 1 coke and 1 resin per second, into two output chests.

Call the number of runs per second of each recipe $c$ (coking) and $r$ (resin). Every good must balance: what is produced minus what is consumed must equal what the chests take.

| Good | Balance | Chest takes |
|---|---|---|
| coke | $c$ | $= 1$ |
| resin | $r$ | $= 1$ |
| tar | $c - r$ | $= 0$ (nothing leaves the factory) |

The answer is $c = 1$, $r = 1$. This is all a factory planner does, on a larger scale: one unknown per recipe row (its rate), one equation per linked good (a *link* in YAFC), and the amounts that the player wants on the right-hand side. A sheet with 300 recipe rows has 300 unknowns, and as many equations as it has links.

Two properties matter later:
* **It is linear.** Double the wanted amounts and every rate doubles. Add two plans and you get a plan for the sum of their amounts.
* **There are often many solutions.** Pyanodons has several recipes for most goods. YAFC picks the *cheapest* plan, by a cost that it computes for every recipe. Finding the cheapest solution of linear equations and inequalities is called **linear programming** (LP). The classic method, the *simplex method*, walks from corner to corner of the set of possible plans, always to a cheaper one, until no neighbour is cheaper. YAFC uses Google's LP solver GLOP, which solves a sheet in about a millisecond.

## 2. Output chests and scenarios

In the game, an output chest fills up, and then the line that feeds it stops. In output chest mode each chest is either **requesting** (it takes its amount, Max) or **full** (it takes its minimum, Min, 0 by default). A choice of full and requesting chests is a **scenario**.

In the tar factory, take the scenario "resin chest full". Then $r = 0$, but coke still needs $c = 1$, so the tar balance gives $c - r = 1$, not 0. There is no solution: the factory makes 1 tar per second that nothing can consume. In the game the coking line would stop too, although its own chest is not full. That is a **deadlock**. The opposite scenario, "coke chest full", is a deadlock too: resin needs tar, and the only tar comes from coking, whose coke has nowhere to go. That is **starvation**.

With $N$ chests there are $2^N$ scenarios. The sample sheet of the proposal has 49 chests:

$$2^{49} \approx 5.6 \times 10^{14} \text{ scenarios.}$$

At a millisecond per LP, trying them all would take about 18 000 years. Everything below is about getting the answers without that.

## 3. How unbalanced is a scenario?

When the equations have no solution, we can still ask how close we can get. Give every good two extra variables: $s^+$, a surplus that we pretend to throw away, and $s^-$, a shortage that we pretend to bring from nowhere. Now every scenario has a solution, and we look for the one with the **smallest total of these imbalances**:

$$\Phi = \min\ \sum_{\text{goods}} (s^+ + s^-) .$$

$\Phi = 0$ means that the scenario balances. In the scenario "resin chest full" there are two ways to get the smallest imbalance, $\Phi = 1$: run coking and throw away 1 tar per second, or don't, and leave the coke chest 1 coke short. (This LP is a classic too: it is the *phase 1* of the simplex method, the step that finds out whether a set of equations has a solution at all.)

**The tolerance.** An imbalance of 0.01 items per hour does not matter in a real base; a small buffer or a hand-fed chest handles it. So the player sets a *deadlock tolerance*, by default 1 item per hour, 100 fluid units per hour and 100 MJ of energy per hour. Each good counts relative to the tolerance of its type: a fluid unit counts 1/100 of an item. A scenario is a deadlock when the imbalances, each divided by its tolerance, add up to more than 1.

**Which description?** Both descriptions of the "resin chest full" deadlock above have the smallest imbalance, but only one of them helps the player: "the coke chest does not get its coke" is true of every deadlock and says nothing about the cause, while "1 tar per second that nothing can consume" points at it. So when YAFC describes a deadlock, it solves one more LP: among the descriptions with the smallest imbalance, the one on the cheapest goods, where a chest counts as very expensive. That LP names the tar.

## 4. Why "full or requesting" is enough: convexity

A real chest is not just full or requesting: it fills slowly, a machine runs at 37%, the factory switches between states. Why is it enough to look at the two extremes?

Take one chest, the resin chest, with any amount $y$ between 0 and 1, and the coke chest at 1. The imbalance is $\Phi(y) = 1 - y$: the tar that resin does not use. Its largest value is at an end, $y = 0$.

This is no accident. Let plan $P_1$ be the best plan for the amount $y_1$, with the imbalance $\Phi(y_1)$, and $P_2$ the best plan for $y_2$, with $\Phi(y_2)$. Take the average of the two plans (which is the same as running each of them half of the time). Because everything is linear, the averaged plan handles the average amount $\frac{y_1 + y_2}{2}$, and its imbalance is the average of their imbalances, $\frac{\Phi(y_1) + \Phi(y_2)}{2}$, or even less when a surplus of one plan cancels a shortage of the other.

But the averaged plan is only *one* of the plans for the average amount, and $\Phi$ is the imbalance of the *best* plan for that amount. Some other plan may do better than the mix of the two ends; none can do worse than the best. That is why the result is an inequality, not an equality:

$$\Phi\Big(\frac{y_1+y_2}{2}\Big) \le \frac{\Phi(y_1)+\Phi(y_2)}{2}.$$

A function with this property is **convex**: between two points its graph never rises above the straight line that joins them, though it may sag below it; it looks like a bowl or a straight line, never like a hill.

```
 imbalance
   |\                          /
   | \                       _/
   |  \__               ___/        a convex function on an interval
   |     \_____________/            is largest at one of its ends
   +-----------------------------  chest amount
   Min                          Max
```

A convex function on an interval is largest at one of its ends. With two chests the amounts form a square, and the largest value is at one of its four corners; with $N$ chests, at one of the $2^N$ corners of a cube. The corners are exactly the scenarios "each chest full or requesting". The same mixing argument shows that machine counts that are enough for every corner are enough for everything in between. (In the theory of linear systems with interval data, the version without a tolerance is Rohn's theorem on strong solvability: if the equations can be solved at every corner, they can be solved everywhere in between.)

One small caveat. In a point between corners, YAFC's *cheapest* plan may use a recipe that no corner uses. The machines of the corners still suffice, because a mix of corner plans works there; the cheapest plan just picks another way.

So corners are enough. But there are still $2^N$ of them.

## 5. The shortcut: one chest at a time

Look first at a sheet in which the chests are the only things that the factory must deliver: a full chest takes nothing, and no other good has a fixed amount. Then plans can be **scaled and added**. If plan $P_A$ serves the coke chest alone and plan $P_B$ serves the resin chest alone, then $P_A + P_B$ serves both, and its imbalance is at most the sum of theirs (imbalances can cancel, but never grow, when plans are added).

Write $\Phi_i$ for the imbalance of the scenario "only chest $i$ requests". Then for every scenario:

$$\max_i \Phi_i \;\le\; \Phi(\text{any scenario}) \;\le\; \sum_i \Phi_i .$$

The right inequality is the adding argument: a scenario with some chests requesting is served by the sum of their single-chest plans. The left one holds because the scenarios "only chest $i$" are scenarios too.

What this buys:
* **A proof in $N + 1$ LPs.** If the single-chest imbalances add up to less than the tolerance, *no* scenario deadlocks. For example, if the coke chest alone leaves 0.3 items per hour unbalanced and the resin chest alone 0.4, no scenario can leave more than 0.7 per hour, which is below the tolerance of 1. With 49 chests: 50 LPs instead of $5.6 \times 10^{14}$. (The +1 is the scenario "all chests full": trivially balanced on this kind of sheet, but needed on the others, see the end of this section.)
* **A witness in $N + 1$ LPs.** If one chest alone deadlocks, that scenario is the *witness*: the deadlocked scenario that YAFC shows to the player as an example.
* **A surprise.** On such a sheet with a tolerance of zero, a deadlock exists *exactly* when some single chest deadlocks. Combinations of chests only matter because many small imbalances, each harmless, can add up above the tolerance.

In the tar factory, both chests alone deadlock ($\Phi = 1$ each), so YAFC shows "only the resin chest requests" or "only the coke chest requests" at once. Add a **tar void** (a recipe that destroys tar) and a **tar from oil** recipe (another, more expensive tar source): now each chest alone balances, the sum is 0, and the whole sheet is proven deadlock-free with three LPs.

When other goods have fixed amounts too, plans no longer scale, but the trick still works with a small change: solve the scenario "all chests full" in the real sheet, and each chest alone in a copy of the sheet without the other fixed amounts. The real plan plus the single-chest plans of the copy serve every scenario.

## 6. When the shortcut does not decide: certificates

If the single chests are each fine but their sum is above the tolerance, the shortcut cannot tell. Then YAFC searches all scenarios at once. This section builds that search in four steps: prices that *prove* that a scenario is unbalanced; one problem that covers all scenarios; how a solver searches it; and what makes the search fast.

### Step 1: prices as a proof

Give every good a price $u$, positive for something valuable, negative for a nuisance, between −1 and +1. Choose the prices so that **no recipe creates value**: for each recipe, the prices of its products minus the prices of its ingredients are at most 0. (Raw materials, which the sheet does not balance, get no price.) Now take the value of what the chests want:

$$\text{value} = \sum_{\text{chests}} u_i \times \text{amount}_i .$$

**If this value is positive, no balanced plan exists.** This is why. In a balanced plan, every intermediate good is consumed exactly as much as it is produced, so the only goods that come out of the factory are those in the chests, and their value is the value above. That value would have to be created by the recipes. But with these prices no recipe creates value, so no plan, however its recipes are combined, can create a positive value.

A plan that is not balanced can make up the difference only with its imbalances: each unit of surplus thrown away or of shortage brought from nowhere changes the value by at most 1, because the prices lie between −1 and +1. So **every plan has an imbalance of at least the value**. The prices are a **certificate**: a proof that the scenario is unbalanced, and by how much at least. (For fluids the prices lie between −1/100 and +1/100, because a fluid unit counts 1/100 of an item; section 3.)

**An example.** Tar factory, scenario "resin chest full". Prices: coke +1 (the coke chest wants it), tar −1 (it has nowhere to go), resin −1 (its chest is full, so it is a nuisance too). Check the recipes:
* coking makes a coke (+1) and a tar (−1): together 0, no value created;
* resin turns a tar (−1) into a resin (−1): 0 before and 0 after, no value created.

The chests want 1 coke and 0 resin, worth +1. So every plan has an imbalance of at least 1, as we found in section 3.

**When no certificate exists.** Add the tar void. Destroying a tar is a recipe too: it has no product and a tar as ingredient, so it creates the value 0 − (price of tar). For that to be at most 0, tar's price must be at least 0: tar is no longer a nuisance, because the void can always take it. Coking then forces coke's price to be at most 0 (coke + tar ≤ 0), so the value of the chests, 1 coke, is at most 0. No prices prove anything, and indeed the scenario now balances.

The central fact of LP **duality** is that this always works perfectly: the best certificate proves *exactly* the smallest imbalance, no more and no less. (The idea goes back to Farkas' lemma, from 1902.)

### Step 2: one problem for all scenarios

The rules for the prices are the same in every scenario; only the chest amounts in the value change. So YAFC asks one question for all scenarios: *find prices and a scenario such that the value is above the tolerance.*

Write $z_i = 1$ for a requesting chest and $z_i = 0$ for a full one. The amount of chest $i$ is then $\text{Min}_i + z_i \Delta_i$ (with $\Delta_i = \text{Max}_i - \text{Min}_i$), and the value contains the products $u_i z_i$. A product of two unknowns is not allowed in an LP. But $z_i$ can only be 0 or 1, and then the product can be replaced exactly by a new unknown $p_i$ with four rules. With $L_i$ and $U_i$ the lowest and the highest price that chest $i$'s good may have (−1 and +1 for now):

$$p_i \le U_i z_i,\quad p_i \ge L_i z_i,\quad p_i \le u_i - L_i(1-z_i),\quad p_i \ge u_i - U_i(1-z_i).$$

What the rules say in the two cases:

| | first two rules | last two rules | together |
|---|---|---|---|
| $z_i = 0$ (full) | $0 \le p_i \le 0$ | always true for $p_i = 0$ | $p_i = 0$ |
| $z_i = 1$ (requesting) | $L_i \le p_i \le U_i$ | $u_i \le p_i \le u_i$ | $p_i = u_i$ |

So $p_i$ is exactly $u_i z_i$ (this trick is called a *McCormick envelope*; for a 0/1 unknown it is exact). The result is a **mixed-integer linear program (MILP)**: an LP in which some unknowns, here the $z_i$, must be whole numbers. Chemical engineers know this problem as the *flexibility test* of a process plant: can the plant cope with every combination of disturbances?

In general this problem is hard (NP-hard): no method is known that is always fast. The next two steps are about making it fast on real sheets.

### Step 3: how a MILP solver searches

A MILP solver (YAFC uses SCIP, which comes with OR-Tools) does not try all scenarios. It first lets each $z_i$ be any fraction between 0 and 1. This *relaxed* problem is an ordinary LP, and it gives an *upper bound* of the best value. If that bound is below the tolerance, no scenario can deadlock, and the search is over: a proof. Otherwise it picks a chest, splits the problem into "$z_i = 0$" and "$z_i = 1$", and repeats in each half, dropping every half whose bound is already below the tolerance. This is **branch and bound**. It is fast when the bounds are tight, and it degenerates into trying everything when they are loose.

### Step 4: tight bounds

With prices allowed anywhere between −1 and +1, the bounds of step 3 are terribly loose. Take $z_i = \frac12$, which the relaxed problem allows, and the price $u_i = 0$, which no rule forbids (all prices 0 are always a certificate, of value 0). The four rules then allow $p_i$ up to $\frac12$. So the relaxed problem counts half of every chest's amount as value, without any real price behind it: thousands of times the tolerance. The solver then has to look at almost every scenario (on the sample sheet it did not finish in 60 seconds).

The cure is cheap. Before the search, YAFC computes for each chest the highest and the lowest price that its good can have in *any* certificate, with two small LPs per chest, and uses them as $U_i$ and $L_i$. On the sample sheet the highest price is typically 0.0012 instead of 1, so with $z_i = \frac12$ the relaxed problem can count only 0.0006 of each unit of the chest's amount instead of 0.5. A chest whose price can never be positive never adds to the value when it requests, so it is fixed as full and drops out of the search. (This is called optimization-based bound tightening.) There is a nice link to section 5: on a sheet like the one at the start of that section, the highest price of chest $i$, times $\Delta_i$, is exactly the imbalance of that chest alone.

With these bounds the MILP is usually quick. When it finds a scenario, YAFC checks it with the phase-1 LP of section 3, because the MILP solver works with its own small tolerances. When the solver proves that no scenario reaches the tolerance, that is a proof (within those tolerances). When its time (60 seconds) runs out, the solver still knows an upper bound, and the player gets "no deadlock found; the imbalance is at most K times the tolerance".

## 7. Making the answer readable

The first deadlock that the MILP finds is often a strange scenario: in a test on the sample sheet, 48 of its 49 chests were full. That is a correct but useless example. So YAFC simplifies it: it switches the full chests back to requesting, one at a time, and keeps each change if the scenario still deadlocks. In that test 5 full chests were left. Switching a chest to requesting can create a deadlock as well as remove one. In the tar factory, "both chests full" balances (nothing runs), but switching the coke chest to requesting gives "only the resin chest full", a deadlock. So a chest that had to stay full early on might be switchable after later changes, and YAFC repeats the round until nothing changes. In the result, no single full chest can be switched back any more. It is still not necessarily the smallest possible example (finding that would be another hard search), but it has few full chests, and it looks like the sheet that the player knows.

## 8. Worst-case machine counts: a harder question

The second question is how many machines each row needs in the worst scenario, and how much of each good flows. Here YAFC answers with the *cheapest* plan of each scenario, because that is the plan the sheet shows.

Recall the tar factory with the two recipes added in section 5:
* **coking** makes 1 coke and 1 tar; **resin** turns 1 tar into 1 resin;
* the **tar void** destroys tar (cheap); **tar from oil** makes tar (more expensive);
* the coke chest and the resin chest want 1 per second each.

The base scenario (both chests requesting) needs no void and no oil: the tar from coking goes to resin. With the resin chest full, the void destroys 1 tar per second; with the coke chest full, oil makes 1 tar per second for the resin. So both rows are 0 in the base scenario and 1 in their worst case, `0 ^1` on the sheet.

**Why there is no shortcut this time.** "The largest rate of a row in the cheapest plan, over all scenarios" is a question on two levels: an inner level, where YAFC picks the cheapest plan, and an outer level, where we look for the scenario that makes the row largest. The deadlock question of section 6 is already hard in general, and this one has no equivalent of the single-chest shortcut, because the cheapest plan does not add up like the imbalance does: the cheapest plan for two chests is not the sum of the cheapest plans for each.

**A good search instead.** So YAFC searches cleverly and says honestly "worst case found":
1. It evaluates the base scenario and the scenarios that the player looked at.
2. It evaluates every scenario that differs from "all requesting" or from "all full" in at most two chests: about 2450 scenarios for 49 chests.
3. It follows the slopes. Around a scenario, the cheapest plan changes linearly with the chest amounts, as long as it uses the same recipes (it is *piecewise linear*). So YAFC nudges each chest by 1% and watches how every row reacts. For the void row of the tar factory, more coke means more void (the slope is +1), and more resin means less void (−1). To make the void as large as possible, the coke chest should request and the resin chest should be full, which is exactly the worst case. For every row, YAFC jumps to the scenario in which every chest goes the way that makes that row larger, and repeats from every scenario that raised some row's maximum. This is a local search guided by a linearisation; the proposal calls it the *Jacobian-guided search* (the Jacobian is the table of these slopes, one per row and chest).

On random test networks, this search found the true worst case for 99% of the rows. On the sample sheet it matched a full enumeration of chest subsets without deadlocks, and the slope phase raised 120 rows above what the simple scenarios found.

**What the numbers mean.** Each row's worst case comes from its own scenario, so the worst cases do not form one plan: on the sample sheet (with its deadlock fixed) they add up to 1990 buildings, against 1432 in the base scenario. A different question would be "what is the smallest set of machines that copes with every scenario?" That is a *robust optimisation* problem, harder still; its exact methods were tried and took far too long.

## 9. Further reading

Textbooks:
* J. Matoušek, B. Gärtner, *Understanding and Using Linear Programming*, Springer (2007). A short, friendly introduction to LP and duality.
* R. J. Vanderbei, *Linear Programming: Foundations and Extensions*, 5th ed., Springer (2020). The simplex method, duality and much more.
* L. A. Wolsey, *Integer Programming*, 2nd ed., Wiley (2020). Branch and bound and MILP.
* S. Boyd, L. Vandenberghe, *Convex Optimization*, Cambridge University Press (2004), freely available online. Convex functions and duality.

The research behind this feature:
* J. Farkas, *Theorie der einfachen Ungleichungen*, Journal für die reine und angewandte Mathematik 124 (1902): Farkas' lemma, the root of certificates.
* J. Rohn, *Strong solvability of interval linear programming problems*, Computing 26 (1981), and J. Rohn, *Solvability of systems of interval linear equations and inequalities*, chapter 2 of M. Fiedler et al., *Linear Optimization Problems with Inexact Data*, Springer (2006): why corners are enough.
* K. P. Halemane, I. E. Grossmann, *Optimal process design under uncertainty*, AIChE Journal 29 (1983), and R. E. Swaney, I. E. Grossmann, *An index for operational flexibility in chemical process design. Part I*, AIChE Journal 31 (1985): the flexibility test.
* Q. Zhang, I. E. Grossmann, R. M. Lima, *On the relation between flexibility analysis and robust optimization for linear systems*, AIChE Journal 62 (2016): the flexibility test through duality, as in section 6.
* G. P. McCormick, *Computability of global solutions to factorable nonconvex programs: Part I*, Mathematical Programming 10 (1976): the four rules of section 6.
* A. Gleixner, T. Berthold, B. Müller, S. Weltge, *Three enhancements for optimization-based bound tightening*, Journal of Global Optimization 67 (2017): tight bounds.
* V. Gabrel, C. Murat, N. Remli, *Linear programming with interval right hand sides*, International Transactions in Operational Research 17 (2010), and M. Hladík, *The worst case finite optimal value in interval linear programming*, Croatian Operational Research Review 9 (2018): why the deadlock question is hard in general.
* B. Zeng, L. Zhao, *Solving two-stage robust optimization problems using a column-and-constraint generation method*, Operations Research Letters 41 (2013): the robust design method that was tried.
