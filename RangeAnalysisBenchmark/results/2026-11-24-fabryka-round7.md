# Range analysis benchmark
Date: 2026-11-24 20:18, project: fabryka.yafc, data: /home/user/testdata/Factorio/data, mods: /home/user/testdata/Factorio/mods
Settings: BenchmarkSettings { pageFilter = , milpTime = 00:02:00, maxSolves = 20000, subsetSize = 10, subsets = 3, randomCorners = 500, seed = 1, thresholdPerHour = 1, scaleRows = False, only = simultaneous, configurations = , simultaneous = System.Int32[] }
Loaded in 5.0 s, errors: None.

## SCIP smoke test
Solver.CreateSolver("SCIP"): OK, version: SCIP 10.0.0 [LP solver: SoPlex 8.0.0]
Tiny MIP: status OPTIMAL, value 5 (expected OPTIMAL, 5), x = 1, y = 2
Interrupt: InterruptSolve() returned True; solve status FEASIBLE, returned 28.0 ms after the interrupt (interrupt sent at 1.00 s).

## Page "New page"
Normal Yafc solve: OK
### Sheet
Columns (recipes): 322, fixed buildings: 0; rows (links): 325, constrained: 324 (= 320, ≥ 4, ≤ 0); non-zeros: 1407.
Chests (desired products of the root table): 49; excluded (free row): 0 ; nested links with an amount (kept constant): 0.
Chest kinds: Equal 49; Max from 0.001 to 2.
|coefficient| from 0.003 to 4E+03 (ratio 1.33E+06); largest ratio within one row: 1.33E+04 (ash@normal_recipe); rows with ratio > 1e3: 4.
### Reproduction of the normal solve (all chests at Max)
Status OPTIMAL, solve 3.0 ms. Recipes per second vs the normal solve: 322 columns, largest relative difference 0.
Unlinked goods flows vs the root table summary: 10 goods, largest relative difference 9.39E-08.
### Round 7: at most k chests requesting at the same time
Chests: 49; nominal buildings of the sheet (all at Max): 1431.7. Threshold 1/h, fluids 100/h.
Columns: states evaluated by the search; Σ of the worst-case buildings; Σ buildings of the state "every chest at k/N of its range"; columns where that state needs more than the worst case; columns where 500 random states with k requesting chests beat the search; λ: the largest uniform share of the range for all chests together with the worst cases as capacities (the promise is k/N); the smallest λ·|S|/k over 20 random sets S of 2k requesting chests (the promise is ≥ 1).

| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |
|---|---|---|---|---|---|---|---|---|
| 49 | 9416 (+8624 perturbations), deadlocks 726 | 46.6 s | 4153.0 | 1431.7 | 0 | 0 | 1.000 (1.000) | - (|S| = 49) |
| 3 | 2750 (+4949 perturbations), deadlocks 564 | 34.5 s | 2355.5 | 87.7 | 0 | 4 | 0.431 (0.061) | 0.087 (|S| = 6) |
| 5 | 4673 (+5635 perturbations), deadlocks 736 | 39.0 s | 3273.4 | 146.1 | 0 | 0 | 0.575 (0.102) | 0.078 (|S| = 10) |
| 10 | 7318 (+7742 perturbations), deadlocks 799 | 46.0 s | 3760.3 | 292.2 | 0 | 0 | 0.772 (0.204) | 0.084 (|S| = 20) |
| 20 | 9612 (+10388 perturbations), deadlocks 758 | 51.1 s | 4142.7 | 584.3 | 0 | 0 | 0.958 (0.408) | 1.954 (|S| = 40) |
| 30 | 9881 (+10143 perturbations), deadlocks 743 | 50.5 s | 4127.9 | 876.5 | 0 | 0 | 1.000 (0.612) | 1.633 (|S| = 49) |

Variant without deadlocks: 1 links relaxed in 1 iterations, 1.0 s (last proof 0.003 s, nodes 0): py-construction-robot-mk01@normal_recipe may be over-produced.
#### New page (no deadlocks)

| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |
|---|---|---|---|---|---|---|---|---|
| 49 | 8542 (+8428 perturbations), deadlocks 0 | 19.8 s | 1989.8 | 1431.7 | 0 | 0 | 1.000 (1.000) | - (|S| = 49) |
| 3 | 2553 (+4067 perturbations), deadlocks 0 | 7.5 s | 1635.6 | 87.7 | 0 | 0 | 0.431 (0.061) | 2.000 (|S| = 6) |
| 5 | 4835 (+5880 perturbations), deadlocks 0 | 12.4 s | 1847.1 | 146.1 | 0 | 0 | 0.622 (0.102) | 2.000 (|S| = 10) |
| 10 | 8127 (+8771 perturbations), deadlocks 0 | 19.9 s | 1952.4 | 292.2 | 0 | 0 | 0.899 (0.204) | 2.000 (|S| = 20) |
| 20 | 9857 (+10143 perturbations), deadlocks 0 | 23.8 s | 1988.5 | 584.3 | 0 | 0 | 0.993 (0.408) | 1.988 (|S| = 40) |
| 30 | 9955 (+10045 perturbations), deadlocks 0 | 23.7 s | 1989.8 | 876.5 | 0 | 0 | 1.000 (0.612) | 1.633 (|S| = 49) |


## Page "arkusz"
Normal Yafc solve: OK
No desired products that can be chests; skipped.

## Page "Iron nexelit antimony special alloy"
Normal Yafc solve: OK
No desired products that can be chests; skipped.

## Details (--k 3,49 --random 0 --details 1)
### Round 7: at most k chests requesting at the same time
Chests: 49; nominal buildings of the sheet (all at Max): 1431.7. Threshold 1/h, fluids 100/h.
Columns: states evaluated by the search; Σ of the worst-case buildings; Σ buildings of the state "every chest at k/N of its range"; columns where that state needs more than the worst case; columns where 500 random states with k requesting chests beat the search; λ: the largest uniform share of the range for all chests together with the worst cases as capacities (the promise is k/N); the smallest λ·|S|/k over 20 random sets S of 2k requesting chests (the promise is ≥ 1).

| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |
|---|---|---|---|---|---|---|---|---|
| 3 | 2750 (+4949 perturbations), deadlocks 564 | 34.6 s | 2355.5 | 87.7 | 0 | 0 | 0.431 (0.061) | 0.087 (|S| = 6) |
  k = 3: 63 columns above the nominal sheet (all at Max), 8 of them unused there; their excess 1314.6 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 393.8 / 42.14 / 2.58
    ralesia-1@normal: 354.7 / 62.14 / 3.804
    caged-cottongut-1@normal: 195.6 / 17.53 / 1.073
    coke-coal@normal: 52.39 / 8.322 / 0.5095
    mining.basic-with-fluid.ore-zinc@normal: 44.24 / 4.726 / 0.2894
    coal-gas-from-coke@normal: 38.92 / 0 / 0
    anthracene-gasoline-cracking@normal: 38.71 / 6.385 / 0.3909
    grade-1-zinc@normal: 35.43 / 3.829 / 0.2344
    ralesia-seeds@normal: 31.05 / 3.922 / 0.2401
    full-render-cottongut@normal: 24.37 / 1.578 / 0.09659
    pitch-refining@normal: 28.95 / 7.189 / 0.4402
    soil@normal: 21.28 / 3.728 / 0.2283
| 49 | 9416 (+8624 perturbations), deadlocks 726 | 46.5 s | 4153.0 | 1431.7 | 0 | 0 | 1.000 (1.000) | - (|S| = 49) |
  k = 49: 132 columns above the nominal sheet (all at Max), 8 of them unused there; their excess 2721.4 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 581.3 / 42.14 / 42.14
    ralesia-1@normal: 486.8 / 62.14 / 62.14
    caged-cottongut-1@normal: 289 / 17.53 / 17.53
    anthracene-gasoline-cracking@normal: 163.6 / 6.385 / 6.385
    pitch-refining@normal: 121.4 / 7.189 / 7.189
    coal-gas-from-coke@normal: 100.6 / 0 / 0
    coke-coal@normal: 107.8 / 8.322 / 8.322
    tar-refining@normal: 87.88 / 6.698 / 6.698
    mining.basic-solid.raw-coal@normal: 134.6 / 60.17 / 60.17
    electric-boiler-water-to-steam@normal: 77.78 / 6.543 / 6.543
    mining.basic-with-fluid.ore-zinc@normal: 63.25 / 4.726 / 4.726
    coal-gas-void@normal: 50.6 / 0 / 0

Variant without deadlocks: 1 links relaxed in 1 iterations, 1.0 s (last proof 0.003 s, nodes 0): py-construction-robot-mk01@normal_recipe may be over-produced.
#### New page (no deadlocks)

| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |
|---|---|---|---|---|---|---|---|---|
| 3 | 2553 (+4067 perturbations), deadlocks 0 | 7.5 s | 1635.6 | 87.7 | 0 | 0 | 0.431 (0.061) | 2.000 (|S| = 6) |
  k = 3: 121 columns above the nominal sheet (all at Max), 8 of them unused there; their excess 378.7 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 126.3 / 42.14 / 2.58
    ralesia-1@normal: 134.5 / 62.14 / 3.804
    caged-cottongut-1@normal: 60.5 / 17.53 / 1.073
    anthracene-gasoline-cracking@normal: 18.38 / 6.385 / 0.3909
    pitch-refining@normal: 17.62 / 7.189 / 0.4402
    coal-gas-from-coke@normal: 8.222 / 0 / 0
    coke-coal@normal: 16.33 / 8.322 / 0.5095
    breed-fish-1@normal: 12.69 / 5.415 / 0.3316
    sb-grade-03@normal: 28.92 / 21.97 / 1.345
    fenxsb-alloy-2@normal: 15.51 / 8.594 / 0.5262
    ralesia-seeds@normal: 10.62 / 3.922 / 0.2401
    shaft-mk01@normal: 11.78 / 5.15 / 0.3153
| 49 | 8542 (+8428 perturbations), deadlocks 0 | 20.1 s | 1989.8 | 1431.7 | 0 | 0 | 1.000 (1.000) | - (|S| = 49) |
  k = 49: 206 columns above the nominal sheet (all at Max), 8 of them unused there; their excess 558.2 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 130.2 / 42.14 / 42.14
    ralesia-1@normal: 140.1 / 62.14 / 62.14
    caged-cottongut-1@normal: 62.17 / 17.53 / 17.53
    anthracene-gasoline-cracking@normal: 21.3 / 6.385 / 6.385
    pitch-refining@normal: 20.3 / 7.189 / 7.189
    sb-grade-03@normal: 33.68 / 21.97 / 21.97
    mining.basic-with-fluid.ore-zinc@normal: 15.4 / 4.726 / 4.726
    sap-01@normal: 71.06 / 60.6 / 60.6
    saline-water@normal: 35.44 / 25.81 / 25.81
    mining.antimonium.antimonium@normal: 25.91 / 16.9 / 16.9
    seaweed-1@normal: 49.62 / 40.65 / 40.65
    fenxsb-alloy-2@normal: 17.5 / 8.594 / 8.594

