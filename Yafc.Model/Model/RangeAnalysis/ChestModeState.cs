using System;
using System.Collections.Generic;

namespace Yafc.Model;

/// <summary>
/// The state of the output chest mode (<see cref="ProductionTable.rangeAnalysisEnabled"/>) of the root tables that share it: whether the mode is
/// on, its analysis, and the scenario that the tables show. It is not saved and not recorded in the undo history.
/// </summary>
/// <param name="tables">Returns the root tables that share this state.</param>
/// <param name="recalculate">Solves the tables again, after the mode or the shown scenario changed.</param>
/// <param name="reportChange">Tells the pages of the tables that the analysis or the shown scenario changed, so that they are drawn again.</param>
internal sealed class ChestModeState(Func<IEnumerable<ProductionTable>> tables, Action recalculate, Action reportChange) {
    public bool enabled { get; set; }
    public RangeAnalysis? rangeAnalysis { get; set; }
    public ChestScenario? scenario { get; set; }
    /// <summary>The scenarios that the player viewed, the most recent first.</summary>
    public List<ChestScenario> history { get; } = [];
    public IEnumerable<ProductionTable> tables => tables();

    /// <summary>
    /// Stops the analysis, and forgets its result and the scenarios. The mode stays on or off.
    /// </summary>
    public void Reset() {
        rangeAnalysis?.Stop();
        scenario = null;
        history.Clear();
    }

    /// <summary>
    /// Solves the tables again. A group solves only while one of its pages is open, so this also makes the Summary page draw the group again,
    /// which then solves it.
    /// </summary>
    public void Recalculate() {
        recalculate();
        reportChange();
    }

    public void ReportChange() => reportChange();
}
