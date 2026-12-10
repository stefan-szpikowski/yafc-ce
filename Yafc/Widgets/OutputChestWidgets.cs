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
