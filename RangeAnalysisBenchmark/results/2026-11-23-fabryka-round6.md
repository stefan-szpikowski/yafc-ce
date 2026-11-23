# Round 6: review of the design (tighter Stage A, cheap bound, proof without deadlocks, capacity check, witness minimisation)

Sheet: fabryka.yafc, page "New page" (49 chests, Min = 0, no fixed buildings, all other links "= 0").
Raw output: `2026-11-23-fabryka-round6-run1.md` (MILP limit 60 s; 14 bound LPs failed with GLOP's warm-started dual simplex and
kept the box bounds) and `2026-11-23-fabryka-round6-run2.md` (limit 30 s; failed bound LPs retried with the primal simplex in a fresh
instance, all succeeded).

## Summary
| Test | Box bounds (rounds 1–5) | Tight bounds of u / cheap bound |
|---|---|---|
| Bounds of u (2 LPs per chest) | — | 0.7 s; median max u 0.0012 instead of 1; 8 of 49 chests balanced alone |
| Cheap upper bound of max Φ (true max ≥ 31.5/h) | MILP after 30–60 s: 33–41/h | 51.9/h in 0.7 s |
| Proof, 10 chests (others at Max), thresholds 1/h | 0.31 s | 0.05 s |
| Proof, 20 chests, thresholds 1/h | not proven in 60 s | 5.3 s (run 2) |
| Max Φ, 30 chests (deadlock 27.4/h), thresholds 1/h | not proven in 60 s | 1.3–2.8 s |
| Proof, 10 / 20 chests, default thresholds (fluids 100/h) | 0.06 / 0.06 s | 0.04 / 0.7 s (slower) |
| Max Φ, 30 chests, default thresholds | not proven in 30–60 s | 0.12 s (run 2) |
| Variant without deadlocks, full proof of 49 chests | not proven in 30–60 s | 0.003 s, 0 nodes |

Findings:
1. All deadlocks of the sheet come from one link: allowing a surplus of py-construction-robot-mk01 (as if the player added a void)
   removes all of them (1 iteration). On that variant every chest alone is perfectly balanced, so the sum of the single-chest
   imbalances (0.04/h, only the safety margins) proves that no state deadlocks: with Min = 0, no fixed columns and zero right-hand
   sides elsewhere, Φ is sublinear and max Φ ≤ Σ_i Φ(only chest i).
2. Witness minimisation: the MILP witness has 48 full chests; greedily moving chests back to Max while the state still deadlocks leaves
   5 (0.3 s); towards Min, one requesting chest (py-science-pack-1, 0.01 s).
3. Capacity check (Stage A MILP with the Stage B maxima as caps on all 322 columns): neither a witness nor a proof in 30–60 s.
4. Additive capacities (sum of the single-chest solutions, sufficient by construction): 3434 buildings, against 1990 for the worst case
   found and 1432 nominal; 16 columns below the worst case found. Too loose to show.
5. Stage B on the variant without deadlocks: 8542 states in 19.5 s (no states below the threshold).
6. GLOP's warm-started dual simplex returned ABNORMAL for 14 of 98 bound LPs (equal thresholds; 7 with the default thresholds); a retry
   with the primal simplex in a fresh instance solved every one.
