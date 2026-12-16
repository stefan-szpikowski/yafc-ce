using System;
using System.Collections.Generic;
using System.Linq;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

public static class PageGroupWidgets {
    /// <summary>The options for each <see cref="LinkAlgorithm"/>, in the order of its values.</summary>
    private static readonly IReadOnlyList<(LocalizableString0 option, LocalizableString0? tooltip)> AlgorithmOptions = [
        (LSs.GroupAlgorithmMatch, LSs.GroupAlgorithmMatchHint),
        (LSs.GroupAlgorithmOverproduction, LSs.GroupAlgorithmOverproductionHint),
        (LSs.GroupAlgorithmOverconsumption, LSs.GroupAlgorithmOverconsumptionHint),
    ];

    /// <summary>
    /// Draws the choice of the algorithm of a <see cref="GroupLink"/>, one option below another, and returns <see langword="true"/> if the
    /// player chose another one.
    /// </summary>
    public static bool BuildGroupAlgorithm(this ImGui gui, LinkAlgorithm algorithm, out LinkAlgorithm newAlgorithm) {
        bool changed = gui.BuildRadioGroup(AlgorithmOptions, (int)algorithm, out int newIndex);
        newAlgorithm = (LinkAlgorithm)newIndex;

        return changed;
    }

    /// <summary>
    /// Returns the name of <paramref name="algorithm"/>, as the choice of <see cref="BuildGroupAlgorithm"/> shows it.
    /// </summary>
    public static string AlgorithmName(LinkAlgorithm algorithm) => AlgorithmOptions[(int)algorithm].option;

    /// <summary>Draws <paramref name="text"/> in one line, with <paramref name="name"/> in it in the accent color.</summary>
    public static void BuildTextWithName(this ImGui gui, LocalizableString1 text, string name) => BuildTextWithNames(gui, text, null, centered: false, name);

    /// <summary>Draws <paramref name="text"/> as a centered header, with <paramref name="names"/> in it in the accent color.</summary>
    public static void BuildHeaderWithNames(this ImGui gui, LocalizableString text, params string[] names)
        => BuildTextWithNames(gui, text, Font.header, centered: true, names);

    /// <summary>
    /// Draws <paramref name="localizableText"/> in one line, with its parameters replaced by <paramref name="names"/> in the accent color, so that
    /// the names stand out without quotes.
    /// </summary>
    private static void BuildTextWithNames(ImGui gui, LocalizableString localizableText, Font? font, bool centered, params string[] names) {
        // The first of the characters that mark the places of the names. They are for private use, so localized texts do not contain them.
        const char firstPlaceholder = '\uE000';
        string text = localizableText.Localize([.. names.Select((_, i) => (char)(firstPlaceholder + i))]);
        List<(string part, bool isName)> parts = [];
        int start = 0;

        for (int i = 0; i < text.Length; i++) {
            int index = text[i] - firstPlaceholder;

            if (index >= 0 && index < names.Length) {
                parts.Add((text[start..i], false));
                parts.Add((names[index], true));
                start = i + 1;
            }
        }

        parts.Add((text[start..], false));
        parts.RemoveAll(p => p.part.Length == 0);

        using (gui.EnterRow(0f)) {
            if (centered) {
                float width = parts.Sum(p => gui.GetTextDimensions(out _, p.part, font).X);
                _ = gui.AllocateRect((gui.width - width) / 2, 0f);
            }

            foreach ((string part, bool isName) in parts) {
                // PrimaryAlt is the accent color that stands out from the background in both the light and the dark theme.
                gui.BuildText(part, new TextBlockDisplayStyle(font, Color: isName ? SchemeColor.PrimaryAlt : SchemeColor.None));
            }
        }
    }

    /// <summary>
    /// Draws the line "Group <paramref name="group"/>" with the name of the group in the accent color, above texts about the group.
    /// </summary>
    public static void BuildGroupName(this ImGui gui, PageGroup group)
        => gui.BuildTextWithName(LSs.GroupLinkGroup, group.name);

    /// <summary>
    /// Draws what a page exchanges with its group through <paramref name="link"/>, for a tooltip: the name of the group, whether the group
    /// balances the goods or imports or exports them, and how much the pages of the group give and take.
    /// </summary>
    /// <param name="usedHere"><see langword="true"/> if the tooltip is for goods that the page uses, <see langword="false"/> if it makes them.</param>
    public static void BuildGroupLinkInfo(this ImGui gui, GroupLink link, bool usedHere) {
        gui.BuildGroupName(link.group);
        string text = link.isConstraint ? (usedHere ? LSs.GroupLinkMadeBy : LSs.GroupLinkUsedBy)
            : link.flags.HasFlags(ProductionLink.Flags.HasProduction) ? LSs.GroupLinkExported : LSs.GroupLinkImported;
        gui.BuildText(text, TextBlockDisplayStyle.WrappedText);
        gui.BuildGroupLinkFlows(link);
        gui.AllocateSpacing();
    }

    /// <summary>
    /// Draws how much the pages of the group give to <paramref name="link"/> and take from it, and, if the group does not balance them, how
    /// much goes out of the group or comes from outside it, besides the goal.
    /// </summary>
    public static void BuildGroupLinkFlows(this ImGui gui, GroupLink link) {
        if (!link.isConstraint) {
            return;
        }

        UnitOfMeasure unit = link.goods.target.flowUnitOfMeasure;
        gui.BuildText(LSs.GroupLinkFlows.L(DataUtils.FormatAmount(link.made, unit), DataUtils.FormatAmount(link.used, unit)), TextBlockDisplayStyle.WrappedText);

        if (link.excess > 0) {
            gui.BuildText(LSs.GroupLinkSurplus.L(DataUtils.FormatAmount(link.excess, unit)), TextBlockDisplayStyle.WrappedText);
        }
        else if (link.excess < 0) {
            gui.BuildText(LSs.GroupLinkShortage.L(DataUtils.FormatAmount(-link.excess, unit)), TextBlockDisplayStyle.WrappedText);
        }
    }

    /// <summary>Returns the tooltip of the <see cref="GroupLink.excess"/> of a group link: what goes out of the group unused or comes from outside.</summary>
    public static string ExcessHint(GroupLink link) {
        string amount = DataUtils.FormatAmount(MathF.Abs(link.excess), link.goods.target.flowUnitOfMeasure);

        return link.excess > 0 ? LSs.GroupExcessSurplus.L(amount)
            : link.excess < 0 ? LSs.GroupExcessShortage.L(amount)
            : link.algorithm == LinkAlgorithm.AllowOverConsumption ? LSs.GroupExcessNoShortage : LSs.GroupExcessNoSurplus;
    }

    /// <summary>
    /// Draws the settings of <paramref name="goods"/> in <paramref name="group"/>, for a menu: the name of the group, the algorithm and the goal.
    /// </summary>
    public static void BuildGroupGoodsSettings(this ImGui gui, PageGroup group, IObjectWithQuality<Goods> goods) {
        gui.BuildGroupName(group);
        gui.BuildText(LSs.GroupLinkDropdownLinked.L(goods.target.locName), TextBlockDisplayStyle.WrappedText);
        // The menu may stay open while the group solves again, so it shows the settings, not the link of the last solve.
        GroupGoods? settings = group.GetSettings(goods);
        LinkAlgorithm algorithm = settings?.algorithm ?? LinkAlgorithm.Match;
        float goal = settings?.amount ?? 0;

        gui.BuildText(LSs.GroupLinkAlgorithm);

        if (gui.BuildGroupAlgorithm(algorithm, out LinkAlgorithm newAlgorithm)) {
            group.SetSettings(goods, newAlgorithm, goal);
        }

        using (gui.EnterRowWithHelpIcon(LSs.GroupLinkGoalHint)) {
            gui.BuildText(LSs.GroupLinkGoal, topOffset: 0.5f);
            DisplayAmount amount = new(goal, goods.target.flowUnitOfMeasure);

            if (gui.BuildFloatInput(amount, TextBoxDisplayStyle.DefaultTextInput)) {
                group.SetSettings(goods, algorithm, amount.Value);
            }
        }

        if (settings != null && ChestTable(group, settings) is ProductionTable table && gui.BuildChestSettings(table, settings)) {
            gui.Rebuild();
        }
    }

    /// <summary>
    /// Draws <paramref name="goods"/> of <paramref name="group"/> with the goal of the group, which the player can edit: a chest in the output
    /// chest mode, or else an amount. A right click removes the goal; the goods stay linked in the group, with their algorithm. The caller handles
    /// a left click.
    /// </summary>
    public static GoodsWithAmountEvent BuildGroupGoal(this ImGui gui, PageGroup group, IObjectWithQuality<Goods> goods, SchemeColor iconColor,
        ObjectTooltipOptions tooltipOptions, bool allowScroll = true) {

        GroupGoods? settings = group.GetSettings(goods);
        LinkAlgorithm algorithm = settings?.algorithm ?? LinkAlgorithm.Match;
        GoodsWithAmountEvent evt;

        if (settings != null && ChestTable(group, settings) is ProductionTable table) {
            evt = gui.BuildChest(table, settings, iconColor, tooltipOptions);
        }
        else {
            DisplayAmount amount = new(settings?.amount ?? 0, goods.target.flowUnitOfMeasure);
            evt = gui.BuildFactorioObjectWithEditableAmount(goods, amount, ButtonDisplayStyle.ProductionTableScaled(iconColor), allowScroll,
                tooltipOptions);

            if (evt == GoodsWithAmountEvent.TextEditing && amount.Value != 0) {
                group.SetSettings(goods, algorithm, amount.Value);
            }
        }

        if (evt == GoodsWithAmountEvent.RightButtonClick && settings?.amount is not (null or 0)) {
            group.SetSettings(goods, algorithm, 0);
        }

        return evt;
    }

    /// <summary>
    /// Returns the root table of a page of <paramref name="group"/>, for the output chest mode of the group: its pages share the mode, so any of
    /// them shows the chests of the group's goals.
    /// </summary>
    public static ProductionTable? ChestModeTable(PageGroup group) => group.rootTables.FirstOrDefault();

    /// <summary>
    /// Returns the table that shows <paramref name="goal"/> of <paramref name="group"/> as an output chest (see <see cref="ChestModeTable"/>), or
    /// <see langword="null"/> if it is not a chest.
    /// </summary>
    public static ProductionTable? ChestTable(PageGroup group, GroupGoods goal) => ChestModeTable(group) is ProductionTable table && table.IsChest(goal) ? table : null;
}
