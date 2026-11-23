# Range analysis benchmark
Date: 2026-11-23 05:15, project: fabryka.yafc, data: /home/user/testdata/Factorio/data, mods: /home/user/testdata/Factorio/mods
Settings: BenchmarkSettings { pageFilter = New page, milpTime = 00:02:00, maxSolves = 20000, subsetSize = 10, subsets = 3, randomCorners = 500, seed = 1, thresholdPerHour = 1, scaleRows = False, only = round3 }
Loaded in 3.2 s, errors: None.

## SCIP smoke test
Solver.CreateSolver("SCIP"): OK, version: SCIP 10.0.0 [LP solver: SoPlex 8.0.0]
Tiny MIP: status OPTIMAL, value 5 (expected OPTIMAL, 5), x = 1, y = 2
Interrupt: InterruptSolve() returned True; solve status FEASIBLE, returned 11.1 ms after the interrupt (interrupt sent at 1.00 s).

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
### Stage A with weighted rows: proof threshold Φ_w ≤ 6.94E-08 (= 1/h × smallest weight 0.00025)
  10 chests: first witness FEASIBLE in 0.001 s (unweighted Φ = 0/h, below the threshold); max Φ_w 3.643E-17, bound 3.643E-17, OPTIMAL, 0.474 s, nodes 1023 → PROVEN: no deadlock above 1/h.
  20 chests: first witness FEASIBLE in 0.001 s (unweighted Φ = 0/h, below the threshold); max Φ_w 1.978E-16, bound 1.978E-16, OPTIMAL, 14.558 s, nodes 32767 → PROVEN: no deadlock above 1/h.
  49 chests: first witness FEASIBLE in 0.001 s (unweighted Φ = 0/h, below the threshold); max Φ_w 0.001166, bound 0.001166, OPTIMAL, 49.192 s, nodes 60798 → not proven.
### Stage B: deadlock checks compared (simple states + Jacobian, all chests)
  None: simple states 2452 in 2.64 s; total 7410 states in 18.09 s (1.17 ms per state); LP solves 15250 (1.00 per solve point, 7840 perturbations); deadlocks 0; not sized 1186; sized below the threshold 0; residual above the threshold after a normal solve 0; normal LP solved a deadlocked state 0.
  StrictLp: simple states 2452 in 17.93 s; total 7410 states in 75.78 s (8.96 ms per state); LP solves 22660 (1.49 per solve point, 7840 perturbations); deadlocks 527; not sized 659; sized below the threshold 0; residual above the threshold after a normal solve 0; normal LP solved a deadlocked state 0.
  Residual: simple states 2452 in 45.44 s; total 7126 states in 62.54 s (7.39 ms per state); LP solves 17460 (1.12 per solve point, 8526 perturbations); deadlocks 486; not sized 8; sized below the threshold 653; residual above the threshold after a normal solve 9; normal LP solved a deadlocked state 0.
  Worst-case recipes per second, Residual vs StrictLp: higher in 1 columns, lower in 36 columns.
  Worst-case recipes per second, Residual vs None: higher in 1 columns, lower in 36 columns.
