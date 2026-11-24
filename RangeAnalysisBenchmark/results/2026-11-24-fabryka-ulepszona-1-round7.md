# Round 7 on fabryka-ulepszona-1.yafc (Max = the rate wanted with one chest requesting)

Date: 2026-11-24 22:23, project: fabryka-ulepszona-1.yafc, data: /home/user/testdata/Factorio/data, mods: /home/user/testdata/Factorio/mods
Settings: BenchmarkSettings { pageFilter = New, milpTime = 00:02:00, maxSolves = 20000, subsetSize = 10, subsets = 3, randomCorners = 500, seed = 1, thresholdPerHour = 1, scaleRows = False, only = simultaneous, configurations = , simultaneous = System.Int32[], simultaneousDetails = False }
## Page "New page"
Normal Yafc solve: OK
### Sheet
Columns (recipes): 322, fixed buildings: 0; rows (links): 322, constrained: 322 (= 303, ≥ 19, ≤ 0); non-zeros: 1398.
Chests (desired products of the root table): 49; excluded (free row): 0 ; nested links with an amount (kept constant): 0.
Chest kinds: Equal 47, AtLeast 2; Max from 0.05 to 5.
|coefficient| from 0.003 to 4E+03 (ratio 1.33E+06); largest ratio within one row: 1.33E+04 (ash@normal_recipe); rows with ratio > 1e3: 4.
### Reproduction of the normal solve (all chests at Max)
Status OPTIMAL, solve 1.8 ms. Recipes per second vs the normal solve: 322 columns, largest relative difference 0.
Unlinked goods flows vs the root table summary: 11 goods, largest relative difference 5.78E-08.
### Round 7: at most k chests requesting at the same time
Chests: 49; nominal buildings of the sheet (all at Max): 7448.2. Threshold 1/h, fluids 100/h.
Columns: states evaluated by the search; Σ of the worst-case buildings; Σ buildings of the state "every chest at k/N of its range"; columns where that state needs more than the worst case; columns where 500 random states with k requesting chests beat the search; λ: the largest uniform share of the range for all chests together with the worst cases as capacities (the promise is k/N); the smallest λ·|S|/k over 20 random sets S of 2k requesting chests (the promise is ≥ 1).

| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |
|---|---|---|---|---|---|---|---|---|
| 49 | 5753 (+5488 perturbations), deadlocks 0 | 16.8 s | 8431.9 | 7448.2 | 0 | 0 | 1.000 (1.000) | - (|S| = 49) |
| 1 | 50 (+1470 perturbations), deadlocks 0 | 2.1 s | 3376.6 | 152.0 | 3 | 0 | 0.150 (0.020) | NaN (|S| = 2) |
  nominal above worst case: coke-coal@normal 1.527 > 1.121 buildings
  nominal above worst case: tar-distilation@normal 0.3068 > 0.1563 buildings
  nominal above worst case: sand-brick@normal 0.006939 > 0 buildings
| 2 | 1226 (+2401 perturbations), deadlocks 0 | 5.1 s | 4413.9 | 304.0 | 0 | 0 | 0.299 (0.041) | 2.000 (|S| = 4) |
| 3 | 2338 (+5096 perturbations), deadlocks 0 | 10.4 s | 5157.6 | 456.0 | 0 | 0 | 0.399 (0.061) | 2.000 (|S| = 6) |
| 5 | 4358 (+6713 perturbations), deadlocks 0 | 15.7 s | 6139.2 | 760.0 | 0 | 0 | 0.571 (0.102) | 2.000 (|S| = 10) |
| 10 | 6292 (+8183 perturbations), deadlocks 0 | 20.8 s | 7459.7 | 1520.1 | 0 | 0 | 0.759 (0.204) | 2.000 (|S| = 20) |
| 20 | 7273 (+8281 perturbations), deadlocks 0 | 22.6 s | 8255.8 | 3040.1 | 0 | 3 | 0.912 (0.408) | 1.879 (|S| = 40) |

Variant without deadlocks: 0 links relaxed in 0 iterations, 0.5 s (last proof 0.003 s, nodes 0): .

## Details (--k 1,5,49 --random 0 --details 1)
| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |
|---|---|---|---|---|---|---|---|---|
| 1 | 50 (+1470 perturbations), deadlocks 0 | 2.2 s | 3376.6 | 152.0 | 3 | 0 | 0.150 (0.020) | NaN (|S| = 2) |
  nominal above worst case: coke-coal@normal 1.527 > 1.121 buildings
  nominal above worst case: tar-distilation@normal 0.3068 > 0.1563 buildings
  nominal above worst case: sand-brick@normal 0.006939 > 0 buildings
  k = 1: 31 columns above the nominal sheet (all at Max), 9 of them unused there; their excess 257.8 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 365 / 271.3 / 5.536
    caged-cottongut-1@normal: 176.2 / 113.2 / 2.31
    anthracene-gasoline-cracking@normal: 55.15 / 32.41 / 0.6614
    full-render-cottongut@normal: 22.55 / 13.82 / 0.2821
    pitch-refining@normal: 43.93 / 35.96 / 0.7338
    tailings-dust@normal: 5.952 / 0 / 0
    cottongut-cub-1@normal: 16.44 / 10.56 / 0.2156
    biomass-blood@normal: 13.53 / 7.793 / 0.159
    tar-refining@normal: 31.38 / 26.04 / 0.5314
    biomass-bones@normal: 12.54 / 7.231 / 0.1476
    coke-co2@normal: 5.021 / 0 / 0
    biomass-mukmoux-fat@normal: 11.28 / 6.811 / 0.139
| 5 | 4358 (+6713 perturbations), deadlocks 0 | 15.5 s | 6139.2 | 760.0 | 0 | 0 | 0.571 (0.102) | 2.000 (|S| = 10) |
  k = 5: 42 columns above the nominal sheet (all at Max), 9 of them unused there; their excess 591.1 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 407.1 / 271.3 / 27.68
    anthracene-gasoline-cracking@normal: 112.2 / 32.41 / 3.307
    caged-cottongut-1@normal: 191.8 / 113.2 / 11.55
    pitch-refining@normal: 87.33 / 35.96 / 3.669
    tar-refining@normal: 62.38 / 26.04 / 2.657
    electric-boiler-water-to-steam@normal: 59.68 / 31.58 / 3.222
    tailings-dust@normal: 17.5 / 0 / 0
    coke-co2@normal: 15.84 / 0 / 0
    ralesia-1@normal: 392.9 / 379.1 / 38.68
    light-oil-aromatics@normal: 21.27 / 8.207 / 0.8374
    aromatics-from-naphthalene@normal: 19.17 / 7.554 / 0.7709
    full-render-cottongut@normal: 23.88 / 13.82 / 1.41
| 49 | 5753 (+5488 perturbations), deadlocks 0 | 16.3 s | 8431.9 | 7448.2 | 0 | 0 | 1.000 (1.000) | - (|S| = 49) |
  k = 49: 79 columns above the nominal sheet (all at Max), 9 of them unused there; their excess 983.7 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 425.9 / 271.3 / 271.3
    anthracene-gasoline-cracking@normal: 156 / 32.41 / 32.41
    ralesia-1@normal: 477.5 / 379.1 / 379.1
    pitch-refining@normal: 120.9 / 35.96 / 35.96
    caged-cottongut-1@normal: 191.8 / 113.2 / 113.2
    tar-refining@normal: 86.36 / 26.04 / 26.04
    electric-boiler-water-to-steam@normal: 88.27 / 31.58 / 31.58
    coke-coal@normal: 106.4 / 74.8 / 74.8
    coke-co2@normal: 23.83 / 0 / 0
    tailings-dust@normal: 22.32 / 0 / 0
    light-oil-aromatics@normal: 29.38 / 8.207 / 8.207
    aromatics-from-naphthalene@normal: 26.47 / 7.554 / 7.554

Variant without deadlocks: 0 links relaxed in 0 iterations, 0.5 s (last proof 0.003 s, nodes 0): .
| k | states | time | Σ worst case | Σ nominal k/N | nominal k/N above worst case | random k-states better | λ all (k/N) | min λ·|S|/k |
|---|---|---|---|---|---|---|---|---|
| 1 | 50 (+1470 perturbations), deadlocks 0 | 2.1 s | 3376.6 | 152.0 | 3 | 0 | 0.150 (0.020) | NaN (|S| = 2) |
  nominal above worst case: coke-coal@normal 1.527 > 1.121 buildings
  nominal above worst case: tar-distilation@normal 0.3068 > 0.1563 buildings
  nominal above worst case: sand-brick@normal 0.006939 > 0 buildings
  k = 1: 31 columns above the nominal sheet (all at Max), 9 of them unused there; their excess 257.8 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 365 / 271.3 / 5.536
    caged-cottongut-1@normal: 176.2 / 113.2 / 2.31
    anthracene-gasoline-cracking@normal: 55.15 / 32.41 / 0.6614
    full-render-cottongut@normal: 22.55 / 13.82 / 0.2821
    pitch-refining@normal: 43.93 / 35.96 / 0.7338
    tailings-dust@normal: 5.952 / 0 / 0
    cottongut-cub-1@normal: 16.44 / 10.56 / 0.2156
    biomass-blood@normal: 13.53 / 7.793 / 0.159
    tar-refining@normal: 31.38 / 26.04 / 0.5314
    biomass-bones@normal: 12.54 / 7.231 / 0.1476
    coke-co2@normal: 5.021 / 0 / 0
    biomass-mukmoux-fat@normal: 11.28 / 6.811 / 0.139
| 5 | 4358 (+6713 perturbations), deadlocks 0 | 15.5 s | 6139.2 | 760.0 | 0 | 0 | 0.571 (0.102) | 2.000 (|S| = 10) |
  k = 5: 42 columns above the nominal sheet (all at Max), 9 of them unused there; their excess 591.1 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 407.1 / 271.3 / 27.68
    anthracene-gasoline-cracking@normal: 112.2 / 32.41 / 3.307
    caged-cottongut-1@normal: 191.8 / 113.2 / 11.55
    pitch-refining@normal: 87.33 / 35.96 / 3.669
    tar-refining@normal: 62.38 / 26.04 / 2.657
    electric-boiler-water-to-steam@normal: 59.68 / 31.58 / 3.222
    tailings-dust@normal: 17.5 / 0 / 0
    coke-co2@normal: 15.84 / 0 / 0
    ralesia-1@normal: 392.9 / 379.1 / 38.68
    light-oil-aromatics@normal: 21.27 / 8.207 / 0.8374
    aromatics-from-naphthalene@normal: 19.17 / 7.554 / 0.7709
    full-render-cottongut@normal: 23.88 / 13.82 / 1.41
| 49 | 5753 (+5488 perturbations), deadlocks 0 | 16.3 s | 8431.9 | 7448.2 | 0 | 0 | 1.000 (1.000) | - (|S| = 49) |
  k = 49: 79 columns above the nominal sheet (all at Max), 9 of them unused there; their excess 983.7 buildings. Largest excesses (worst case / all-Max nominal / k/N nominal, buildings):
    moondrop-1@normal: 425.9 / 271.3 / 271.3
    anthracene-gasoline-cracking@normal: 156 / 32.41 / 32.41
    ralesia-1@normal: 477.5 / 379.1 / 379.1
    pitch-refining@normal: 120.9 / 35.96 / 35.96
    caged-cottongut-1@normal: 191.8 / 113.2 / 113.2
    tar-refining@normal: 86.36 / 26.04 / 26.04
    electric-boiler-water-to-steam@normal: 88.27 / 31.58 / 31.58
    coke-coal@normal: 106.4 / 74.8 / 74.8
    coke-co2@normal: 23.83 / 0 / 0
    tailings-dust@normal: 22.32 / 0 / 0
    light-oil-aromatics@normal: 29.38 / 8.207 / 8.207
    aromatics-from-naphthalene@normal: 26.47 / 7.554 / 7.554

