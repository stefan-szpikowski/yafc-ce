# Round 9: a requesting chest takes up to Max (2026-11-25)

## r9-u1-ranges
Chests: 49; nominal buildings of the sheet (all at Max): 7448.2. Threshold 1/h, fluids 100/h.
Round 9 variant: a requesting chest takes any amount from its state's amount up to Max; a full chest exactly Min.
| α = 0 | 7352 (+8330 perturbations), skipped 2352, deadlocks 0, overproducing 2366 | 25.0 s | 3802.0 | 0.0 | 3802.0 | 0.150 (0.000) | 1.001 |
| α = 0.25 | 9271 (+10780 perturbations), skipped 2352, deadlocks 0, overproducing 5185 | 32.0 s | 5130.5 | 1911.6 | 4959.4 | 0.363 (0.250) | 1.001 |
| α = 1 | 5915 (+5635 perturbations), skipped 0, deadlocks 0, overproducing 0 | 17.9 s | 8431.5 | 7448.2 | 8431.5 | 1.000 (1.000) | 1.001 |

## r9-u1-exactfirst
Chests: 49; nominal buildings of the sheet (all at Max): 7448.2. Threshold 1/h, fluids 100/h.
Exact amounts first. Round 9 variant: a requesting chest takes any amount from its state's amount up to Max; a full chest exactly Min.
| α = 0 | 7352 (+5096 perturbations), skipped 2352, deadlocks 0, overproducing 0, exact failed 0 | 17.3 s | 3376.6 | 0.0 | 3376.6 | 0.150 (0.000) | 1.001 |
| α = 0.25 | 9844 (+10192 perturbations), skipped 2352, deadlocks 0, overproducing 0, exact failed 0 | 30.0 s | 4638.9 | 1862.1 | 4640.4 | 0.363 (0.250) | 1.001 |
| α = 1 | 5753 (+5488 perturbations), skipped 0, deadlocks 0, overproducing 0, exact failed 0 | 16.5 s | 8431.9 | 7448.2 | 8431.9 | 1.000 (1.000) | 1.001 |

## r9-f-exact
Chests: 49; nominal buildings of the sheet (all at Max): 1431.7. Threshold 1/h, fluids 100/h.
Exact chest amounts.
| α = 0.25 | 10330 (+9702 perturbations), skipped 2352, deadlocks 786, overproducing 0 | 106.8 s | 2323.2 | 357.9 | - | 0.377 (0.250) | 1.003 |
| α = 1 | 9416 (+8624 perturbations), skipped 0, deadlocks 726, overproducing 0 | 46.4 s | 4153.0 | 1431.7 | - | 1.000 (1.000) | 1.003 |

## r9-f-ranges
Chests: 49; nominal buildings of the sheet (all at Max): 1431.7. Threshold 1/h, fluids 100/h.
Round 9 variant: a requesting chest takes any amount from its state's amount up to Max; a full chest exactly Min.
| α = 0.25 | 10972 (+9114 perturbations), skipped 2352, deadlocks 752, overproducing 5277 | 134.4 s | 2458.7 | 357.9 | - | 0.411 (0.250) | 1.006 |
| α = 1 | 10588 (+9457 perturbations), skipped 0, deadlocks 942, overproducing 926 | 53.4 s | 4152.8 | 1431.7 | - | 1.000 (1.000) | 1.003 |

## r9-f-exactfirst
Chests: 49; nominal buildings of the sheet (all at Max): 1431.7. Threshold 1/h, fluids 100/h.
Exact amounts first. Round 9 variant: a requesting chest takes any amount from its state's amount up to Max; a full chest exactly Min.
| α = 0.25 | 9696 (+5194 perturbations), skipped 2352, deadlocks 678, overproducing 2827, exact failed 5170 | 94.3 s | 2397.3 | 357.9 | - | 0.390 (0.250) | 1.006 |
| α = 1 | 9075 (+8134 perturbations), skipped 0, deadlocks 742, overproducing 917, exact failed 2820 | 47.9 s | 4128.7 | 1431.7 | - | 1.000 (1.000) | 1.003 |

Notes:
- "ranges": a requesting chest row is [amount of the state, Max] (equality rows only), a full chest exactly Min. "exact first": the exact
  amounts first, the ranges only when that solution is not balanced (residual above the threshold).
- With the ranges alone, the cheapest plan overproduces into chests also where it is not needed (ulepszona-1, no deadlocks: 5185 of 9271
  states; Σ +11% at α = 0.25, +13% at α = 0; nominal 1912 instead of 1862). Exact first: identical to round 8 on ulepszona-1.
- fabryka (deadlocks), α = 0.25: exact 2323 / 786 deadlocked states / 107 s; ranges 2459 / 752 / 134 s; exact first 2397 / 678 / 94 s
  (5170 states and points not balanced with the exact amounts; the fallback is the cheapest ranged plan, without minimising the surplus).
- "overproducing" also counts states sized below the threshold (their slack may lie on a chest row), so it is only a rough count.
- The deadlock counts are numbers of visited deadlocked states and depend on the search path.
