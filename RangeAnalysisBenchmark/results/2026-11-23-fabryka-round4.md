# Range analysis benchmark
Date: 2026-11-23 05:47, project: fabryka.yafc, data: /home/user/testdata/Factorio/data, mods: /home/user/testdata/Factorio/mods
Settings: BenchmarkSettings { pageFilter = New page, milpTime = 00:02:00, maxSolves = 20000, subsetSize = 10, subsets = 3, randomCorners = 500, seed = 1, thresholdPerHour = 1, scaleRows = False, only = round4 }
Loaded in 3.0 s, errors: None.

## SCIP smoke test
Solver.CreateSolver("SCIP"): OK, version: SCIP 10.0.0 [LP solver: SoPlex 8.0.0]
Tiny MIP: status OPTIMAL, value 5 (expected OPTIMAL, 5), x = 1, y = 2
Interrupt: InterruptSolve() returned True; solve status FEASIBLE, returned 0.3 ms after the interrupt (interrupt sent at 1.00 s).

## Page "New page"
Normal Yafc solve: OK
### Sheet
Columns (recipes): 322, fixed buildings: 0; rows (links): 325, constrained: 324 (= 320, ≥ 4, ≤ 0); non-zeros: 1407.
Chests (desired products of the root table): 49; excluded (free row): 0 ; nested links with an amount (kept constant): 0.
Chest kinds: Equal 49; Max from 0.001 to 2.
|coefficient| from 0.003 to 4E+03 (ratio 1.33E+06); largest ratio within one row: 1.33E+04 (ash@normal_recipe); rows with ratio > 1e3: 4.
### Reproduction of the normal solve (all chests at Max)
Status OPTIMAL, solve 1.6 ms. Recipes per second vs the normal solve: 322 columns, largest relative difference 0.
Unlinked goods flows vs the root table summary: 10 goods, largest relative difference 9.39E-08.
### Stage B: deadlock checks compared (simple states + Jacobian, all chests)
Penalty per unit of imbalance: 1E+04 × largest recipe cost (358).
GLOP parameters: default (primal simplex)
  None: simple states 2452 in 2.67 s; total 7410 states + 7840 perturbations in 18.11 s. LP solves: normal 15250 (avg 1.16 ms), phase-1 0 (avg -), slack/penalty 0 (avg -). Deadlocks 0; not sized 1186; sized with an imbalance below the threshold 0; normal solution above the threshold 0; normal LP solved a deadlock 0.
  StrictLp: simple states 2452 in 17.95 s; total 7410 states + 7840 perturbations in 75.74 s. LP solves: normal 15250 (avg 1.19 ms), phase-1 7410 (avg 7.72 ms), slack/penalty 0 (avg -). Deadlocks 527; not sized 659; sized with an imbalance below the threshold 0; normal solution above the threshold 0; normal LP solved a deadlock 0.
    Check of 7410 classifications against the exact phase-1 LP: false deadlocks 0, missed deadlocks 0; imbalance above the smallest possible in 0 states (largest excess 0/h).
  Residual: simple states 2452 in 45.46 s; total 7126 states + 8526 perturbations in 62.61 s. LP solves: normal 15652 (avg 1.15 ms), phase-1 1147 (avg 7.30 ms), slack/penalty 661 (avg 54.28 ms). Deadlocks 486; not sized 8; sized with an imbalance below the threshold 653; normal solution above the threshold 9; normal LP solved a deadlock 0.
    Check of 7126 classifications against the exact phase-1 LP: false deadlocks 0, missed deadlocks 0; imbalance above the smallest possible in 0 states (largest excess 0/h).
  ResidualPenalty: simple states 2452 in 9.94 s; total 7294 states + 9016 perturbations in 27.80 s. LP solves: normal 16310 (avg 1.15 ms), phase-1 0 (avg -), slack/penalty 1147 (avg 7.58 ms). Deadlocks 489; not sized 2; sized with an imbalance below the threshold 656; normal solution above the threshold 7; normal LP solved a deadlock 0.
    Check of 7292 classifications against the exact phase-1 LP: false deadlocks 2, missed deadlocks 0; imbalance above the smallest possible in 168 states (largest excess 0.273/h).
  Penalty: simple states 2452 in 15.86 s; total 8471 states + 10290 perturbations in 79.58 s. LP solves: normal 10290 (avg 1.14 ms), phase-1 0 (avg -), slack/penalty 8471 (avg 7.95 ms). Deadlocks 541; not sized 3; sized with an imbalance below the threshold 654; normal solution above the threshold 0; normal LP solved a deadlock 0.
    Check of 8468 classifications against the exact phase-1 LP: false deadlocks 1, missed deadlocks 0; imbalance above the smallest possible in 173 states (largest excess 0.273/h).
GLOP parameters: use_dual_simplex:true
  None (dual): simple states 2452 in 2.56 s; total 7413 states + 7840 perturbations in 17.49 s. LP solves: normal 15253 (avg 1.13 ms), phase-1 0 (avg -), slack/penalty 0 (avg -). Deadlocks 0; not sized 1186; sized with an imbalance below the threshold 0; normal solution above the threshold 0; normal LP solved a deadlock 0.
  StrictLp (dual): simple states 2452 in 15.91 s; total 7413 states + 7840 perturbations in 76.30 s. LP solves: normal 15253 (avg 1.14 ms), phase-1 7413 (avg 7.90 ms), slack/penalty 0 (avg -). Deadlocks 529; not sized 657; sized with an imbalance below the threshold 0; normal solution above the threshold 0; normal LP solved a deadlock 0.
    Check of 7413 classifications against the exact phase-1 LP: false deadlocks 0, missed deadlocks 0; imbalance above the smallest possible in 0 states (largest excess 0/h).
  Residual (dual): simple states 2452 in 10.43 s; total 7129 states + 8526 perturbations in 27.30 s. LP solves: normal 15655 (avg 1.11 ms), phase-1 1147 (avg 6.48 ms), slack/penalty 659 (avg 3.28 ms). Deadlocks 488; not sized 6; sized with an imbalance below the threshold 653; normal solution above the threshold 9; normal LP solved a deadlock 0.
    Check of 7129 classifications against the exact phase-1 LP: false deadlocks 0, missed deadlocks 0; imbalance above the smallest possible in 0 states (largest excess 0/h).
  ResidualPenalty (dual): simple states 2452 in 8.40 s; total 7297 states + 9016 perturbations in 25.60 s. LP solves: normal 16313 (avg 1.08 ms), phase-1 0 (avg -), slack/penalty 1147 (avg 6.59 ms). Deadlocks 489; not sized 1; sized with an imbalance below the threshold 657; normal solution above the threshold 7; normal LP solved a deadlock 0.
    Check of 7296 classifications against the exact phase-1 LP: false deadlocks 1, missed deadlocks 0; imbalance above the smallest possible in 169 states (largest excess 0.273/h).
  Penalty (dual): simple states 2452 in 13.51 s; total 8469 states + 10290 perturbations in 78.86 s. LP solves: normal 10290 (avg 1.09 ms), phase-1 0 (avg -), slack/penalty 8469 (avg 7.93 ms). Deadlocks 543; not sized 0; sized with an imbalance below the threshold 655; normal solution above the threshold 0; normal LP solved a deadlock 0.
    Check of 8469 classifications against the exact phase-1 LP: false deadlocks 1, missed deadlocks 0; imbalance above the smallest possible in 173 states (largest excess 0.273/h).
  Worst-case recipes per second, None vs StrictLp: higher in 0 columns, lower in 0 columns.
  Worst-case recipes per second, Residual vs StrictLp: higher in 1 columns, lower in 36 columns.
  Worst-case recipes per second, ResidualPenalty vs StrictLp: higher in 0 columns, lower in 36 columns.
  Worst-case recipes per second, Penalty vs StrictLp: higher in 1 columns, lower in 36 columns.
  Worst-case recipes per second, None (dual) vs StrictLp: higher in 0 columns, lower in 0 columns.
  Worst-case recipes per second, StrictLp (dual) vs StrictLp: higher in 0 columns, lower in 0 columns.
  Worst-case recipes per second, Residual (dual) vs StrictLp: higher in 1 columns, lower in 36 columns.
  Worst-case recipes per second, ResidualPenalty (dual) vs StrictLp: higher in 0 columns, lower in 36 columns.
  Worst-case recipes per second, Penalty (dual) vs StrictLp: higher in 1 columns, lower in 36 columns.

## Round 4b: Residual (dual) after the fix of the Jacobian perturbations (SolvePoint), vs StrictLp (dual)
GLOP parameters: use_dual_simplex:true
  StrictLp (dual): simple states 2452 in 15.73 s; total 7413 states + 7840 perturbations in 74.63 s. LP solves: normal 15253 (avg 1.11 ms), phase-1 7413 (avg 7.73 ms), slack/penalty 0 (avg -). Deadlocks 529; not sized 657; sized with an imbalance below the threshold 0; normal solution above the threshold 0; normal LP solved a deadlock 0.
    Check of 7413 classifications against the exact phase-1 LP: false deadlocks 0, missed deadlocks 0; imbalance above the smallest possible in 0 states (largest excess 0/h).
  Residual (dual): simple states 2452 in 10.19 s; total 10216 states + 9310 perturbations in 51.48 s. LP solves: normal 19526 (avg 1.11 ms), phase-1 3233 (avg 6.59 ms), slack/penalty 2451 (avg 3.16 ms). Deadlocks 778; not sized 7; sized with an imbalance below the threshold 1050; normal solution above the threshold 14; normal LP solved a deadlock 0.
    Check of 10216 classifications against the exact phase-1 LP: false deadlocks 0, missed deadlocks 0; imbalance above the smallest possible in 0 states (largest excess 0/h).
  Worst-case recipes per second, Residual (dual) vs StrictLp (dual): higher in 40 columns, lower in 1 columns; in 0 of the lower columns, the StrictLp (dual) maximum comes from a solution whose own imbalance is above the threshold.
    coke-co2@normal: 0.576 vs 0.5763 (imbalance of the StrictLp (dual) solution 1.611E-08/h; of the Residual (dual) solution 1.002E-08/h)

## Round 4b before the fix (perturbations with the normal LP only)
  Residual (dual): simple states 2452 in 10.30 s; total 7129 states + 8526 perturbations in 27.00 s. LP solves: normal 15655 (avg 1.09 ms), phase-1 1147 (avg 6.41 ms), slack/penalty 659 (avg 3.21 ms). Deadlocks 488; not sized 6; sized with an imbalance below the threshold 653; normal solution above the threshold 9; normal LP solved a deadlock 0.
    Check of 7129 classifications against the exact phase-1 LP: false deadlocks 0, missed deadlocks 0; imbalance above the smallest possible in 0 states (largest excess 0/h).
  Worst-case recipes per second, Residual (dual) vs StrictLp (dual): higher in 1 columns, lower in 36 columns; in 0 of the lower columns, the StrictLp (dual) maximum comes from a solution whose own imbalance is above the threshold.
    iron-oxide-smelting@normal: 0.1646 vs 0.4907 (imbalance of the StrictLp (dual) solution 2.802E-08/h; of the Residual (dual) solution 4.019E-07/h)
    full-render-cottongut@normal: 1.123 vs 1.25 (imbalance of the StrictLp (dual) solution 1.807E-08/h; of the Residual (dual) solution 1.038E-08/h)
    biomass-skin@normal: 1.114 vs 5.002 (imbalance of the StrictLp (dual) solution 1.807E-08/h; of the Residual (dual) solution 0.903/h)
    biomass-guts@normal: 1.392 vs 6.253 (imbalance of the StrictLp (dual) solution 1.807E-08/h; of the Residual (dual) solution 0.903/h)
    biomass-brain@normal: 2.422 vs 2.501 (imbalance of the StrictLp (dual) solution 1.807E-08/h; of the Residual (dual) solution 1.038E-08/h)
    biomass-mukmoux-fat@normal: 4.269 vs 6.252 (imbalance of the StrictLp (dual) solution 1.807E-08/h; of the Residual (dual) solution 9.833E-09/h)
    biomass-meat@normal: 4.811 vs 4.998 (imbalance of the StrictLp (dual) solution 1.807E-08/h; of the Residual (dual) solution 1.038E-08/h)
    biomass-blood@normal: 1.67 vs 7.502 (imbalance of the StrictLp (dual) solution 1.807E-08/h; of the Residual (dual) solution 0.903/h)
