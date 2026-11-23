# Range analysis benchmark
Date: 2026-11-23 20:34, project: fabryka.yafc, data: /home/user/testdata/Factorio/data, mods: /home/user/testdata/Factorio/mods
Settings: BenchmarkSettings { pageFilter = New page, milpTime = 00:01:00, maxSolves = 20000, subsetSize = 10, subsets = 3, randomCorners = 500, seed = 1, thresholdPerHour = 1, scaleRows = False, only = round6, configurations =  }
Loaded in 3.1 s, errors: None.

## SCIP smoke test
Solver.CreateSolver("SCIP"): OK, version: SCIP 10.0.0 [LP solver: SoPlex 8.0.0]
Tiny MIP: status OPTIMAL, value 5 (expected OPTIMAL, 5), x = 1, y = 2
Interrupt: InterruptSolve() returned True; solve status FEASIBLE, returned 0.5 ms after the interrupt (interrupt sent at 1.00 s).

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
Bounds of u for 49 chests: 0.630 s, failed LPs 14; max u ≤ 0 (the chest alone is balanced; z can be fixed to Min) for 7; min u ≥ 0 for 0; chests that still need a binary: 42. Largest max u 1, median 0.00185; smallest min u -1.
  Cheap upper bound of max Φ, 49 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 853.6/h = 853.6/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 2.129E+04/h = 2.129E+04/h (threshold 1/h).
Witness (tight bounds): FEASIBLE in 0.030 s, nodes 1; Φ 1.013/h; chests at Min (full) 48, at Max 1.
  Minimised towards all Max: chests at Min (full): 5 [py-construction-robot-mk01@normal, py-roboport-mk01@normal, py-recharge-station-mk01@normal, py-ze@normal, blueprint-deployer2@normal], Φ 1.51/h, 0.335 s.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.0004194/s
  Minimised towards all Min: chests at Max (requesting): 1 [py-science-pack-1@normal], Φ 1.013/h, 0.010 s.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.0002814/s
Max Φ, all chests, box bounds (60 s limit): FEASIBLE, Φ 31.48/h, bound 37.41/h, 60.002 s, nodes 99745.
Max Φ, all chests, tight bounds (60 s limit): FEASIBLE, Φ 31.48/h, bound 33.55/h, 60.002 s, nodes 91219.
  Cheap upper bound of max Φ, 10 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 13.84/h = 13.84/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 2041/h = 2041/h (threshold 1/h).
  Proof, 10 chests, box bounds: PROVEN: no deadlock; OPTIMAL, Φ 0/h, bound 0.6049/h, 0.312 s, nodes 351.
  Proof, 10 chests, tight bounds: PROVEN: no deadlock; OPTIMAL, Φ 0/h, bound 0.6249/h, 0.057 s, nodes 11.
  Cheap upper bound of max Φ, 20 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 24.63/h = 24.63/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 4356/h = 4356/h (threshold 1/h).
  Proof, 20 chests, box bounds: no deadlock found, NOT proven; FEASIBLE, Φ 1.998E-11/h, bound 1.702/h, 60.001 s, nodes 184497.
  Proof, 20 chests, tight bounds: PROVEN: no deadlock; OPTIMAL, Φ 0.0001573/h, bound 0.8588/h, 30.043 s, nodes 93051.
  Cheap upper bound of max Φ, 30 chests searched, from all searched at Min: Φ(base) 21.44/h (OPTIMAL) + 95.71/h = 117.1/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 1.056E+04/h = 1.056E+04/h (threshold 1/h).
  Proof, 30 chests, box bounds: deadlock found, max not proven; FEASIBLE, Φ 27.41/h, bound 32.29/h, 60.001 s, nodes 83963.
  Proof, 30 chests, tight bounds: deadlock, max Φ proven; OPTIMAL, Φ 27.41/h, bound 28.38/h, 2.777 s, nodes 2932.
  Cheap upper bound of max Φ, 40 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 845.3/h = 845.3/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 1.469E+04/h = 1.469E+04/h (threshold 1/h).
  Proof, 40 chests, box bounds: deadlock found, max not proven; FEASIBLE, Φ 7.251/h, bound 10.18/h, 60.002 s, nodes 133773.
  Proof, 40 chests, tight bounds: deadlock found, max not proven; FEASIBLE, Φ 7.251/h, bound 10.03/h, 60.002 s, nodes 102675.
Variant without deadlocks: 1 links relaxed in 1 iterations, 1.4 s (last proof 0.003 s, nodes 0): py-construction-robot-mk01@normal_recipe may be over-produced.
Bounds of u for 49 chests: 0.686 s, failed LPs 4; max u ≤ 0 (the chest alone is balanced; z can be fixed to Min) for 49; min u ≥ 0 for 18; chests that still need a binary: 0. Largest max u 1E-06, median 1E-06; smallest min u -1.
  Cheap upper bound of max Φ, 49 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 0.04145/h = 0.04145/h; from all searched at Max: Φ(base) 1.153E-13/h (OPTIMAL) + 1.99E+04/h = 1.99E+04/h (threshold 1/h).
  Full proof on the variant (49 chests, witness form), box bounds: NOT_SOLVED (not proven), 60.002 s, nodes 113918.
  Full proof on the variant (49 chests, witness form), tight bounds: INFEASIBLE (PROVEN: no deadlock), 0.003 s, nodes 0.
  Max Φ on the variant, box bounds (60 s limit): FEASIBLE, Φ 2.198E-11/h, bound 23.24/h, 60.002 s, nodes 97129.
  Max Φ on the variant, tight bounds (60 s limit): FEASIBLE, Φ 0.000477/h, bound 0.02217/h, 60.001 s, nodes 159884.
  Stage B on the variant: 8542 states in 19.5 s; deadlocks 0; sized below the threshold 0.
  Capacity check: 0 witnesses in 60.1 s; not decided: the MILP ended with NOT_SOLVED after 60.0 s. Columns whose maximum rose above the Stage B result: 0; largest relative increase 0.
#### default thresholds: items 1/h, fluids 100/h, energy 1 MJ/h (relative weights, deadlock: Φ > 0.0002778)
Bounds of u for 49 chests: 0.676 s, failed LPs 7; max u ≤ 0 (the chest alone is balanced; z can be fixed to Min) for 7; min u ≥ 0 for 0; chests that still need a binary: 42. Largest max u 1, median 0.00185; smallest min u -1.
  Cheap upper bound of max Φ, 49 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 8413/h = 8413/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 2.071E+04/h = 2.071E+04/h (threshold 1/h).
Witness (tight bounds): FEASIBLE in 0.029 s, nodes 1; Φ 1.013/h; chests at Min (full) 48, at Max 1.
  Minimised towards all Max: chests at Min (full): 5 [py-construction-robot-mk01@normal, py-roboport-mk01@normal, py-recharge-station-mk01@normal, py-ze@normal, blueprint-deployer2@normal], Φ 1.51/h, 0.300 s.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.0004194/s
  Minimised towards all Min: chests at Max (requesting): 1 [py-science-pack-1@normal], Φ 1.013/h, 0.006 s.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.0002814/s
Max Φ, all chests, box bounds (60 s limit): FEASIBLE, Φ 31.48/h, bound 38.87/h, 60.002 s, nodes 114128.
Max Φ, all chests, tight bounds (60 s limit): FEASIBLE, Φ 31.48/h, bound 34.01/h, 60.002 s, nodes 123038.
  Cheap upper bound of max Φ, 10 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 369.3/h = 369.3/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 2041/h = 2041/h (threshold 1/h).
  Proof, 10 chests, box bounds: PROVEN: no deadlock; OPTIMAL, Φ 1.789E-06/h, bound 0.4881/h, 0.064 s, nodes 1.
  Proof, 10 chests, tight bounds: PROVEN: no deadlock; OPTIMAL, Φ 1.319E-13/h, bound 0.7756/h, 0.212 s, nodes 221.
  Cheap upper bound of max Φ, 20 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 412.7/h = 412.7/h; from all searched at Max: Φ(base) 1.153E-13/h (OPTIMAL) + 4354/h = 4354/h (threshold 1/h).
  Proof, 20 chests, box bounds: PROVEN: no deadlock; OPTIMAL, Φ 0/h, bound 0.7285/h, 0.055 s, nodes 1.
  Proof, 20 chests, tight bounds: PROVEN: no deadlock; OPTIMAL, Φ 0.0001207/h, bound 0.7819/h, 11.919 s, nodes 32493.
  Cheap upper bound of max Φ, 30 chests searched, from all searched at Min: Φ(base) 21.44/h (OPTIMAL) + 841.7/h = 863.1/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 1.056E+04/h = 1.056E+04/h (threshold 1/h).
  Proof, 30 chests, box bounds: deadlock found, max not proven; FEASIBLE, Φ 27.41/h, bound 28.83/h, 60.001 s, nodes 111727.
  Proof, 30 chests, tight bounds: deadlock, max Φ proven; OPTIMAL, Φ 27.41/h, bound 28.39/h, 6.962 s, nodes 12452.
  Cheap upper bound of max Φ, 40 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 7873/h = 7873/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 1.411E+04/h = 1.411E+04/h (threshold 1/h).
  Proof, 40 chests, box bounds: deadlock found, max not proven; FEASIBLE, Φ 7.251/h, bound 10.68/h, 60.002 s, nodes 104704.
  Proof, 40 chests, tight bounds: deadlock found, max not proven; FEASIBLE, Φ 7.251/h, bound 8.498/h, 60.002 s, nodes 131632.
Variant without deadlocks: 1 links relaxed in 1 iterations, 1.6 s (last proof 0.368 s, nodes 56): py-construction-robot-mk01@normal_recipe may be over-produced.
Bounds of u for 49 chests: 0.522 s, failed LPs 14; max u ≤ 0 (the chest alone is balanced; z can be fixed to Min) for 35; min u ≥ 0 for 18; chests that still need a binary: 14. Largest max u 1, median 1E-06; smallest min u -1.
  Cheap upper bound of max Φ, 49 chests searched, from all searched at Min: Φ(base) 0/h (OPTIMAL) + 1.689E+04/h = 1.689E+04/h; from all searched at Max: Φ(base) 0/h (OPTIMAL) + 1.99E+04/h = 1.99E+04/h (threshold 1/h).
  Full proof on the variant (49 chests, witness form), box bounds: NOT_SOLVED (not proven), 60.002 s, nodes 112620.
  Full proof on the variant (49 chests, witness form), tight bounds: INFEASIBLE (PROVEN: no deadlock), 0.366 s, nodes 56.
  Max Φ on the variant, box bounds (60 s limit): FEASIBLE, Φ 1.377E-10/h, bound 7.338/h, 60.002 s, nodes 92473.
  Max Φ on the variant, tight bounds (60 s limit): FEASIBLE, Φ 0.0001207/h, bound 0.05601/h, 60.002 s, nodes 147421.
  Stage B on the variant: 8542 states in 19.4 s; deadlocks 0; sized below the threshold 0.
  Capacity check: 0 witnesses in 60.1 s; not decided: the MILP ended with NOT_SOLVED after 60.0 s. Columns whose maximum rose above the Stage B result: 0; largest relative increase 0.
