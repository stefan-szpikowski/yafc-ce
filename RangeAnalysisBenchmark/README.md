# Range analysis benchmark (temporary, not for upstream)

Measures the algorithms of the range analysis RFC (Stage A: deadlock MILP with SCIP, Stage B: worst-case sizing with GLOP) on the
pages of a real project, before PR 2. It loads the project without the GUI, solves every page normally, takes the `SolverModel`
of the page, and adds what the analysis needs (chests, recipe times, flows of all goods).

Build and run (Linux; `LD_LIBRARY_PATH` is needed so that `liblua52.so` is found):

```
dotnet build RangeAnalysisBenchmark/RangeAnalysisBenchmark.csproj -c Release
cd RangeAnalysisBenchmark/bin/Release/net10.0
LD_LIBRARY_PATH=$PWD ./RangeAnalysisBenchmark --data <factorio>/data --mods <factorio>/mods --project <file.yafc> --out report.md \
    [--page <name substring>] [--milp-seconds 120] [--max-solves 20000] [--subset-size 10] [--subsets 3] [--random 500] [--seed 1] \
    [--threshold-per-hour 1] [--scaled-rows 0] [--only decomposition|round3|round4|round4b|thresholds|thresholds-b|round6] [--configs 0,5]
```

A state deadlocks when its smallest total unbalanced flow (Φ, in the units of the links) is above `--threshold-per-hour` / 3600 per
second. With `--scaled-rows 1` the rows are weighted by 1 / (largest coefficient) instead (round 1 used that, with a threshold of 1e-6).

`--only thresholds` (round 5) compares per-type thresholds for items, fluids and energy, combined as "Σ (s⁺ + s⁻) / θ of the link's
type is above 1": each row is weighted with 1 / θ and the threshold is 1. It checks the witnesses, the MILP against brute force, the proof time and
the Stage B classification for equal thresholds and for fluid thresholds of 100, 10000 and 0.01 times the item threshold, with the
weights applied "normalised" (1 / θ, threshold 1) or "relative" (θ_item / θ, threshold θ_item). `--only thresholds-b` runs only Stage B;
`--configs` selects configurations by index (see `RunThresholdExperiment`).

`--only round6` (review of the design) runs, for equal thresholds and for the default ones (fluids 100/h; `--configs 0,1`): the bounds
of the dual variables u of the chest rows (2 LPs per chest) and the cheap upper bound of max Φ from them, the Stage A MILP with these
bounds against the box bounds on the chest subsets of round 5, witness minimisation, a variant of the sheet without deadlocks (the
links of each witness may be over-produced / over-consumed) with the full proof on it, and on that variant a capacity check (the Stage A
MILP with the Stage B maxima as caps) and the additive capacities (sum of the single-chest solutions). See `Round6.cs`.

Only the mods enabled in `mods/mod-list.json` are loaded. Pass a copy of the project file.

What the report contains, for each page with desired products in the root table (the chests, Min = 0, Max = the amount):
* SCIP smoke test: creation, a tiny MIP, and `InterruptSolve` from another thread.
* Sheet statistics, and a check that the benchmark's copy of the LP gives the same solution as the normal solve.
* Stage A on all chests: max Φ with the witness, checked by a phase-1 LP, a strict LP and the normal Yafc LP; the unbalanced links of
  the witness; the "first witness" variant; a proof attempt above the maximum.
* The split of the chests into independent groups (see `Decomposition.cs`), why links couple, and Stage A on each group.
* Brute force over 2^10 corners of random chest subsets, for Stage A (max Φ) and Stage B (largest recipes per second per column).
* Stage A time against the number of chests (10, 20, 30, …).
* Stage B on all chests: all simple states (at most 2 chests differ from all Max / all Min), the deadlocks Stage B meets, Jacobian search, random corners as a check, worst case against nominal buildings, flow ranges,
  electricity production.

Changes outside this folder: `InternalsVisibleTo` in `Yafc.Model.csproj`, and `ProductionTable.BuildSolverModel` is internal.

Results: `results/`.
