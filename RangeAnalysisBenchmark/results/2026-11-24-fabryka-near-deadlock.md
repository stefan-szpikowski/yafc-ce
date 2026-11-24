# Near-deadlock analysis of fabryka.yafc (sum of maxima 4153 vs 1990)

Date: 2026-11-24 21:26, project: fabryka.yafc, data: /home/user/testdata/Factorio/data, mods: /home/user/testdata/Factorio/mods
Settings: BenchmarkSettings { pageFilter = New page, milpTime = 00:02:00, maxSolves = 20000, subsetSize = 10, subsets = 3, randomCorners = 500, seed = 1, thresholdPerHour = 1, scaleRows = False, only = near-deadlock, configurations = , simultaneous = , simultaneousDetails = False }
### States behind the largest maxima (sheet with deadlocks)
Stage B with the states below the threshold sized at imbalance ≤ θ: Σ worst case 4043.1 buildings, 10190 states, sized below the threshold 1035, deadlocks 920.
Σ worst case 4153.0; excess over the nominal sheet 2721.4 buildings, of which 182.1 in 37 of 322 columns whose maximum comes from a state with an imbalance above 0.001 θ.
Variant without deadlocks: 1 links relaxed in 1 iterations, 1.8 s (last proof 0.004 s, nodes 0): py-construction-robot-mk01@normal_recipe may be over-produced.
State: 28 full chests (robot chest full); Φ = 0/h; normal LP OPTIMAL, its imbalance 1.262E-08/h.
  Σ buildings: normal LP 2632.8; imbalance ≤ Φ 2632.8; ≤ θ 2250.1; ≤ 2θ 2093.3; robot surplus allowed (normal LP of the variant) 264.2.
    moondrop-1@normal: nominal 42.14; worst case 581.3 (imbalance 1.406E-08/h); normal 581.3, ≤ Φ 581.3, ≤ θ 510.1, ≤ 2θ 480.5, surplus allowed 16.18
    caged-cottongut-1@normal: nominal 17.53; worst case 289 (imbalance 1.406E-08/h); normal 289, ≤ Φ 289, ≤ θ 253.6, ≤ 2θ 238.9, surplus allowed 7.712
    anthracene-gasoline-cracking@normal: nominal 6.385; worst case 163.6 (imbalance 1.406E-08/h); normal 163.6, ≤ Φ 163.6, ≤ θ 130.7, ≤ 2θ 116.4, surplus allowed 1.427
    pitch-refining@normal: nominal 7.189; worst case 121.4 (imbalance 1.406E-08/h); normal 121.4, ≤ Φ 121.4, ≤ θ 96.83, ≤ 2θ 86.17, surplus allowed 0.2496
    robot row with surplus allowed: py-construction-robot-mk01@normal +46.09/h; in the balanced plan: 
    the plan with surplus allowed leaves: py-construction-robot-mk01@normal_recipe surplus 46.09/h
State: 26 full chests (robot chest full); Φ = 0/h; normal LP OPTIMAL, its imbalance 5.037E-09/h.
  Σ buildings: normal LP 2337.6; imbalance ≤ Φ 2337.6; ≤ θ 2330.7; ≤ 2θ 2323.8; robot surplus allowed (normal LP of the variant) 1772.4.
    ralesia-1@normal: nominal 62.14; worst case 486.8 (imbalance 8.565E-09/h); normal 486.8, ≤ Φ 486.8, ≤ θ 485.1, ≤ 2θ 483.5, surplus allowed 140.1
    ralesia-seeds@normal: nominal 3.922; worst case 42.66 (imbalance 8.565E-09/h); normal 42.66, ≤ Φ 42.66, ≤ θ 42.51, ≤ 2θ 42.36, surplus allowed 11
    soil@normal: nominal 3.728; worst case 29.21 (imbalance 8.565E-09/h); normal 29.21, ≤ Φ 29.21, ≤ θ 29.11, ≤ 2θ 29.01, surplus allowed 8.408
    workers-food@normal: nominal 0; worst case 13.15 (imbalance 8.565E-09/h); normal 13.15, ≤ Φ 13.15, ≤ θ 13.1, ≤ 2θ 13.05, surplus allowed 2.583
    robot row with surplus allowed: py-construction-robot-mk01@normal +463.06/h; in the balanced plan: 
    the plan with surplus allowed leaves: py-construction-robot-mk01@normal_recipe surplus 463.1/h
State: 35 full chests (robot chest full); Φ = 0.06531/h; normal LP ABNORMAL, its imbalance -.
  Σ buildings: normal LP -; imbalance ≤ Φ 909.4; ≤ θ 26.3; ≤ 2θ 25.5; robot surplus allowed (normal LP of the variant) 34.4.
    coke-coal@normal: nominal 8.322; worst case 107.8 (imbalance 0.06531/h); normal -, ≤ Φ 107.8, ≤ θ 0.0451, ≤ 2θ 0.0297, surplus allowed 0.2138
    mining.basic-solid.raw-coal@normal: nominal 60.17; worst case 134.6 (imbalance 0.06531/h); normal -, ≤ Φ 134.6, ≤ θ 0.9952, ≤ 2θ 0.9442, surplus allowed 1.355
    aromatics-from-naphthalene@normal: nominal 0; worst case 7.805 (imbalance 0.06531/h); normal -, ≤ Φ 7.805, ≤ θ 0.07105, ≤ 2θ 0.0711, surplus allowed 0.07096
    robot row with surplus allowed: py-construction-robot-mk01@normal +2.74/h; in the balanced plan: -
    the plan with surplus allowed leaves: py-construction-robot-mk01@normal_recipe surplus 2.737/h
State: 27 full chests (robot chest full); Φ = 0/h; normal LP OPTIMAL, its imbalance 8.045E-09/h.
  Σ buildings: normal LP 2626.4; imbalance ≤ Φ 2626.4; ≤ θ 2246.4; ≤ 2θ 2089.6; robot surplus allowed (normal LP of the variant) 265.6.
    tar-refining@normal: nominal 6.698; worst case 87.88 (imbalance 9.992E-09/h); normal 87.88, ≤ Φ 87.88, ≤ θ 70.42, ≤ 2θ 62.79, surplus allowed 1.486
    coal-gas-void@normal: nominal 0; worst case 50.6 (imbalance 9.992E-09/h); normal 50.6, ≤ Φ 50.6, ≤ θ 40.87, ≤ 2θ 37.37, surplus allowed 0.6913
    distilled-raw-coal@normal: nominal 15.04; worst case 59.88 (imbalance 9.992E-09/h); normal 59.88, ≤ Φ 59.88, ≤ θ 48.67, ≤ 2θ 44.74, surplus allowed 2.515
    coal-gas@normal: nominal 6.369; worst case 26.94 (imbalance 9.992E-09/h); normal 26.94, ≤ Φ 26.94, ≤ θ 21.89, ≤ 2θ 20.12, surplus allowed 1.088
    robot row with surplus allowed: py-construction-robot-mk01@normal +46/h; in the balanced plan: 
    the plan with surplus allowed leaves: py-construction-robot-mk01@normal_recipe surplus 46/h
