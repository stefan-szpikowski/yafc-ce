# Output chest mode: the mathematics explained

This document explains, step by step, the mathematics behind YAFC's *Output chest mode* (proposal #792). It is written for players and other curious readers who have no background in optimisation; school algebra is enough.

What you will meet on the way: linear programming (how YAFC plans a factory), convex functions (why a few scenarios stand for all of them), robust plans and branch and bound (how to prove something about billions of scenarios without trying them), and a heuristic search for worst cases. All of them are standard tools of operations research, the field that plans refineries, airline schedules and power grids.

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

In the tar factory, take the scenario "resin chest full". Then $r = 0$, but coke still needs $c = 1$, so the tar balance gives $c - r = 1$, not 0. There is no solution: the factory makes 1 tar per second that nothing can consume. In the game the coking line would stop too, although its own chest is not full. That is a **deadlock**. The opposite scenario, "coke chest full", is a deadlock too: resin needs tar, and the only tar comes from coking, whose coke has nowhere to go. That is **starvation**. YAFC calls every scenario without a solution **unbalanced**: in it, part of the factory stops, as here, or slows down.

With $N$ chests there are $2^N$ scenarios. The sample sheet of the proposal has 49 chests:

$$2^{49} \approx 5.6 \times 10^{14} \text{ scenarios.}$$

At a millisecond per LP, trying them all would take about 18 000 years. Everything below is about getting the answers without that.

## 3. How unbalanced is a scenario?

When the equations have no solution, we can still ask how close we can get. Give every good two extra variables: $s^+$, a surplus that we pretend to throw away, and $s^-$, a shortage that we pretend to bring from nowhere. Now every scenario has a solution, and we look for the one with the **smallest total of these imbalances**:

$$\Phi = \min\ \sum_{\text{goods}} (s^+ + s^-) .$$

$\Phi = 0$ means that the scenario balances. In the scenario "resin chest full" there are two ways to get the smallest imbalance, $\Phi = 1$: run coking and throw away 1 tar per second, or don't, and leave the coke chest 1 coke short. (This LP is a classic too: it is the *phase 1* of the simplex method, the step that finds out whether a set of equations has a solution at all.)

**Rounding errors.** A computer solves these LPs with rounding errors, so YAFC does not demand $\Phi = 0$ exactly: a scenario is unbalanced when $\Phi$ is above a billionth of the sum of the sheet's amounts. The rounding errors grow with the numbers, and so does the imbalance of a design flaw, so the test gives the same answer whether a chest wants 1 or 1000 items per second. There is no tolerance for small imbalances: a flaw that leaves 0.01 items per hour is still a flaw, and a player who accepts it says so in the sheet, with a link that allows over-production or a void recipe. Each good counts in its own units.

**Which description?** Both descriptions of the "resin chest full" deadlock above have the smallest imbalance, but only one of them helps the player: "the coke chest does not get its coke" is true of every unbalanced scenario and says nothing about the cause, while "1 tar per second that nothing can consume" points at it. So when YAFC describes an unbalanced scenario, it solves one more LP: among the descriptions with the smallest imbalance, the one on the cheapest goods, where a chest counts as very expensive. That LP names the tar.

**Stop or slow down?** An unbalanced scenario can mean two different things in the game. In the tar factory with the resin chest full, the coke chest gets nothing: the coking line **stalls**. Now give the factory a tar void that can destroy only half a tar per second. Then coking can run at half speed, and the coke chest gets half of its coke: the factory does not stop, it **slows down**. YAFC tells the two apart.

A chest stalls when it cannot get anything at all, not even a little. For "a little", only the limits that bite at once matter: a void that can destroy half a tar per second can certainly destroy a little, and a machine count that allows half speed allows a little. Drop all the room that is left near "nothing runs", and plans can be scaled again (mathematicians call this the *tangent cone* of the equations at zero). In it the question is the old one: is the chest's amount unbalanced? Closing more chests only removes options, so a chest that stalls in some scenario stalls when all other chests are full: one LP per chest finds every chest that can ever stall.

For a slowdown, YAFC reports the **share at an equal split**: the largest share λ such that every chest can get λ times its amount at the same time, an LP again. With the half-size void, λ = 50%. The game will not share exactly like that (some lines get more, others less), but λ says how much the factory can deliver to everything at once, and it ranks the slowdowns: the worst one has the lowest λ.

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
* **A proof in $N + 1$ LPs.** If every chest alone balances (up to rounding errors), *no* scenario is unbalanced: the sum of the single-chest imbalances is 0. With 49 chests: 50 LPs instead of $5.6 \times 10^{14}$. (The +1 is the scenario "all chests full": trivially balanced on this kind of sheet, but needed on the others, see the end of this section.)
* **A witness in $N + 1$ LPs.** If one chest alone is unbalanced, that scenario is the *witness*: the unbalanced scenario that YAFC shows to the player as an example.
* **A surprise.** On such a sheet an unbalanced scenario exists *exactly* when some single chest alone is unbalanced. Combinations of chests could only matter if rounding errors added up, so on such a sheet the shortcut decides. A chest alone is unbalanced here exactly when it stalls (section 3), so a sheet of this kind without stalls balances in every scenario.

In the tar factory, both chests alone are unbalanced ($\Phi = 1$ each), so YAFC shows "only the resin chest requests" or "only the coke chest requests" at once. Add a **tar void** (a recipe that destroys tar) and a **tar from oil** recipe (another, more expensive tar source): now each chest alone balances, the sum is 0, and every scenario of the sheet is proven balanced with three LPs.

When other goods have fixed amounts too, plans no longer scale, but the trick still works with a small change: solve the scenario "all chests full" in the real sheet, and each chest alone in a copy of the sheet without the other fixed amounts. The real plan plus the single-chest plans of the copy serve every scenario.

## 6. When the shortcut does not decide

On sheets with other fixed amounts the shortcut can fail to decide, because the copy of section 5 leaves out the rows with a fixed number of machines: a chest alone may then fail in the copy although the real scenario balances. In general this question is hard (NP-hard): no method is known that is always fast. YAFC still knows every possible stall (section 3), and it first looks for the worst slowdown among a few scenarios: the ones that the player viewed, all chests requesting, all full, and each chest alone. Then it narrows the answer from below, as this section explains: it proves that *no* scenario slows down below some share λ, and raises λ step by step.

**An example.** Take the tar factory with the tar void and the tar from oil of section 5, but the void is a row with a fixed number of machines: it can destroy at most 1 tar per second. In the copy of section 5 the void is missing, so the coke chest alone looks unbalanced there (its tar has nowhere to go), and the shortcut proves nothing. Yet every scenario of the real sheet balances.

**One recipe for every scenario.** The shortcut builds the plan of every scenario from fixed pieces: the plan for "all chests full", plus one piece for each requesting chest. Now let an LP choose the pieces instead. In the example:
* the base piece (all chests full) runs nothing;
* the coke piece runs coking 1 and the void 1;
* the resin piece runs resin 1 and tar from oil 1.

Every scenario adds the pieces of its requesting chests, and each of the four scenarios balances; with both chests requesting, the void runs at 1, within its machines. So every scenario balances, proven by three pieces. With $N$ chests, $N + 1$ pieces stand for all $2^N$ scenarios.

How does the LP check all scenarios at once? Look at one good. Its balance in a scenario is the balance of the base piece plus that of each requested piece. The worst scenario for this good is easy to find: request exactly the chests whose pieces push the balance the wrong way. So for each good the LP only needs one inequality: "the base piece, plus every piece that pushes the wrong way, is still fine". The LP then finds the pieces that give every chest the largest share λ in every scenario. If λ = 100%, every scenario balances, proven. If λ = 80%, no scenario slows down below 80%, proven, whatever the pieces were. (The pieces may also *take back* part of the base piece, for example when a requesting chest takes the by-product that the base piece had to void.)

**Easy chests can stay full.** If a chest's piece from the copy of section 5 already balances (within the rounding errors), requesting that chest can never hurt: its piece fits on top of any plan. So YAFC leaves these easy chests full and gives pieces only to the hard ones, which keeps the LP small.

**Splitting the scenarios into groups.** Pieces that stay the same in every scenario can be too rigid: the best piece for the coke chest may depend on whether the resin chest requests. So YAFC splits the scenarios into two groups, one with the resin chest full and one with it requesting, and solves the LP for each group separately, with its own pieces. A group gets a share at least as good as before the split, and a group can be split again. A group with all chests fixed is a single scenario, and its share is exact. This is *branch and bound*, the classic way to search a huge tree without visiting most of it:
* the proven share is the lowest share of all groups, and it only rises;
* YAFC always splits the group with the lowest share, the weak spot of the proof;
* it splits on the chest that matters most for that group. The LP tells which one: every LP comes with *prices* (its dual solution), one per inequality, which say how much the result would gain if that inequality were relaxed a little. From them YAFC estimates how much the share would gain if a chest were fixed full, or fixed requesting;
* it closes a group when it finds a scenario in it as bad as the group's share: the share is then exact there, and splitting further would gain nothing. The prices also point to that scenario. A scenario found this way may be a worse slowdown than the one known; then it becomes the witness.

When all groups are closed, the proven share has met the worst slowdown: the witness is proven to be the worst one. Or the share has reached 100%: every scenario balances.

**Trust, but verify.** The LP solver computes with rounding errors, so YAFC does not take the share from it. The pieces are explicit numbers, so for every group YAFC computes the worst imbalance of the pieces directly, good by good, as in section 5, and lowers the share until the imbalance fits. The LP may use only half of the allowed imbalance, so that its rounding errors fit into the other half.

**How long does it take?** The question is still hard, so the number of groups can grow very large. In practice the first LP is often already exact, and on the sample sheets most narrowings ended within a minute, the others within a few minutes, unless no scenario as bad as the bound was known. YAFC does not stop it after some time: the bound is useful while it rises, and an edit of the sheet starts a new analysis anyway.

**Another way.** A mixed-integer program, with one yes/no variable per chest, can search all scenarios at once too; chemical engineers know it as the *flexibility test* of a process plant. It was tried, but it needs a native solver, its tolerances limit the smallest imbalance that it can prove absent, and it gives no proven bound before it ends.

## 7. Making the answer readable

An unbalanced scenario that a search finds is often a strange one: in a test on the sample sheet, 48 of its 49 chests were full. That is a correct but useless example. So YAFC simplifies it: it switches the full chests back to requesting, one at a time, and keeps each change if the scenario is still unbalanced. In that test 5 full chests were left. Switching a chest to requesting can create an imbalance as well as remove one. In the tar factory, "both chests full" balances (nothing runs), but switching the coke chest to requesting gives "only the resin chest full", a deadlock. So a chest that had to stay full early on might be switchable after later changes, and YAFC repeats the round until nothing changes. In the result, no single full chest can be switched back any more. It is still not necessarily the smallest possible example (finding that would be another hard search), but it has few full chests, and it looks like the sheet that the player knows.

A stall is simplified for the chest that stalls: a change is kept if that chest still gets nothing. Opening a chest only adds options, so here one round suffices. A slowdown is simplified only as long as its share does not rise, so the simpler example is as bad as the one found. Among several stalls, YAFC shows the one with the fewest full chests.

## 8. Worst-case machine counts: a harder question

The second question is how many machines each row needs in the worst scenario, and how much of each good flows. Here YAFC answers with the *cheapest* plan of each scenario, because that is the plan the sheet shows.

Recall the tar factory with the two recipes added in section 5:
* **coking** makes 1 coke and 1 tar; **resin** turns 1 tar into 1 resin;
* the **tar void** destroys tar (cheap); **tar from oil** makes tar (more expensive);
* the coke chest and the resin chest want 1 per second each.

The base scenario (both chests requesting) needs no void and no oil: the tar from coking goes to resin. With the resin chest full, the void destroys 1 tar per second; with the coke chest full, oil makes 1 tar per second for the resin. So both rows are 0 in the base scenario and 1 in their worst case, `0 ^1` on the sheet.

**Why there is no shortcut this time.** "The largest rate of a row in the cheapest plan, over all scenarios" is a question on two levels: an inner level, where YAFC picks the cheapest plan, and an outer level, where we look for the scenario that makes the row largest. The question of section 6 (is any scenario unbalanced?) is already hard in general, and this one has no equivalent of the single-chest shortcut, because the cheapest plan does not add up like the imbalance does: the cheapest plan for two chests is not the sum of the cheapest plans for each.

**A good search instead.** So YAFC searches cleverly and says honestly "worst case found":
1. It evaluates the base scenario and the scenarios that the player looked at.
2. It evaluates every scenario that differs from "all requesting" or from "all full" in at most two chests: about 2450 scenarios for 49 chests.
3. It follows the slopes. Around a scenario, the cheapest plan changes linearly with the chest amounts, as long as it uses the same recipes (it is *piecewise linear*). So YAFC nudges each chest by 1% and watches how every row reacts. For the void row of the tar factory, more coke means more void (the slope is +1), and more resin means less void (−1). To make the void as large as possible, the coke chest should request and the resin chest should be full, which is exactly the worst case. For every row, YAFC jumps to the scenario in which every chest goes the way that makes that row larger, and repeats from every scenario that raised some row's maximum. This is a local search guided by a linearisation; the proposal calls it the *Jacobian-guided search* (the Jacobian is the table of these slopes, one per row and chest).

On random test networks, this search found the true worst case for 99% of the rows. On the balanced variant of the sample sheet it matched a full enumeration of chest subsets, and the slope phase raised 120 rows above what the simple scenarios found.

**What the numbers mean.** Each row's worst case comes from its own scenario, so the worst cases do not form one plan: on the sample sheet (with its imbalance fixed) they add up to 1990 buildings, against 1432 in the base scenario. A different question would be "what is the smallest set of machines that copes with every scenario?" That is a *robust optimisation* problem, harder still; its exact methods were tried and took far too long.

## 9. Further reading

Textbooks:
* J. Matoušek, B. Gärtner, *Understanding and Using Linear Programming*, Springer (2007). A short, friendly introduction to LP and duality.
* R. J. Vanderbei, *Linear Programming: Foundations and Extensions*, 5th ed., Springer (2020). The simplex method, duality and much more.
* S. Boyd, L. Vandenberghe, *Convex Optimization*, Cambridge University Press (2004), freely available online. Convex functions and duality.

The research behind this feature:
* J. Farkas, *Theorie der einfachen Ungleichungen*, Journal für die reine und angewandte Mathematik 124 (1902): Farkas' lemma, the root of LP duality.
* J. Rohn, *Strong solvability of interval linear programming problems*, Computing 26 (1981), and J. Rohn, *Solvability of systems of interval linear equations and inequalities*, chapter 2 of M. Fiedler et al., *Linear Optimization Problems with Inexact Data*, Springer (2006): why corners are enough.
* K. P. Halemane, I. E. Grossmann, *Optimal process design under uncertainty*, AIChE Journal 29 (1983), and R. E. Swaney, I. E. Grossmann, *An index for operational flexibility in chemical process design. Part I*, AIChE Journal 31 (1985): the flexibility test.
* Q. Zhang, I. E. Grossmann, R. M. Lima, *On the relation between flexibility analysis and robust optimization for linear systems*, AIChE Journal 62 (2016): the flexibility test through duality, and its relation to robust optimisation.
* A. Ben-Tal, A. Goryashko, E. Guslitzer, A. Nemirovski, *Adjustable robust solutions of uncertain linear programs*, Mathematical Programming 99 (2004): plans that follow the scenario linearly, the "pieces" of section 6.
* K. Postek, D. den Hertog, *Multistage adjustable robust mixed-integer optimization via iterative splitting of the uncertainty set*, INFORMS Journal on Computing 28 (2016): splitting the scenarios into groups, guided by the scenarios that bind.
* V. Gabrel, C. Murat, N. Remli, *Linear programming with interval right hand sides*, International Transactions in Operational Research 17 (2010), and M. Hladík, *The worst case finite optimal value in interval linear programming*, Croatian Operational Research Review 9 (2018): why the question of unbalanced scenarios is hard in general.
* B. Zeng, L. Zhao, *Solving two-stage robust optimization problems using a column-and-constraint generation method*, Operations Research Letters 41 (2013): the robust design method that was tried.
