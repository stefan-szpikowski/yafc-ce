# Range analysis benchmark
Date: 2026-11-23 20:56, project: fabryka.yafc, data: /home/user/testdata/Factorio/data, mods: /home/user/testdata/Factorio/mods
Settings: BenchmarkSettings { pageFilter = New page, milpTime = 00:00:30, maxSolves = 20000, subsetSize = 10, subsets = 3, randomCorners = 500, seed = 1, thresholdPerHour = 1, scaleRows = False, only = round6, configurations =  }
Loaded in 3.0 s, errors: None.

## SCIP smoke test
Solver.CreateSolver("SCIP"): OK, version: SCIP 10.0.0 [LP solver: SoPlex 8.0.0]
Tiny MIP: status OPTIMAL, value 5 (expected OPTIMAL, 5), x = 1, y = 2
Interrupt: InterruptSolve() returned True; solve status FEASIBLE, returned 0.4 ms after the interrupt (interrupt sent at 1.00 s).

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
### Round 6: tighter Stage A, cheap upper bound, proof without deadlocks, capacity check, witness minimisation
#### equal thresholds: items, fluids 1/h, energy 1 MJ/h (relative weights, deadlock: Φ > 0.0002778)
Bounds of u for 49 chests: 0.674 s, failed LPs 0 (first attempts that failed and were retried with the primal simplex: ABNORMAL 14); max u ≤ 0 (the chest alone is balanced; z can be fixed to Min) for 8; min u ≥ 0 for 0; chests that still need a binary: 41. Largest max u 0.0925, median 0.00124; smallest min u -1.
  Cheap upper bound of max Φ, 49 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 51.88/h = 51.88/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 2.071E+04/h = 2.071E+04/h (threshold 1/h).
Witness (tight bounds): FEASIBLE in 0.028 s, nodes 1; Φ 1.013/h; chests at Min (full) 48, at Max 1.
  Minimised towards all Max: chests at Min (full): 5 [py-construction-robot-mk01@normal, py-roboport-mk01@normal, py-recharge-station-mk01@normal, py-ze@normal, blueprint-deployer2@normal], Φ 1.51/h, 0.337 s.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.0004194/s
  Minimised towards all Min: chests at Max (requesting): 1 [py-science-pack-1@normal], Φ 1.013/h, 0.010 s.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.0002814/s
Max Φ, all chests, box bounds (30 s limit): FEASIBLE, Φ 31.48/h, bound 38.28/h, 30.001 s, nodes 41206.
Max Φ, all chests, tight bounds (30 s limit): FEASIBLE, Φ 31.48/h, bound 33.82/h, 30.001 s, nodes 64320.
  Cheap upper bound of max Φ, 10 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 10.24/h = 10.24/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 2041/h = 2041/h (threshold 1/h).
  Proof, 10 chests, box bounds: PROVEN: no deadlock; OPTIMAL, Φ 0/h, bound 0.6049/h, 0.310 s, nodes 351.
  Proof, 10 chests, tight bounds: PROVEN: no deadlock; OPTIMAL, Φ 1.486E-11/h, bound 0.4331/h, 0.054 s, nodes 16.
  Cheap upper bound of max Φ, 20 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 17.46/h = 17.46/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 4354/h = 4354/h (threshold 1/h).
  Proof, 20 chests, box bounds: no deadlock found, NOT proven; FEASIBLE, Φ 1.998E-11/h, bound 2.203/h, 30.001 s, nodes 81800.
  Proof, 20 chests, tight bounds: PROVEN: no deadlock; OPTIMAL, Φ 0.0001549/h, bound 0.8884/h, 5.279 s, nodes 10241.
  Cheap upper bound of max Φ, 30 chests searched, from all searched at Min: Φ(base) 21.44/h (OPTIMAL) + 17.04/h = 38.48/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 1.056E+04/h = 1.056E+04/h (threshold 1/h).
  Proof, 30 chests, box bounds: deadlock found, max not proven; FEASIBLE, Φ 27.41/h, bound 34.45/h, 30.001 s, nodes 42177.
  Proof, 30 chests, tight bounds: deadlock, max Φ proven; OPTIMAL, Φ 27.41/h, bound 28.37/h, 1.289 s, nodes 992.
  Cheap upper bound of max Φ, 40 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 50.77/h = 50.77/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 1.411E+04/h = 1.411E+04/h (threshold 1/h).
  Proof, 40 chests, box bounds: deadlock found, max not proven; FEASIBLE, Φ 7.251/h, bound 10.29/h, 30.001 s, nodes 62417.
  Proof, 40 chests, tight bounds: deadlock found, max not proven; FEASIBLE, Φ 7.251/h, bound 11.51/h, 30.001 s, nodes 62163.
Variant without deadlocks: 1 links relaxed in 1 iterations, 1.4 s (last proof 0.003 s, nodes 0): py-construction-robot-mk01@normal_recipe may be over-produced.
Bounds of u for 49 chests: 0.676 s, failed LPs 0 (first attempts that failed and were retried with the primal simplex: ABNORMAL 4); max u ≤ 0 (the chest alone is balanced; z can be fixed to Min) for 49; min u ≥ 0 for 18; chests that still need a binary: 0. Largest max u 1E-06, median 1E-06; smallest min u -1.
  Cheap upper bound of max Φ, 49 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 0.04145/h = 0.04145/h; from all searched at Max: Φ(base) 1.153E-13/h (OPTIMAL) + 1.99E+04/h = 1.99E+04/h (threshold 1/h).
  Full proof on the variant (49 chests, witness form), box bounds: NOT_SOLVED (not proven), 30.001 s, nodes 56237.
  Full proof on the variant (49 chests, witness form), tight bounds: INFEASIBLE (PROVEN: no deadlock), 0.003 s, nodes 0.
  Max Φ on the variant, box bounds (30 s limit): FEASIBLE, Φ 2.198E-11/h, bound 23.42/h, 30.001 s, nodes 42822.
  Max Φ on the variant, tight bounds (30 s limit): FEASIBLE, Φ 0.000477/h, bound 0.02312/h, 30.001 s, nodes 78232.
  Stage B on the variant: 8542 states in 19.5 s; deadlocks 0; sized below the threshold 0.
  Capacity check: 0 witnesses in 30.1 s; not decided: the MILP ended with NOT_SOLVED after 30.0 s. Columns whose maximum rose above the Stage B result: 0; largest relative increase 0.
  Additive capacities (sum of the single-chest solutions, sufficient by construction): buildings in total 3433.5; worst case found 1989.8; nominal (all Max) 1431.7. Columns where the additive capacity is below the worst case found 16, above 228.
#### default thresholds: items 1/h, fluids 100/h, energy 1 MJ/h (relative weights, deadlock: Φ > 0.0002778)
Bounds of u for 49 chests: 0.721 s, failed LPs 0 (first attempts that failed and were retried with the primal simplex: ABNORMAL 7); max u ≤ 0 (the chest alone is balanced; z can be fixed to Min) for 8; min u ≥ 0 for 0; chests that still need a binary: 41. Largest max u 0.0925, median 0.00124; smallest min u -1.
  Cheap upper bound of max Φ, 49 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 51.87/h = 51.87/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 2.071E+04/h = 2.071E+04/h (threshold 1/h).
Witness (tight bounds): FEASIBLE in 0.027 s, nodes 1; Φ 1.013/h; chests at Min (full) 48, at Max 1.
  Minimised towards all Max: chests at Min (full): 5 [py-construction-robot-mk01@normal, py-roboport-mk01@normal, py-recharge-station-mk01@normal, py-ze@normal, blueprint-deployer2@normal], Φ 1.51/h, 0.301 s.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.0004194/s
  Minimised towards all Min: chests at Max (requesting): 1 [py-science-pack-1@normal], Φ 1.013/h, 0.006 s.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.0002814/s
Max Φ, all chests, box bounds (30 s limit): FEASIBLE, Φ 31.48/h, bound 40.54/h, 30.004 s, nodes 49619.
Max Φ, all chests, tight bounds (30 s limit): FEASIBLE, Φ 31.48/h, bound 33.22/h, 30.001 s, nodes 62283.
  Cheap upper bound of max Φ, 10 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 10.24/h = 10.24/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 2041/h = 2041/h (threshold 1/h).
  Proof, 10 chests, box bounds: PROVEN: no deadlock; OPTIMAL, Φ 1.789E-06/h, bound 0.4881/h, 0.064 s, nodes 1.
  Proof, 10 chests, tight bounds: PROVEN: no deadlock; OPTIMAL, Φ 6.238E-08/h, bound 0.4038/h, 0.043 s, nodes 4.
  Cheap upper bound of max Φ, 20 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 17.46/h = 17.46/h; from all searched at Max: Φ(base) 1.153E-13/h (OPTIMAL) + 4354/h = 4354/h (threshold 1/h).
  Proof, 20 chests, box bounds: PROVEN: no deadlock; OPTIMAL, Φ 0/h, bound 0.7285/h, 0.056 s, nodes 1.
  Proof, 20 chests, tight bounds: PROVEN: no deadlock; OPTIMAL, Φ 4.087E-14/h, bound 0.9089/h, 0.681 s, nodes 1021.
  Cheap upper bound of max Φ, 30 chests searched, from all searched at Min: Φ(base) 21.44/h (OPTIMAL) + 17.04/h = 38.47/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 1.056E+04/h = 1.056E+04/h (threshold 1/h).
  Proof, 30 chests, box bounds: deadlock found, max not proven; FEASIBLE, Φ 27.41/h, bound 28.92/h, 30.001 s, nodes 50744.
  Proof, 30 chests, tight bounds: deadlock, max Φ proven; OPTIMAL, Φ 27.41/h, bound 28.29/h, 0.116 s, nodes 2.
  Cheap upper bound of max Φ, 40 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 50.76/h = 50.76/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 1.411E+04/h = 1.411E+04/h (threshold 1/h).
  Proof, 40 chests, box bounds: deadlock found, max not proven; FEASIBLE, Φ 7.251/h, bound 11.13/h, 30.001 s, nodes 46933.
  Proof, 40 chests, tight bounds: deadlock found, max not proven; FEASIBLE, Φ 7.251/h, bound 9.875/h, 30.001 s, nodes 63349.
Variant without deadlocks: 1 links relaxed in 1 iterations, 1.4 s (last proof 0.003 s, nodes 0): py-construction-robot-mk01@normal_recipe may be over-produced.
Bounds of u for 49 chests: 0.576 s, failed LPs 0 (first attempts that failed and were retried with the primal simplex: ABNORMAL 14); max u ≤ 0 (the chest alone is balanced; z can be fixed to Min) for 49; min u ≥ 0 for 18; chests that still need a binary: 0. Largest max u 1E-06, median 1E-06; smallest min u -1.
  Cheap upper bound of max Φ, 49 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 0.04145/h = 0.04145/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 1.99E+04/h = 1.99E+04/h (threshold 1/h).
  Full proof on the variant (49 chests, witness form), box bounds: NOT_SOLVED (not proven), 30.001 s, nodes 55227.
  Full proof on the variant (49 chests, witness form), tight bounds: INFEASIBLE (PROVEN: no deadlock), 0.003 s, nodes 0.
  Max Φ on the variant, box bounds (30 s limit): FEASIBLE, Φ 1.377E-10/h, bound 7.523/h, 30.001 s, nodes 39441.
  Max Φ on the variant, tight bounds (30 s limit): FEASIBLE, Φ 0.0001929/h, bound 0.02075/h, 30.001 s, nodes 67012.
  Stage B on the variant: 8542 states in 19.4 s; deadlocks 0; sized below the threshold 0.
  Capacity check: 0 witnesses in 30.0 s; not decided: the MILP ended with NOT_SOLVED after 30.0 s. Columns whose maximum rose above the Stage B result: 0; largest relative increase 0.
  Additive capacities (sum of the single-chest solutions, sufficient by construction): buildings in total 3433.5; worst case found 1989.8; nominal (all Max) 1431.7. Columns where the additive capacity is below the worst case found 16, above 228.
