# Full-load speed: the mathematics explained

This document explains the mathematics behind the *full-load speed* of YAFC's output chest mode (proposal #⟨issue of the full-load speed⟩). It continues [*Output chest mode: the mathematics explained*](OutputChestModeMathExplained.md) and uses its ideas and its example, the tar factory, without repeating them: plans that can be mixed and added, convexity (corners are enough), certificates (prices that prove an imbalance), and the search for worst cases.

The tar factory, briefly: **coking** makes 1 coke and 1 tar; **resin** turns 1 tar into 1 resin; a **tar void** destroys tar (cheap); **tar from oil** makes tar (expensive). The coke chest and the resin chest want up to 1 per second each, with Min 0.

## 1. The promise

Output chest mode sizes a factory so that every chest can get its Max *at the same time*. The full-load speed $\alpha$ (a percentage) replaces that by two promises:
* each chest reaches its **Max while all other chests are full**;
* when all chests request at once, each gets at least its **full-load amount** $g_i = \text{Min}_i + \alpha_i(\text{Max}_i - \text{Min}_i)$.

YAFC checks these scenarios: every chest full or at $g$, and each chest alone at its Max with all others full.

## 2. What the promise covers: a picture

Draw the amounts of two chests as a point: coke to the right, resin up. At 100% the factory must handle every point of the square up to (Max, Max). With a full-load speed, it must handle the small box up to $(g_\text{coke}, g_\text{resin})$, where both chests request, and the two points "coke alone at Max" and "resin alone at Max".

By the convexity argument of the first document, a factory that handles these points also handles every *mix* of them: everything inside their **convex hull**, the shape that a rubber band would take around them. A mix is, for example, "coke alone half of the time, resin alone the other half", or a slowly filling chest.

Full-load speed 25%:
```
 resin
  Max *.
      |  '.
      |     '.
   g  +--+     '.
      |  |        '.
      +--+-----------* coke
      0  g          Max
```
Full-load speed 75%:
```
 resin
  Max *.
      |   ' - .
   g  +---------*
      |         | '.
      |         |   '.
      +---------+-----* coke
      0         g    Max
```

At 25% the small box lies inside the triangle of the two "alone" points: the promise "both at 25%" costs no capacity at all, because "each alone a quarter of the time" already delivers it. At 75% the corner of the box sticks out, and the factory must be larger. With $N$ chests at the same setting $\alpha$ (and Min 0), the box stays inside as long as $N\alpha \le 1$.

## 3. Why low settings are cheap, and where the cost starts

Take a row that only feeds some chests, without by-products, so its rate is a sum of a fixed share of each chest's amount. Over the covered shape its largest rate is at one of the corners: either all chests at their full-load amounts, or one chest alone at its Max. If the row feeds $k$ chests that each need about the same rate $d$ of it at Max, these corners need $k\alpha d$ and $d$. So the row needs **no more than for a single chest** as long as $\alpha \le 1/k$.

Rows that feed few chests (the end of each production line) cost nothing extra up to large settings; rows that feed many chests (power, common intermediates) grow first. That is the shape measured on a 49-chest sheet whose Max values were set "for one chest at a time":

| Full-load speed | 0% | 10% | 25% | 50% | 100% |
|---|---|---|---|---|---|
| Sum of the worst-case building counts | 3377 | 3388 | 3446 | 4672 | 8432 |

The value at 0% is the price of reaching each Max at all.

**Why not also promise "one chest at Max while the others stay at $g$"?** That promise adds the points "coke at Max, resin at $g$" and "resin at Max, coke at $g$", outside the shape above, and the row of the example would then need $d + (k-1)\alpha d$: more than a single chest at *every* setting above 0, growing in a straight line with the setting, without the cheap start. That capacity would only help if one line took priority over all others, which the game does not guarantee anyway.

## 4. A surplus into a chest that is not full

A chest that is not full accepts more than it asks for. So a requesting chest below 100% takes anything from its full-load amount up to its Max: the chest's balance equation becomes a range, $g_i \le \text{delivered} \le \text{Max}_i$. If another line must make the chest's product as a by-product, that is not a deadlock any more. (A full chest still takes exactly Min.)

There is a catch. YAFC picks the cheapest plan, and with a range the cheapest plan often pushes a surplus into a chest only because that is a little cheaper by YAFC's costs, not because the factory needs it. On a sheet without deadlocks that changed the plan of the base scenario and raised the sum of the worst-case building counts by 11–13%. So every scenario is solved with the exact amounts first, and with the ranges only if that does not balance.

## 5. The deadlock search with a full-load speed

**The single-chest bound.** On a sheet whose only targets are the chests, the first document showed that the plans of single chests can be added. With $\rho_i$ the imbalance of chest $i$ alone at its Max (and $\rho_0$ that of "all chests full", 0 on such a sheet):
* a scenario with some chests at their full-load amounts is served by the sum of their single-chest plans, each scaled down to the fraction $\alpha_i$, with an imbalance of at most $\sum_i \alpha_i \rho_i$;
* a scenario with chest $k$ alone at its Max is served by its own plan, with an imbalance of at most $\rho_k$.

So no scenario is more unbalanced than $\rho_0 + \max(\sum_i \alpha_i\rho_i,\ \max_i \rho_i)$, and the same $N + 1$ LPs as before give a proof when this is within the threshold. (The ranges of section 4 can only lower an imbalance, so the bound computed with exact amounts stays valid.)

**A chest alone at its full-load amount** needs no check of its own. Its amounts are a mix of two scenarios that YAFC checks anyway: "all chests full" for a share $1-\alpha$ and "this chest alone at its Max" for a share $\alpha$. By convexity, its imbalance is at most the larger of theirs.

**The scenarios that the bound does not cover.** The scenarios with a chest alone at its Max are only $N$, so YAFC checks each of them directly (on a sheet that is not homogeneous, in the real model, with the ranges). If the bound is above the threshold and none of them deadlocks, YAFC cannot decide the scenarios in between, and it says "not proven", as in output chest mode. The search for the worst cases still evaluates these scenarios and reports every deadlock that it meets.

## 6. Design values

**The goal.** At 100%, the plan of the base scenario is what the player designs for: all chests at Max, the most that every line needs at once, and `^max` shows where full chests change the plan. Below 100% the plan of the base scenario (all chests at $g$) is too small for that role: a chest alone at its Max needs more. The design values should take over the role. They should satisfy three requirements:
1. nominal ≤ design ≤ `^max`: never less than the base scenario, never more than the worst case;
2. they should separate the capacity that the factory really needs from the capacity that only appears because other chests are full (a by-product that loses its consumer, a recipe switch), so that an orange `^max` far above the design value points at something worth changing;
3. they should be useful at every setting, also at low ones, where the full-load speed saves the most.

**First attempt: the plans of the chests alone.** "The largest of the base scenario and each chest alone at its Max" satisfies requirement 1, but it fails requirement 2. At 0% it *is* the worst case, so it never flags anything, and the plan of a chest alone contains exactly the reactions to the other chests being full.

In the tar factory at 25% ($g = 0.25$ per second for both chests):
* base scenario: coking 0.25, resin 0.25;
* coke alone at Max (resin full): coking 1, and the **void** destroys 1 tar per second, because the resin line is stopped;
* resin alone at Max (coke full): resin 1, and **tar from oil** makes 1 tar per second, because the coking line is stopped (its chest is full).

Both the void and the oil row reach 1 only "because another chest is full". But they are different. The void exists to get rid of a by-product: if the resin chest were not full, nothing would need it. The oil is a real need: resin alone at its Max needs tar, and it must come from somewhere while the coke chest is full.

**The clean plan.** For each chest alone at its Max, YAFC solves the same scenario once more, with one rule relaxed: every intermediate good may be produced in excess, for free, as if a perfect void were attached to every intermediate link. This *clean plan* has no reason to run a void, a sink or an expensive detour just to dispose of a surplus. It cannot create anything, though: an input that is missing is still missing, and a full chest still takes nothing.
* Coke alone, clean: coking 1, the tar overflows, void 0.
* Resin alone, clean: resin 1, oil 1 (overflow cannot make tar).

**The formula.** For every row, flow and link:

$$\text{design} = \max\Big(\text{base},\ \max_i \min(\text{clean}_i,\ \text{alone}_i)\Big).$$

The minimum with the real scenario "chest $i$ alone" keeps the design value at or below the worst case (requirement 1), even if the clean plan takes another route than the real one. The maximum with the base scenario keeps it at or above the nominal value.

In the tar factory: coking 1, resin 1, oil 1 and void 0. The void's `^max` (1) is far above its design value (0), so the sheet shows it in orange: with the resin chest full, the coking line needs a void, and the player may want to design for that (a buffer, another consumer of tar, or accepting the void). The oil row is not orange: it is a real need of the resin line.

**Why not split the plan into shares?** Another natural idea is to compute, for each chest, its *share* of the plan with all chests at Max, by nudging each chest's amount and measuring how the plan changed. The shares add up to the plan, and "the plan minus the shares of the other chests" looks like a natural clean plan. It fails on by-products: a full chest whose line *absorbs* a by-product of another line has a negative share, so subtracting it adds the disposal back. Whenever the by-product exactly matches the demand, which is common with whole-number recipes, a void that exists only because that chest is full leaks into the design value. The overflow plan has no such case, and it needs neither the nudging nor the plan with all chests at Max.

**At 100%.** The base scenario already asks every chest for its Max. On real sheets the design values then equal the nominal values on almost every row, so at 100% the sheet does not offer them as its main numbers. They still decide the color of `^max`. In the tar factory at 100% the void and the oil row both show `0 ^1`, but the design value of the oil row is 1 and that of the void 0, so only the void is orange.

## 7. The actual full-load speed

The capacity that YAFC finds for the chests alone can let all chests together run faster than the promised full-load amounts. After the analysis, one more LP measures it: with every row limited to its worst case, what is the largest $\lambda$ such that every chest gets $g_i + \lambda(\text{Max}_i - g_i)$ at the same time? $\lambda$ is a share of the part of the range above the full-load amount, so the sheet shows the result as a share of the whole range, $\alpha + \lambda(1-\alpha)$, which can be compared with the setting.

In the tar factory the answer is $\lambda = 1$, so the actual full-load speed is 100%: the coking and resin rows built for the chests alone, 1 per second each, also serve both chests at full speed at once, because the coking line feeds the resin line. On a Pyanodons test sheet with 49 chests sharing many rows, the actual full-load speed equalled the setting at 25% and 50% ($\lambda = 0$), and was 15% at the settings 0% and 10%: by section 2, the capacity for the chests alone already gives every chest a small share at once. It is shown as information only.

## 8. Further reading

The first document lists textbooks on linear programming, duality, convexity and integer programming. Two topics of this document in more depth:
* Convex hulls: S. Boyd, L. Vandenberghe, *Convex Optimization*, Cambridge University Press (2004), chapter 2, freely available online.
* The way the full-load speed treats demand, as a set of scenarios that the design must cover, is the idea of robust optimisation: A. Ben-Tal, L. El Ghaoui, A. Nemirovski, *Robust Optimization*, Princeton University Press (2009).
