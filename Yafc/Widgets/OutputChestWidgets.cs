using System;
using System.Linq;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

/// <summary>
/// Draws the output chests of the output chest mode (<see cref="ProductionTable.rangeAnalysisEnabled"/>): the desired products of the sheets and
/// the goals of the page groups, on the sheets and on the summary.
/// </summary>
public static class OutputChestWidgets {
    /// <summary>
    /// Draws <paramref name="chest"/> with its range "min–max", which the player can edit. In a chest scenario, a full chest shows its minimum in
    /// grey. An edit of the text is applied here; the caller handles the clicks.
    /// </summary>
    /// <param name="table">The root table of a page that has the chest (<see cref="ProductionTable.IsChest"/>).</param>
    public static GoodsWithAmountEvent BuildChest(this ImGui gui, ProductionTable table, IOutputChest chest, SchemeColor iconColor,
        ObjectTooltipOptions tooltipOptions) {

        UnitOfMeasure unit = chest.goods.target.flowUnitOfMeasure;
        string text = DataUtils.FormatAmountRange(chest.rangeMin, chest.amount, unit);

        if (table.scenario?.IsFull(chest) == true) {
            // A full chest is grey, unless its link is unbalanced: then the red of the imbalance is more important.
            if (chest.chestLink?.flags.HasFlags(ProductionLink.Flags.LinkNotMatched) != true) {
                iconColor = SchemeColor.Grey;
            }

            string full = LSs.RangeAnalysisFullChest.L(DataUtils.FormatAmount(chest.rangeMin, unit), DataUtils.FormatAmount(chest.amount, unit));
            tooltipOptions.DrawBelowHeader += gui => gui.BuildText(full, TextBlockDisplayStyle.WrappedText);
        }

        if (table.IsStalled(chest)) {
            tooltipOptions.DrawBelowHeader += gui => gui.BuildText(LSs.RangeAnalysisChestStalled, TextBlockDisplayStyle.WrappedText);
        }

        GoodsWithAmountEvent evt = gui.BuildFactorioObjectWithEditableText(chest.goods, text, out string newText,
            ButtonDisplayStyle.ProductionTableScaled(iconColor), tooltipOptions);

        if (evt == GoodsWithAmountEvent.TextEditing && DataUtils.TryParseAmountRange(newText, out float? min, out float max, unit) && max != 0) {
            SetRange(chest, min, max);
        }

        return evt;
    }

    /// <summary>
    /// Draws the settings of <paramref name="chest"/> for its menu: its minimum, and the buttons that show it full, requesting, or requesting
    /// alone.
    /// </summary>
    /// <param name="table">The root table of a page that has the chest (<see cref="ProductionTable.IsChest"/>).</param>
    /// <returns><see langword="true"/> if the player changed the minimum.</returns>
    public static bool BuildChestSettings(this ImGui gui, ProductionTable table, IOutputChest chest) {
        bool changed = false;

        using (gui.EnterRowWithHelpIcon(LSs.RangeAnalysisMinimumHint)) {
            gui.BuildText(LSs.RangeAnalysisMinimum, topOffset: 0.5f);
            DisplayAmount minimum = new(chest.rangeMin, chest.goods.target.flowUnitOfMeasure);

            if (gui.BuildFloatInput(minimum, TextBoxDisplayStyle.DefaultTextInput) && minimum.Value >= 0) {
                SetMinimum(chest, Math.Min(minimum.Value, chest.amount));
                changed = true;
            }
        }

        // A chest with a fixed target (minimum = amount) is the same when full, so it has no scenarios of its own.
        if (chest.rangeMin < chest.amount) {
            bool full = table.scenario?.IsFull(chest) == true;

            if (gui.BuildButton(full ? LSs.RangeAnalysisShowChestRequesting : LSs.RangeAnalysisShowChestFull)
                .WithTooltip(gui, LSs.RangeAnalysisShowChestToggledHint) && gui.CloseDropdown()) {

                table.ShowChestToggled(chest);
            }

            // With one chest that can be full, it requests alone in the nominal state.
            if (table.VariableChests().Skip(1).Any()
                && gui.BuildButton(LSs.RangeAnalysisShowAlone).WithTooltip(gui, LSs.RangeAnalysisShowAloneHint) && gui.CloseDropdown()) {

                table.ShowChestAlone(chest);
            }
        }

        return changed;
    }

    /// <summary>
    /// Builds the line "^max" under an amount in the range analysis mode: the worst case found over the analysed chest states. The
    /// nominal view shows at least the shown amount, because the nominal state is one of the analysed states. A worst case above the shown
    /// amount is darker than one that equals it. The tooltip describes the value, and a click shows the state that needs it.
    /// </summary>
    /// <remarks>The marker is "^", because the default font (Roboto) has no arrows.</remarks>
    /// <param name="table">The root table of the page that shows the amount.</param>
    /// <param name="sizing">The sizing that gives the value.</param>
    /// <param name="shown">The amount that the sheet shows.</param>
    /// <param name="maximum">The worst case.</param>
    /// <param name="source">The maximum of the analysis, with the state that produced it.</param>
    /// <param name="unit">The unit of the amounts.</param>
    /// <param name="isTotal"><see langword="true"/> if the amount is a total over rows, such as the flow of a table.</param>
    /// <param name="hint">If not <see langword="null"/>, a line of the tooltip that says how the worst case is computed.</param>
    /// <param name="negated">If <see langword="true"/>, the amounts are shown with the opposite sign, like the summary shows what a page makes.</param>
    /// <returns><see langword="true"/> if the player clicked the worst case, and the table shows its state.</returns>
    public static bool BuildRangeMaximum(this ImGui gui, ProductionTable table, RangeSizing sizing, float shown, float maximum, RangeMaximum source,
        UnitOfMeasure unit, bool isTotal, string? hint = null, bool negated = false) {

        float value = table.scenario == null ? MathF.Max(maximum, shown) : maximum;
        bool running = !sizing.isFinished || table.rangeAnalysis?.result.sizing != sizing;
        float sign = negated ? -1 : 1;
        string amount = DataUtils.FormatAmount(sign * value, unit);
        // A worst case that equals the shown amount is faint (light grey); a larger one is dark grey, so it stands out.
        SchemeColor color = amount == DataUtils.FormatAmount(sign * shown, unit) ? SchemeColor.GreyAlt : SchemeColor.BackgroundIconAlt;
        gui.BuildText("^" + amount + (running ? "…" : ""), TextBlockDisplayStyle.Centered with { Color = color });
        ButtonEvent evt = gui.BuildButton(gui.lastRect, SchemeColor.None, SchemeColor.Grey);

        if (evt == ButtonEvent.MouseOver) {
            string tooltip = LSs.RangeAnalysisMaximumHint.L(amount, sizing.stateCount);

            if (running) {
                tooltip += "\n" + LSs.RangeAnalysisMaximumRunning;
            }

            if (table.rangeAnalysis?.finishedResult?.witness != null) {
                // The sizing leaves unbalanced scenarios out (it has no plan for them).
                tooltip += "\n" + LSs.RangeAnalysisMaximumUnbalancedHint;
            }

            if (isTotal) {
                tooltip += "\n" + LSs.RangeAnalysisMaximumTotalHint;
            }

            if (hint != null) {
                tooltip += "\n" + hint;
            }

            gui.ShowTooltip(gui.lastRect, tooltip + "\n" + LSs.RangeAnalysisMaximumClick, 20f);
        }
        else if (evt == ButtonEvent.Click) {
            table.ShowScenario(sizing.CreateScenario(source));

            return true;
        }

        return false;
    }

    /// <summary>
    /// Sets the range of <paramref name="chest"/>. A single amount (<paramref name="min"/> is <see langword="null"/>) changes the maximum and
    /// keeps the minimum, limited to the new maximum.
    /// </summary>
    private static void SetRange(IOutputChest chest, float? min, float max) {
        switch (chest) {
            case ProductionLink link:
                link.RecordUndo().amount = max;

                if (min != null || link.amountMin > max) {
                    link.amountMin = min ?? max;
                }

                break;
            case GroupGoods goal:
                goal.RecordUndo().amount = max;

                if (min != null || goal.amountMin > max) {
                    goal.amountMin = min ?? max;
                }

                break;
        }
    }

    private static void SetMinimum(IOutputChest chest, float min) {
        switch (chest) {
            case ProductionLink link:
                link.RecordUndo().amountMin = min;
                break;
            case GroupGoods goal:
                goal.RecordUndo().amountMin = min;
                break;
        }
    }
}
