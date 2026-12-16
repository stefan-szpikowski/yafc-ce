using Yafc.Model;
using Yafc.UI;

namespace Yafc;

/// <summary>
/// Draws the amounts that go beyond what links require: a surplus that goes out unused, or a shortage that comes from outside.
/// </summary>
public static class ExcessWidgets {
    /// <summary>The color of an excess amount: magenta, in the same shade in both themes, which is readable on the background of both.</summary>
    public static SchemeColor ExcessColor => Preferences.Instance.darkMode ? SchemeColor.MagentaAlt : SchemeColor.Magenta;

    /// <summary>
    /// Draws a line with an excess amount below goods, with its tooltip: positive for a surplus, negative for a shortage. No excess (0) is faint
    /// magenta.
    /// </summary>
    public static void BuildExcess(this ImGui gui, float amount, UnitOfMeasure unit, string tooltip) {
        SchemeColor color = amount == 0 ? SchemeColor.ExcessFaint : ExcessColor;
        gui.BuildText(DataUtils.FormatAmount(amount, unit), TextBlockDisplayStyle.Centered with { Color = color });
        gui.AddTooltip(tooltip);
    }
}
