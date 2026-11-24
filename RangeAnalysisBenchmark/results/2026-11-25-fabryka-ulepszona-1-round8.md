# Range analysis benchmark
Date: 2026-11-25 00:35, project: fabryka-ulepszona-1.yafc, data: /home/user/testdata/Factorio/data, mods: /home/user/testdata/Factorio/mods
Settings: BenchmarkSettings { pageFilter = New page, milpTime = 00:02:00, maxSolves = 20000, subsetSize = 10, subsets = 3, randomCorners = 500, seed = 1, thresholdPerHour = 1, scaleRows = False, only = guarantee, configurations = , simultaneous = , simultaneousDetails = False, alphas = System.Double[], guaranteeFile = /tmp/bench/old-g.tsv }
Loaded in 3.0 s, errors: None.

## SCIP smoke test
Solver.CreateSolver("SCIP"): OK, version: SCIP 10.0.0 [LP solver: SoPlex 8.0.0]
Tiny MIP: status OPTIMAL, value 5 (expected OPTIMAL, 5), x = 1, y = 2
Interrupt: InterruptSolve() returned True; solve status FEASIBLE, returned 0.2 ms after the interrupt (interrupt sent at 1.00 s).

## Page "New page"
Normal Yafc solve: OK
### Sheet
Columns (recipes): 322, fixed buildings: 0; rows (links): 322, constrained: 322 (= 303, ≥ 19, ≤ 0); non-zeros: 1398.
Chests (desired products of the root table): 49; excluded (free row): 0 ; nested links with an amount (kept constant): 0.
Chest kinds: Equal 47, AtLeast 2; Max from 0.05 to 5.
|coefficient| from 0.003 to 4E+03 (ratio 1.33E+06); largest ratio within one row: 1.33E+04 (ash@normal_recipe); rows with ratio > 1e3: 4.
### Reproduction of the normal solve (all chests at Max)
Status OPTIMAL, solve 1.9 ms. Recipes per second vs the normal solve: 322 columns, largest relative difference 0.
Unlinked goods flows vs the root table summary: 11 goods, largest relative difference 5.78E-08.
### Round 8: guarantee g and maximum M per chest (each chest at 0 or g, at most one at M)
Chests: 49; nominal buildings of the sheet (all at Max): 7448.2. Threshold 1/h, fluids 100/h.
Columns: states evaluated by the search; Σ of the worst-case buildings; Σ buildings of the nominal state (all chests at g); the linear interpolation α·Σ(α=1) + (1−α)·Σ(α=0) (the hull for α is the Minkowski combination α·box + (1−α)·simplex, so the capacity that this sum describes is enough; the maxima of Yafc's cheapest plans may differ a little); λ: the largest uniform share of Max for all chests together with the worst cases as capacities (the guarantee is g/M); the smallest share of the chest at M over 10 random chests when all others are at g.
g from old-g.tsv: 0 chests missing (g = 0), 0 above Max (g = Max); g/M min 0.020, median 0.100, max 1.000.

| g | states | time | Σ worst case | Σ nominal (all at g) | interpolation | λ all (g/M) | min share at M |
|---|---|---|---|---|---|---|---|
| α = 0 | 50 (+2450 perturbations), skipped 2352, deadlocks 0 | 3.6 s | 3376.6 | 0.0 | 3376.6 | 0.150 (0.000) | 1.001 |
| α = 0.1 | 9770 (+10290 perturbations), skipped 2352, deadlocks 0 | 29.8 s | 3871.4 | 744.8 | 3882.1 | 0.235 (0.100) | 1.001 |
| α = 0.15 | 9826 (+10192 perturbations), skipped 2352, deadlocks 0 | 29.6 s | 4130.9 | 1117.2 | 4134.9 | 0.277 (0.150) | 1.001 |
| α = 0.25 | 9844 (+10192 perturbations), skipped 2352, deadlocks 0 | 29.6 s | 4638.9 | 1862.1 | 4640.4 | 0.363 (0.250) | 1.001 |
| α = 0.5 | 9906 (+10094 perturbations), skipped 2352, deadlocks 0 | 29.5 s | 5917.7 | 3724.1 | 5904.3 | 0.575 (0.500) | 1.001 |
| α = 1 | 5753 (+5488 perturbations), skipped 0, deadlocks 0 | 16.3 s | 8431.9 | 7448.2 | 8431.9 | 1.000 (1.000) | 1.001 |
| g of the old sheet | 10100 (+9900 perturbations), skipped 1640, deadlocks 0 | 29.5 s | 4570.7 | 1431.5 | - | 0.286 (0.020) | 1.001 |


Notes (2026-11-25):
- Checks: α = 0 equals round 7 with k = 1 (3376.6) and α = 1 equals k = 49 (8431.9); the chest at M gets its full Max with all others at g.
- Σ worst case is linear in α within 0.3% (no knee): Σ(α) ≈ 3377 + α·5055.
- The nominal state (all at g) scales with α (1862 = 0.25·7448), and with the worst cases as capacities all chests together get more than g/M
  (α = 0.25: 0.363).
- g of the old sheet (fabryka-ulepszona.yafc, g/M median 0.1, some chests g = M): 4571, about as much as α = 0.24; the old sheet sized
  alone (round 7, k = 49) needs 1671.
- Time: about 30 s for 10k states with 2N chests, against 16 s for α = 1 (5.8k states).
