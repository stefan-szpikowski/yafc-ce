# Round 5: per-type deadlock thresholds (items, fluids, energy)

Question: with thresholds per link type combined as "Σ_ℓ (s⁺ + s⁻) / θ_ℓ above 1", do SCIP (Stage A) and GLOP (Stage B) stay correct?
Sheet: fabryka.yafc, page "New page" (233 item rows, 90 fluid rows, 1 energy row; all 49 chests are items).

Two ways to apply the same weights were measured:
* **normalised**: rows weighted with 1 / θ (θ per second, so weights 3600 for 1/h), threshold 1;
* **relative**: rows weighted with θ_item / θ (item rows keep the weight 1), threshold θ_item. With equal thresholds this is exactly the
  unweighted baseline of rounds 1 to 4.

## Summary
| Configuration | Stage A witness | MILP vs brute force (2^10) | Proof 10 / 20 chests | Stage B time | Stage B classification |
|---|---|---|---|---|---|
| baseline (unweighted, 1/h) | genuine, 0.6 s | agree | 0.3 s / 80 s | 52 s | correct (4 "false" deadlocks were ABNORMAL in the primal reference LP; correct with the dual simplex) |
| normalised, equal thresholds | genuine, 0.7 s | agree | 0.1 s / 20 s | did not finish in 17 min | **wrong**: on the simple states alone 6 missed deadlocks (phase-1 LP ABNORMAL → NaN) |
| relative, fluids ×100 | genuine, 0.04 s | agree | 0.07 s / 0.06 s | 46 s | correct |
| relative, fluids ×10000 | genuine, 0.4 s | agree | 0.6 s / 119 s | 84 s | correct |
| relative, fluids ×0.01 | genuine, 0.4 s | agree | 0.6 s / not proven in 120 s | 54 s | correct |

Conclusions:
1. SCIP is correct with all weightings (every witness confirmed by the phase-1 LP, the MILP agrees with brute force).
2. GLOP is not: multiplying the rows by 3600 makes its absolute tolerances 3600 times stricter relative to the data, the warm-started dual
   simplex returns ABNORMAL, and Stage B stalls. Use the **relative** weights (item rows weight 1, threshold θ_item in the links' units).
3. The phase-1 LP must use the dual simplex: the primal simplex returned ABNORMAL for 4 states of the baseline.
4. A phase-1 result that is not OPTIMAL (NaN) must never be read as "no deadlock" (the benchmark's evaluator did that; it caused the
   missed deadlocks of the normalised run).
5. The proof time depends strongly on the thresholds (fluids ×100: 20 chests in 0.06 s; fluids ×0.01: not proven in 120 s), because it
   depends on how close the largest Φ comes to the threshold. Stage B time grows with the number of states below the threshold (×10000:
   2192 sized below the threshold instead of 1050, 84 s).

Raw output of the runs follows (the normalised Stage B run was stopped after 17 minutes; its diagnostics come from a run of the simple
states only, `--max-solves 0`). The relative Stage B times of the separate run `--only thresholds-b --configs 5,6,7` (47.9, 85.8 and
57.5 s) were measured with another benchmark process on the second core.

## Run 1: --only thresholds, configurations 0 and 1 (stopped during the Stage B of configuration 1)
## SCIP smoke test
Solver.CreateSolver("SCIP"): OK, version: SCIP 10.0.0 [LP solver: SoPlex 8.0.0]
Tiny MIP: status OPTIMAL, value 5 (expected OPTIMAL, 5), x = 1, y = 2
Interrupt: InterruptSolve() returned True; solve status FEASIBLE, returned 1.2 ms after the interrupt (interrupt sent at 1.00 s).

## Page "New page"
Normal Yafc solve: OK
### Sheet
Columns (recipes): 322, fixed buildings: 0; rows (links): 325, constrained: 324 (= 320, ≥ 4, ≤ 0); non-zeros: 1407.
Chests (desired products of the root table): 49; excluded (free row): 0 ; nested links with an amount (kept constant): 0.
Chest kinds: Equal 49; Max from 0.001 to 2.
|coefficient| from 0.003 to 4E+03 (ratio 1.33E+06); largest ratio within one row: 1.33E+04 (ash@normal_recipe); rows with ratio > 1e3: 4.
### Reproduction of the normal solve (all chests at Max)
Status OPTIMAL, solve 1.7 ms. Recipes per second vs the normal solve: 322 columns, largest relative difference 0.
Unlinked goods flows vs the root table summary: 10 goods, largest relative difference 9.39E-08.
### Round 5: per-type thresholds
Constrained rows by type: Item 233, Fluid 90, Energy 1; chests by type: Item 49.
### baseline: unweighted, threshold 1/h (deadlock: Φ > 0.0002778)
First witness, all chests: FEASIBLE, 0.597 s, nodes 1; MILP Φ 0.0023826, phase-1 LP Φ 0.0023826 (OPTIMAL) → GENUINE deadlock.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.002383/s
Max Φ, all chests (60 s limit): FEASIBLE, Φ 0.0087452, bound 0.0104, 60.002 s, nodes 96068; phase-1 LP Φ of its witness 0.0087452 (relative difference 3.94E-12).
Subset of 10 chests: MILP max Φ 1.9082E-17 (OPTIMAL, 0.316 s), brute force max Φ 3.43422E-16 (0 deadlocked states, 0 failed LPs) → AGREE; first witness INFEASIBLE → AGREES on deadlock yes/no.
Proof, 10 chests: PROVEN: no deadlock; OPTIMAL, Φ 0, bound 0.000168, 0.316 s, nodes 351.
Proof, 20 chests: PROVEN: no deadlock; OPTIMAL, Φ 5.551E-15, bound 0.0001164, 79.509 s, nodes 253360.
Stage B: simple states in 10.96 s; total 10216 states + 9310 perturbations in 52.90 s; deadlocks 778; sized below the threshold 1050; not sized 7.
    Check of 10216 classifications against the exact phase-1 LP: false deadlocks 4, missed deadlocks 0; imbalance above the smallest possible in 0 states (largest excess 0/h).
### normalised: items 1/h, fluids 1/h, energy 1 MJ/h (deadlock: Φ > 1)
First witness, all chests: FEASIBLE, 0.745 s, nodes 15; MILP Φ 2.8894, phase-1 LP Φ 2.8894 (OPTIMAL) → GENUINE deadlock.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.0008026/s
Max Φ, all chests (60 s limit): FEASIBLE, Φ 31.483, bound 55.297, 60.002 s, nodes 117828; phase-1 LP Φ of its witness 31.483 (relative difference 1.51E-14).
Subset of 10 chests: MILP max Φ 0 (OPTIMAL, 0.843 s), brute force max Φ 1.49012E-08 (0 deadlocked states, 0 failed LPs) → AGREE; first witness INFEASIBLE → AGREES on deadlock yes/no.
Proof, 10 chests: PROVEN: no deadlock; OPTIMAL, Φ 1.421E-13, bound 0.5115, 0.137 s, nodes 54.
Proof, 20 chests: PROVEN: no deadlock; OPTIMAL, Φ 0, bound 0.9513, 20.293 s, nodes 39601.

## Run 2: --only thresholds-b --configs 0,1 (Stage B checked with the primal and the dual phase-1 LP; stopped during configuration 1)
### baseline: unweighted, threshold 1/h (deadlock: Φ > 0.0002778)
Stage B: simple states in 10.48 s; total 10216 states + 9310 perturbations in 51.71 s; LP solves: normal 19526 (avg 1.11 ms), phase-1 3233 (avg 6.63 ms), limited 2451 (avg 3.18 ms); normal solution above the threshold 14; deadlocks 778; sized below the threshold 1050; not sized 7.
    Check of 10216 classifications: against the primal phase-1 LP false deadlocks 4, missed 0; against the dual phase-1 LP false deadlocks 0, missed 0; primal and dual disagree in 4 states.
      Stage B 0.00032365, primal NaN (ABNORMAL), dual 0.00032365 (OPTIMAL)
      Stage B 0.000294224, primal NaN (ABNORMAL), dual 0.000294224 (OPTIMAL)
      Stage B 0.000330003, primal NaN (ABNORMAL), dual 0.000330003 (OPTIMAL)
      Stage B 0.000399382, primal NaN (ABNORMAL), dual 0.000399382 (OPTIMAL)
### normalised: items 1/h, fluids 1/h, energy 1 MJ/h (deadlock: Φ > 1)

## Run 3: --only thresholds-b --configs 1 --max-solves 0 (normalised, simple states only)
### normalised: items 1/h, fluids 1/h, energy 1 MJ/h (deadlock: Φ > 1)
Stage B: simple states in 10.60 s; total 2452 states + 0 perturbations in 10.60 s; LP solves: normal 2452 (avg 1.05 ms), phase-1 987 (avg 5.83 ms), limited 648 (avg 3.24 ms); normal solution above the threshold 4; deadlocks 339; sized below the threshold 635; not sized 13.
    Check of 2452 classifications: against the primal phase-1 LP false deadlocks 2, missed 6; against the dual phase-1 LP false deadlocks 1, missed 6; primal and dual disagree in 3 states.
      Stage B NaN, primal 1.38907 (OPTIMAL), dual 1.38907 (OPTIMAL)
      Stage B 23.8228, primal 23.8228 (OPTIMAL), dual NaN (ABNORMAL)
      Stage B NaN, primal 22.8967 (OPTIMAL), dual 22.8967 (OPTIMAL)
      Stage B NaN, primal 24.7488 (OPTIMAL), dual 24.7488 (OPTIMAL)
      Stage B NaN, primal 22.8967 (OPTIMAL), dual 22.8967 (OPTIMAL)
      Stage B NaN, primal 22.8967 (OPTIMAL), dual 22.8967 (OPTIMAL)

## Run 4: --only thresholds --configs 5,6,7 (relative weights)
### relative, fluids 100/h (ratio 100) (deadlock: Φ > 0.0002778)
First witness, all chests: FEASIBLE, 0.036 s, nodes 1; MILP Φ 0.0023562, phase-1 LP Φ 0.0023562 (OPTIMAL) → GENUINE deadlock.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.002356/s
Max Φ, all chests (60 s limit): FEASIBLE, Φ 0.0087452, bound 0.010875, 60.002 s, nodes 110794; phase-1 LP Φ of its witness 0.0087452 (relative difference 1.13E-12).
Subset of 10 chests: MILP max Φ 5.20417E-18 (OPTIMAL, 0.046 s), brute force max Φ 7.94411E-15 (0 deadlocked states, 0 failed LPs) → AGREE; first witness INFEASIBLE → AGREES on deadlock yes/no.
Proof, 10 chests: PROVEN: no deadlock; OPTIMAL, Φ 4.97E-10, bound 0.0001356, 0.065 s, nodes 1.
Proof, 20 chests: PROVEN: no deadlock; OPTIMAL, Φ 0, bound 0.0002024, 0.056 s, nodes 1.
Stage B: simple states in 10.45 s; total 9416 states + 8624 perturbations in 45.82 s; LP solves: normal 18040 (avg 1.10 ms), phase-1 2877 (avg 6.46 ms), limited 2148 (avg 3.12 ms); normal solution above the threshold 11; deadlocks 726; sized below the threshold 984; not sized 5.
    Check of 9416 classifications: against the primal phase-1 LP false deadlocks 0, missed 0; against the dual phase-1 LP false deadlocks 0, missed 0; primal and dual disagree in 0 states.
### relative, fluids 10000/h (ratio 10000) (deadlock: Φ > 0.0002778)
First witness, all chests: FEASIBLE, 0.409 s, nodes 1; MILP Φ 0.00046916, phase-1 LP Φ 0.00046916 (OPTIMAL) → GENUINE deadlock.
  Unbalanced links in the phase-1 solution (1): molten-tin@normal_recipe shortage 4.692/s
Max Φ, all chests (60 s limit): FEASIBLE, Φ 0.0012395, bound 0.0035123, 60.002 s, nodes 92933; phase-1 LP Φ of its witness 0.0012394 (relative difference 2.02E-05).
Subset of 10 chests: MILP max Φ 2.55351E-15 (OPTIMAL, 0.416 s), brute force max Φ 6.92787E-17 (0 deadlocked states, 0 failed LPs) → AGREE; first witness INFEASIBLE → AGREES on deadlock yes/no.
Proof, 10 chests: PROVEN: no deadlock; OPTIMAL, Φ 1.388E-17, bound 4.567E-05, 0.567 s, nodes 1419.
Proof, 20 chests: PROVEN: no deadlock; OPTIMAL, Φ 3.428E-15, bound 0.000259, 119.185 s, nodes 435011.
Stage B: simple states in 13.11 s; total 10070 states + 8575 perturbations in 84.38 s; LP solves: normal 18645 (avg 1.11 ms), phase-1 5789 (avg 7.00 ms), limited 5227 (avg 4.31 ms); normal solution above the threshold 38; deadlocks 539; sized below the threshold 2192; not sized 11.
    Check of 10070 classifications: against the primal phase-1 LP false deadlocks 0, missed 0; against the dual phase-1 LP false deadlocks 0, missed 0; primal and dual disagree in 0 states.
### relative, fluids 0.01/h (ratio 0.01) (deadlock: Φ > 0.0002778)
First witness, all chests: FEASIBLE, 0.366 s, nodes 1; MILP Φ 0.0010831, phase-1 LP Φ 0.0010831 (OPTIMAL) → GENUINE deadlock.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.001083/s
Max Φ, all chests (60 s limit): FEASIBLE, Φ 0.0087275, bound 0.12174, 60.002 s, nodes 99542; phase-1 LP Φ of its witness 0.0087275 (relative difference 1.06E-13).
Subset of 10 chests: MILP max Φ 1.27793E-11 (OPTIMAL, 1.018 s), brute force max Φ 1.46198E-16 (0 deadlocked states, 0 failed LPs) → AGREE; first witness INFEASIBLE → AGREES on deadlock yes/no.
Proof, 10 chests: PROVEN: no deadlock; OPTIMAL, Φ 4.441E-16, bound 0.0002274, 0.603 s, nodes 1019.
Proof, 20 chests: no deadlock found, NOT proven; FEASIBLE, Φ 5.551E-17, bound 0.002723, 120.005 s, nodes 326438.
Stage B: simple states in 11.19 s; total 9964 states + 9065 perturbations in 53.57 s; LP solves: normal 19029 (avg 1.12 ms), phase-1 3203 (avg 6.83 ms), limited 2384 (avg 4.05 ms); normal solution above the threshold 19; deadlocks 813; sized below the threshold 1024; not sized 22.
    Check of 9964 classifications: against the primal phase-1 LP false deadlocks 0, missed 0; against the dual phase-1 LP false deadlocks 0, missed 0; primal and dual disagree in 0 states.
