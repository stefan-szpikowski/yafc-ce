using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Google.OrTools.LinearSolver;

namespace Yafc.RangeAnalysisBenchmark;

/// <summary>
/// The SCIP smoke test of RFC §6.1: create the solver, solve a tiny MIP, and interrupt a long solve from another thread.
/// </summary>
internal static class SolverChecks {
    public static void Run(Report report) {
        report.Section("SCIP smoke test");
        using (Solver? solver = Solver.CreateSolver("SCIP")) {
            if (solver == null) {
                report.Line("Solver.CreateSolver(\"SCIP\") returned null: SCIP is NOT available.");
                return;
            }

            report.Line($"Solver.CreateSolver(\"SCIP\"): OK, version: {solver.SolverVersion()}");

            // max x + 2y, x + y <= 3.5, x, y integer in [0, 2]: optimum x = 1, y = 2, value 5.
            Variable x = solver.MakeIntVar(0, 2, "x");
            Variable y = solver.MakeIntVar(0, 2, "y");
            Constraint c = solver.MakeConstraint(double.NegativeInfinity, 3.5);
            c.SetCoefficient(x, 1);
            c.SetCoefficient(y, 1);
            solver.Objective().SetCoefficient(x, 1);
            solver.Objective().SetCoefficient(y, 2);
            solver.Objective().SetMaximization();
            var status = solver.Solve();
            report.Line($"Tiny MIP: status {status}, value {solver.Objective().Value()} (expected OPTIMAL, 5), x = {x.SolutionValue()}, y = {y.SolutionValue()}");
        }

        using (Solver solver = Solver.CreateSolver("SCIP")) {
            // A market split instance (Cornuéjols & Dawande): hard for branch and bound, so it runs until interrupted.
            Random random = new(1);
            const int rows = 6, columns = 50;
            Variable[] vars = new Variable[columns];

            for (int j = 0; j < columns; j++) {
                vars[j] = solver.MakeBoolVar("x" + j);
            }

            for (int i = 0; i < rows; i++) {
                int sum = 0;
                int[] coefficients = new int[columns];

                for (int j = 0; j < columns; j++) {
                    coefficients[j] = random.Next(100);
                    sum += coefficients[j];
                }

                Variable plus = solver.MakeNumVar(0, double.PositiveInfinity, "s+" + i);
                Variable minus = solver.MakeNumVar(0, double.PositiveInfinity, "s-" + i);
                Constraint c = solver.MakeConstraint(sum / 2, sum / 2);

                for (int j = 0; j < columns; j++) {
                    c.SetCoefficient(vars[j], coefficients[j]);
                }

                c.SetCoefficient(plus, 1);
                c.SetCoefficient(minus, -1);
                solver.Objective().SetCoefficient(plus, 1);
                solver.Objective().SetCoefficient(minus, 1);
            }

            solver.Objective().SetMinimization();
            solver.SetTimeLimit(60_000);
            Stopwatch time = Stopwatch.StartNew();
            Task<Solver.ResultStatus> solve = Task.Run(solver.Solve);
            Thread.Sleep(1000);

            if (solve.IsCompleted) {
                report.Line($"Interrupt: NOT TESTED, the test MIP finished before the interrupt ({solve.Result}).");
                return;
            }

            bool supported = solver.InterruptSolve();
            TimeSpan interruptedAt = time.Elapsed;

            if (!solve.Wait(TimeSpan.FromSeconds(30))) {
                report.Line($"InterruptSolve returned {supported}, but the solve did not stop within 30 s.");
                solve.Wait();
            }

            TimeSpan stoppedAt = time.Elapsed;
            report.Line($"Interrupt: InterruptSolve() returned {supported}; solve status {solve.Result}, "
                + $"returned {(stoppedAt - interruptedAt).TotalMilliseconds:F1} ms after the interrupt (interrupt sent at {interruptedAt.TotalSeconds:F2} s).");
        }
    }
}
