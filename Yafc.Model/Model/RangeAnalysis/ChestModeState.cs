using System;
using System.Collections.Generic;

namespace Yafc.Model;

/// <summary>
/// The state of the output chest mode (<see cref="ProductionTable.rangeAnalysisEnabled"/>) of the root tables that share it: whether the mode is
/// on, its analysis, and the scenario that the tables show. It is not saved and not recorded in the undo history.
/// </summary>
/// <param name="tables">Returns the root tables that share this state; their desired products are the chests.</param>
/// <param name="recalculate">Solves the tables again, after the mode or the shown scenario changed.</param>
/// <param name="reportChange">Tells the pages of the tables that the analysis or the shown scenario changed, so that they are drawn again.</param>
internal sealed class ChestModeState(Func<IEnumerable<ProductionTable>> tables, Action recalculate, Action reportChange) {
    public bool enabled { get; set; }
    public RangeAnalysis? rangeAnalysis { get; set; }
    public ChestScenario? scenario { get; set; }
    /// <summary>The scenarios that the player viewed, the most recent first.</summary>
    public List<ChestScenario> history { get; } = [];
    public IEnumerable<ProductionTable> tables => tables();

    public void Recalculate() => recalculate();
    public void ReportChange() => reportChange();
}
