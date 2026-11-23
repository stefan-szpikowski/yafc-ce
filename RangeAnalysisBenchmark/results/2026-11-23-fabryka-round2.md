# Range analysis benchmark
Date: 2026-11-23 04:08, project: fabryka.yafc, data: /home/user/testdata/Factorio/data, mods: /home/user/testdata/Factorio/mods
Settings: BenchmarkSettings { pageFilter = , milpTime = 00:02:00, maxSolves = 20000, subsetSize = 10, subsets = 3, randomCorners = 500, seed = 1, thresholdPerHour = 1, scaleRows = False }
Loaded in 3.2 s, errors: None.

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
### Independent groups of chests
Computed in 15.4 ms.
Naive split (any shared link connects): 1 groups, chests per group: [49].
Decoupling links: 1 of 324 constrained links.
Fine split (without the decoupling links): 1 groups, chests per group: [49]; 0 chests can never take part in a deadlock: [].
  Group 1: 49 chests, 321 recipes, 323 links. First witness: FEASIBLE in 0.562 s. Max Φ: 0.008745 (bound 0.01838, FEASIBLE) in 120.003 s → DEADLOCK. Chests: [py-construction-robot-mk01@normal, py-roboport-mk01@normal, py-recharge-station-mk01@normal, py-ze@normal, blueprint-deployer2@normal, storage-chest@normal, train-stop@normal, rail-signal@normal, rail-chain-signal@normal, rail@normal, long-handed-inserter@normal, inserter@normal, burner-inserter@normal, splitter@normal, underground-belt@normal, transport-belt@normal, small-lamp@normal, medium-electric-pole@normal, small-electric-pole@normal, pipe-to-ground@normal, pipe@normal, iron-chest@normal, gearbox-mk01@normal, steel-chest@normal, shaft-mk01@normal, brake-mk01@normal, controler-mk01@normal, utility-box-mk01@normal, electronic-circuit@normal, inductor1@normal, small-parts-01@normal, copper-cable@normal, intermetallics@normal, duralumin@normal, aluminium-plate@normal, titanium-plate@normal, nickel-plate@normal, steel-plate@normal, iron-plate@normal, copper-plate@normal, glass@normal, stone-brick@normal, concrete@normal, py-asphalt@normal, py-limestone@normal, automation-science-pack@normal, logistic-science-pack@normal, py-science-pack-1@normal, lead-plate@normal]
Groups total: first witness 0.562 s, max Φ / proof 120.003 s; 1 groups deadlock; all groups decided: False.
### Stage A: deadlock MILP (SCIP), all chests
Status FEASIBLE, max Φ = 0.00874519, bound = 0.0101814, time 120.003 s, nodes 234403.
Result: DEADLOCK found (counter-example below).
Witness, chests at Max: [py-ze@normal, blueprint-deployer2@normal, storage-chest@normal, train-stop@normal, rail-signal@normal, rail-chain-signal@normal, rail@normal, inserter@normal, splitter@normal, underground-belt@normal, transport-belt@normal, pipe@normal, controler-mk01@normal, utility-box-mk01@normal, electronic-circuit@normal, inductor1@normal, small-parts-01@normal, copper-cable@normal, aluminium-plate@normal, titanium-plate@normal, nickel-plate@normal, steel-plate@normal, copper-plate@normal, glass@normal, concrete@normal, py-asphalt@normal, py-limestone@normal, py-science-pack-1@normal]
Witness, chests at Min: [py-construction-robot-mk01@normal, py-roboport-mk01@normal, py-recharge-station-mk01@normal, long-handed-inserter@normal, burner-inserter@normal, small-lamp@normal, medium-electric-pole@normal, small-electric-pole@normal, pipe-to-ground@normal, iron-chest@normal, gearbox-mk01@normal, steel-chest@normal, shaft-mk01@normal, brake-mk01@normal, intermetallics@normal, duralumin@normal, iron-plate@normal, stone-brick@normal, automation-science-pack@normal, logistic-science-pack@normal, lead-plate@normal]
Involved rows (largest |u| first): py-construction-robot-mk01@normal_recipe (-1, Equal), py-roboport-mk01@normal_recipe (-1, Equal), py-recharge-station-mk01@normal_recipe (-1, Equal), long-handed-inserter@normal_recipe (-1, Equal), medium-electric-pole@normal_recipe (-1, Equal), small-electric-pole@normal_recipe (-1, Equal), pipe-to-ground@normal_recipe (-1, Equal), iron-chest@normal_recipe (-1, Equal), brake-mk01@normal_recipe (-1, Equal), automation-science-pack@normal_recipe (-1, Equal), logistic-science-pack@normal_recipe (-1, Equal), lead-plate@normal_recipe (-1, Equal), zinc-chloride@normal_recipe (1, Equal), warm-stone-brick@normal_recipe (-1, Equal), alien-sample01@normal_recipe (-1, Equal), … (105 rows)
Verification of the witness: phase-1 LP Φ = 0.00874519 (OPTIMAL); feasibility LP with strict tolerances: INFEASIBLE; normal Yafc LP (relaxed tolerance): INFEASIBLE.
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.008745/s
Variant "stop at the first state with Φ ≥ ε": status FEASIBLE, Φ = 0.00238263, time 0.714 s, nodes 1.
  Its witness: phase-1 Φ = 0.00238263; chests at Max: [py-ze@normal, blueprint-deployer2@normal, storage-chest@normal, train-stop@normal, rail@normal, burner-inserter@normal, splitter@normal, underground-belt@normal, medium-electric-pole@normal, small-electric-pole@normal, pipe-to-ground@normal, iron-chest@normal, steel-chest@normal, shaft-mk01@normal, brake-mk01@normal, controler-mk01@normal, utility-box-mk01@normal, electronic-circuit@normal, inductor1@normal, small-parts-01@normal, intermetallics@normal, duralumin@normal, aluminium-plate@normal, nickel-plate@normal, steel-plate@normal, glass@normal, stone-brick@normal, concrete@normal, py-asphalt@normal, py-limestone@normal, automation-science-pack@normal, logistic-science-pack@normal, py-science-pack-1@normal]
  Unbalanced links in the phase-1 solution (1): py-construction-robot-mk01@normal_recipe surplus 0.002383/s
Proof that no state reaches Φ ≥ 0.01312 (1.5 × max Φ): status NOT_SOLVED (INFEASIBLE = proven), time 120.004 s, nodes 273466.
### Subset 1: 10 chests searched [py-roboport-mk01@normal, rail-chain-signal@normal, long-handed-inserter@normal, inserter@normal, iron-chest@normal, gearbox-mk01@normal, brake-mk01@normal, duralumin@normal, steel-plate@normal, lead-plate@normal], others at Max
Decomposition check: Φ of the whole sheet vs the sum over the 1 groups: 0 of 1024 states differ (largest difference 0).
Stage A: MILP max Φ = 1.9082E-17 (OPTIMAL, 0.322 s); brute force max Φ = 3.43422E-16 (1024 LPs, 27.3 s, 0 deadlocked states, 0 failed LPs). AGREE. First-witness variant: INFEASIBLE, 0.121 s, AGREES on deadlock yes/no
Stage B: 315 columns with a non-zero maximum. Seeds: 280/315 correct (22 solves); seeds + Jacobian: 315/315 correct (464 solves, of which 320 perturbations; 144 corners) vs brute force 1024 solves.
  Brute force: 0 infeasible and 0 abnormal states (solved by the relaxed LP although deadlocked: 0; called infeasible although feasible: 0; abnormal although feasible: 0); average LP 1.34 ms. 
### Subset 2: 10 chests searched [rail-chain-signal@normal, burner-inserter@normal, splitter@normal, transport-belt@normal, steel-chest@normal, small-parts-01@normal, duralumin@normal, iron-plate@normal, py-asphalt@normal, py-limestone@normal], others random
Decomposition check: Φ of the whole sheet vs the sum over the 1 groups: 0 of 1024 states differ (largest difference 0).
Stage A: MILP max Φ = 0.000880343 (OPTIMAL, 0.357 s); brute force max Φ = 0.000880343 (1024 LPs, 20.7 s, 512 deadlocked states, 0 failed LPs). AGREE. First-witness variant: FEASIBLE, 0.042 s, AGREES on deadlock yes/no
Stage B: 260 columns with a non-zero maximum. Seeds: 183/260 correct (22 solves); seeds + Jacobian: 241/260 correct (592 solves, of which 390 perturbations; 202 corners) vs brute force 1024 solves.
  Brute force: 512 infeasible and 0 abnormal states (solved by the relaxed LP although deadlocked: 0; called infeasible although feasible: 0; abnormal although feasible: 0); average LP 1.25 ms. Worst miss: coal-gas-void@normal 0.2122 instead of 0.2174 (2.4 % lower). 
### Subset 3: 10 chests searched [py-construction-robot-mk01@normal, py-roboport-mk01@normal, py-ze@normal, blueprint-deployer2@normal, rail-signal@normal, splitter@normal, small-lamp@normal, shaft-mk01@normal, copper-cable@normal, titanium-plate@normal], others random
Decomposition check: Φ of the whole sheet vs the sum over the 1 groups: 0 of 1024 states differ (largest difference 0).
Stage A: MILP max Φ = 0 (OPTIMAL, 0.098 s); brute force max Φ = 2.8585E-16 (1024 LPs, 18.5 s, 0 deadlocked states, 0 failed LPs). AGREE. First-witness variant: INFEASIBLE, 0.141 s, AGREES on deadlock yes/no
Stage B: 293 columns with a non-zero maximum. Seeds: 258/293 correct (22 solves); seeds + Jacobian: 293/293 correct (425 solves, of which 290 perturbations; 135 corners) vs brute force 1024 solves.
  Brute force: 0 infeasible and 0 abnormal states (solved by the relaxed LP although deadlocked: 0; called infeasible although feasible: 0; abnormal although feasible: 0); average LP 1.35 ms. 
### Stage A scaling (maximise Φ, stop at absolute gap ε; other chests at Max)
  10 chests: PROVEN: no deadlock; status OPTIMAL, Φ = 0, bound = 0.000168, time 0.334 s, nodes 351.
  20 chests: PROVEN: no deadlock; status OPTIMAL, Φ = 5.551E-15, bound = 0.0001164, time 80.719 s, nodes 253360.
  30 chests: deadlock found, max not proven; status FEASIBLE, Φ = 0.007613, bound = 0.00821, time 120.001 s, nodes 170084.
  40 chests: deadlock found, max not proven; status FEASIBLE, Φ = 0.002014, bound = 0.002777, time 120.004 s, nodes 283858.
  49 chests: deadlock found, max not proven; status FEASIBLE, Φ = 0.008745, bound = 0.01018, time 120.003 s, nodes 235534.
### Stage B: worst-case sizing, all chests
Simple states (at most 2 chests differ from all Max / all Min): 2452 states in 18.01 s (with the strict check), 343 of them deadlock.
Stage B's first deadlock: after 8.736 s and 1285 LP solves, Φ = 0.002482, chests at Max: [py-roboport-mk01@normal, rail@normal]. Deadlocks met by Stage B in total: 527.
Simple states + Jacobian: 15250 solves (7840 perturbations, 7410 corners) in 75.61 s, average LP 1.18 ms.
Columns whose maximum the Jacobian search raised above the simple states: 120. Infeasible states met: 1167, abnormal: 19; solved by the relaxed Yafc LP although deadlocked: 0; called infeasible although feasible: 643; abnormal although feasible: 16. (Times include only the Yafc LP, not the strict check.)
Random corners: 500 distinct, 61 infeasible, 11 abnormal; columns where a random corner beats the search: 0.
Largest worst-case / nominal building ratios (buildings = recipes per second × recipe time):
  coal-gas-void@normal: nominal 0, worst case found 51.95 (unused in the nominal solution)
  coal-gas-from-coke@normal: nominal 0, worst case found 103.1 (unused in the nominal solution)
  biomass-bones@normal: nominal 0, worst case found 18.76 (unused in the nominal solution)
  aromatics-from-naphthalene@normal: nominal 0, worst case found 6.204 (unused in the nominal solution)
  workers-food@normal: nominal 0, worst case found 13.15 (unused in the nominal solution)
  coke-co2@normal: nominal 0, worst case found 2.882 (unused in the nominal solution)
  starch@normal: nominal 0, worst case found 1.315 (unused in the nominal solution)
  powdered-ralesia-seeds@normal: nominal 0, worst case found 1.753 (unused in the nominal solution)
  biomass-meat@normal: nominal 0.1063, worst case found 14.99 (×141)
  biomass-blood@normal: nominal 0.4466, worst case found 22.51 (×50.4)
Columns whose worst case is above the nominal solution: 132 of 322.
Flow ranges of the 10 goods without a link (raw inputs < 0, surplus > 0), the largest 15 (net production − consumption of the page, over the evaluated corners):
  water@15@normal: -9505 … 0 (nominal -4922)
  gasoline@normal: 0 … 1222 (nominal 53.69)
  petroleum-gas@normal: -383.1 … 0 (nominal -383)
  nitrogen@normal: -1.843 … 310.7 (nominal 309.5)
  coke-oven-gas@100@normal: 0 … 248.5 (nominal 248.5)
  stone@normal: -6.665 … 21.17 (nominal 9.996)
  gravel@normal: -5.019 … 9.395 (nominal 3.794)
  tall-oil@normal: 0 … 1.667 (nominal 0.8169)
  acetone@normal: 0 … 0.6947 (nominal 0.3404)
  advanced-circuit@normal: -0.01 … 0 (nominal -0.01)
Electricity (electricity@normal, linked): net -1.878E-11 … 1.885E-12, total production 0 … 3611 (MW).

## Page "arkusz"
Normal Yafc solve: OK
No desired products that can be chests; skipped.

## Page "Iron nexelit antimony special alloy"
Normal Yafc solve: OK
No desired products that can be chests; skipped.

## Decomposition diagnostics (separate run with --only decomposition)
### Independent groups of chests
Computed in 31.1 ms.
Naive split (any shared link connects): 1 groups, chests per group: [49].
Decoupling links: 1 of 324 constrained links: [antimonium-ore@normal_recipe].
Why the other links couple: a producer has another linked product (by-product): 190 (e.g. blueprint-deployer2@normal_recipe, storage-chest@normal_recipe, train-stop@normal_recipe, rail-signal@normal_recipe, rail-chain-signal@normal_recipe); an input of a producer is coupled: 133 (e.g. py-construction-robot-mk01@normal_recipe, py-roboport-mk01@normal_recipe, py-recharge-station-mk01@normal_recipe, py-ze@normal_recipe, electronic-circuit@normal_recipe)
By-products that couple the most links: ash@normal_recipe (76), coke@normal_recipe (17), hydrogen@normal_recipe (12), meat@normal_recipe (10), guts@normal_recipe (10), stone-brick@normal_recipe (10), brain@normal_recipe (9), iron-oxide@normal_recipe (9), bones@normal_recipe (7), skin@normal_recipe (7)
  electricity@normal_recipe: an input of a producer is coupled.
Fine split (without the decoupling links): 1 groups, chests per group: [49]; 0 chests can never take part in a deadlock: [].
Groups total: first witness 0.000 s, max Φ / proof 0.000 s; 0 groups deadlock; all groups decided: True.
