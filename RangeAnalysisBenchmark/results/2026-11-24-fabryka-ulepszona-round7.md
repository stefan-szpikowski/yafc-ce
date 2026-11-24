# Round 7 on fabryka-ulepszona.yafc (sheet improved by the user with PR 3)

Date: 2026-11-24 20:44, project: fabryka-ulepszona.yafc, data: /home/user/testdata/Factorio/data, mods: /home/user/testdata/Factorio/mods
Settings: BenchmarkSettings { pageFilter = New page, milpTime = 00:02:00, maxSolves = 20000, subsetSize = 10, subsets = 3, randomCorners = 500, seed = 1, thresholdPerHour = 1, scaleRows = False, only = simultaneous, configurations = , simultaneous = System.Int32[], simultaneousDetails = False }
## Page "New page"
Normal Yafc solve: OK
### Sheet
Columns (recipes): 322, fixed buildings: 0; rows (links): 322, constrained: 322 (= 302, ≥ 20, ≤ 0); non-zeros: 1398.
Chests (desired products of the root table): 49; excluded (free row): 0 ; nested links with an amount (kept constant): 0.
Chest kinds: Equal 46, AtLeast 3; Max from 0.001 to 2.
|coefficient| from 0.003 to 4E+03 (ratio 1.33E+06); largest ratio within one row: 1.33E+04 (ash@normal_recipe); rows with ratio > 1e3: 4.
### Reproduction of the normal solve (all chests at Max)
Status OPTIMAL, solve 1.9 ms. Recipes per second vs the normal solve: 322 columns, largest relative difference 0.
Unlinked goods flows vs the root table summary: 11 goods, largest relative difference 1.07E-07.
### Round 7: at most k chests requesting at the same time
Chests: 49; nominal buildings of the sheet (all at Max): 1431.5. Threshold 1/h, fluids 100/h.
Columns: states evaluated by the search; Σ of the worst-case buildings; Σ buildings of the state "every chest at k/N of its range"; columns where that state needs more than the worst case; columns where 500 random states with k requesting chests beat the search; λ: the largest uniform share of the range for all chests together with the worst cases as capacities (the promise is k/N); the smallest λ·|S|/k over 20 random sets S of 2k requesting chests (the promise is ≥ 1).

| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |
|---|---|---|---|---|---|---|---|---|
| 49 | 8979 (+10339 perturbations), deadlocks 0 | 28.9 s | 1671.4 | 1431.5 | 0 | 0 | 1.000 (1.000) | - (|S| = 49) |
| 3 | 2412 (+4949 perturbations), deadlocks 0 | 10.5 s | 1102.9 | 87.6 | 0 | 0 | 0.420 (0.061) | 2.000 (|S| = 6) |
| 5 | 5095 (+7546 perturbations), deadlocks 0 | 18.2 s | 1287.4 | 146.1 | 0 | 0 | 0.575 (0.102) | 2.000 (|S| = 10) |
| 10 | 7626 (+9849 perturbations), deadlocks 0 | 25.7 s | 1502.6 | 292.1 | 0 | 0 | 0.757 (0.204) | 2.000 (|S| = 20) |
| 20 | 8285 (+10192 perturbations), deadlocks 0 | 27.7 s | 1645.7 | 584.3 | 0 | 0 | 0.936 (0.408) | 1.949 (|S| = 40) |
| 30 | 9241 (+10780 perturbations), deadlocks 0 | 30.1 s | 1667.7 | 876.4 | 0 | 0 | 0.997 (0.612) | 1.629 (|S| = 49) |

Variant without deadlocks: 0 links relaxed in 0 iterations, 0.5 s (last proof 0.003 s, nodes 0): .

## Details (--k 3,49 --random 0 --details 1)
| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |
|---|---|---|---|---|---|---|---|---|
| 3 | 2412 (+4949 perturbations), deadlocks 0 | 10.6 s | 1102.9 | 87.6 | 0 | 0 | 0.420 (0.061) | 2.000 (|S| = 6) |
  k = 3: 42 columns above the nominal sheet (all at Max), 8 of them unused there; their excess 147.8 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 74.12 / 42.14 / 2.58
    py-asphalt@normal: 32.06 / 3 / 0.1837
    caged-cottongut-1@normal: 35.53 / 17.53 / 1.073
    ralesia-1@normal: 69.57 / 62.14 / 3.804
    coal-gas-from-coke@normal: 7.121 / 0 / 0
    tailings-dust@normal: 6.915 / 0 / 0
    soil@normal: 7.435 / 1.761 / 0.1078
    coke-coal@normal: 12.36 / 7.752 / 0.4746
    anthracene-gasoline-cracking@normal: 10.6 / 6.386 / 0.391
    coal-gas-void@normal: 3.446 / 0 / 0
    pitch-refining@normal: 9.574 / 7.19 / 0.4402
    full-render-cottongut@normal: 3.881 / 1.578 / 0.09659
| 49 | 8979 (+10339 perturbations), deadlocks 0 | 28.9 s | 1671.4 | 1431.5 | 0 | 0 | 1.000 (1.000) | - (|S| = 49) |
  k = 49: 110 columns above the nominal sheet (all at Max), 8 of them unused there; their excess 239.9 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    py-asphalt@normal: 51.28 / 3 / 3
    moondrop-1@normal: 77.93 / 42.14 / 42.14
    ralesia-1@normal: 86.04 / 62.14 / 62.14
    caged-cottongut-1@normal: 35.53 / 17.53 / 17.53
    anthracene-gasoline-cracking@normal: 16.97 / 6.386 / 6.386
    coke-coal@normal: 17.51 / 7.752 / 7.752
    pitch-refining@normal: 16.39 / 7.19 / 7.19
    tailings-dust@normal: 8.184 / 0 / 0
    coal-gas-from-coke@normal: 7.294 / 0 / 0
    soil@normal: 8.637 / 1.761 / 1.761
    coal-gas-void@normal: 5.801 / 0 / 0
    tar-refining@normal: 11.92 / 6.698 / 6.698

Variant without deadlocks: 0 links relaxed in 0 iterations, 0.5 s (last proof 0.003 s, nodes 0): .
| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |
|---|---|---|---|---|---|---|---|---|
| 3 | 2412 (+4949 perturbations), deadlocks 0 | 10.5 s | 1102.9 | 87.6 | 0 | 0 | 0.420 (0.061) | 2.000 (|S| = 6) |
  k = 3: 42 columns above the nominal sheet (all at Max), 8 of them unused there; their excess 147.8 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 74.12 / 42.14 / 2.58
    py-asphalt@normal: 32.06 / 3 / 0.1837
    caged-cottongut-1@normal: 35.53 / 17.53 / 1.073
    ralesia-1@normal: 69.57 / 62.14 / 3.804
    coal-gas-from-coke@normal: 7.121 / 0 / 0
    tailings-dust@normal: 6.915 / 0 / 0
    soil@normal: 7.435 / 1.761 / 0.1078
    coke-coal@normal: 12.36 / 7.752 / 0.4746
    anthracene-gasoline-cracking@normal: 10.6 / 6.386 / 0.391
    coal-gas-void@normal: 3.446 / 0 / 0
    pitch-refining@normal: 9.574 / 7.19 / 0.4402
    full-render-cottongut@normal: 3.881 / 1.578 / 0.09659
| 49 | 8979 (+10339 perturbations), deadlocks 0 | 28.9 s | 1671.4 | 1431.5 | 0 | 0 | 1.000 (1.000) | - (|S| = 49) |
  k = 49: 110 columns above the nominal sheet (all at Max), 8 of them unused there; their excess 239.9 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    py-asphalt@normal: 51.28 / 3 / 3
    moondrop-1@normal: 77.93 / 42.14 / 42.14
    ralesia-1@normal: 86.04 / 62.14 / 62.14
    caged-cottongut-1@normal: 35.53 / 17.53 / 17.53
    anthracene-gasoline-cracking@normal: 16.97 / 6.386 / 6.386
    coke-coal@normal: 17.51 / 7.752 / 7.752
    pitch-refining@normal: 16.39 / 7.19 / 7.19
    tailings-dust@normal: 8.184 / 0 / 0
    coal-gas-from-coke@normal: 7.294 / 0 / 0
    soil@normal: 8.637 / 1.761 / 1.761
    coal-gas-void@normal: 5.801 / 0 / 0
    tar-refining@normal: 11.92 / 6.698 / 6.698

