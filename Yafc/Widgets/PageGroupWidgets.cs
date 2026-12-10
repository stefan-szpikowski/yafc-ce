using System.Collections.Generic;
using System.Linq;
using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

public static class PageGroupWidgets {
    private static readonly IReadOnlyList<(LocalizableString0 option, LocalizableString0? tooltip)> AlgorithmOptions = [
        (LSs.GroupAlgorithmMatch, LSs.GroupAlgorithmMatchHint),
        (LSs.GroupAlgorithmOverproduction, LSs.GroupAlgorithmOverproductionHint),
        (LSs.GroupAlgorithmOverconsumption, LSs.GroupAlgorithmOverconsumptionHint),
    ];

    /// <summary>
    /// Draws the choice of the algorithm of a <see cref="GroupLink"/>, one option below another or all in a row, and returns
    /// <see langword="true"/> if the player chose another one.
    /// </summary>
    public static bool BuildGroupAlgorithm(this ImGui gui, LinkAlgorithm algorithm, out LinkAlgorithm newAlgorithm, bool inRow = false) {
        bool changed;
        int newIndex;

        if (inRow) {
            using (gui.EnterRow()) {
                changed = gui.BuildRadioGroup(AlgorithmOptions, (int)algorithm, out newIndex);
            }
        }
        else {
            changed = gui.BuildRadioGroup(AlgorithmOptions, (int)algorithm, out newIndex);
        }

        newAlgorithm = (LinkAlgorithm)newIndex;

        return changed;
    }

    /// <summary>
    /// Returns a placeholder for the name with the index <paramref name="index"/> in <see cref="BuildTextWithNames"/>. It is a character that
    /// localized texts and names do not contain.
    /// </summary>
    public static string NamePlaceholder(int index) => ((char)(0xE000 + index)).ToString();

    /// <summary>
    /// Draws <paramref name="text"/> in one line, with the <see cref="NamePlaceholder"/>s replaced by <paramref name="names"/> in the accent color,
    /// so that the names stand out without quotes.
    /// </summary>
    /// <param name="centered">If <see langword="true"/>, the line is centered in the available width.</param>
    public static void BuildTextWithNames(this ImGui gui, string text, Font? font, bool centered, params string[] names) {
        List<(string part, bool isName)> parts = [];
        int start = 0;

        for (int i = 0; i < text.Length; i++) {
            int index = text[i] - 0xE000;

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

            foreach (var (part, isName) in parts) {
                // PrimaryAlt is the accent color that stands out from the background in both the light and the dark theme.
                gui.BuildText(part, new TextBlockDisplayStyle(font, Color: isName ? SchemeColor.PrimaryAlt : SchemeColor.None));
            }
        }
    }

    /// <summary>
    /// Draws the line "Group <paramref name="group"/>" with the name of the group in the accent color, above texts about the group.
    /// </summary>
    public static void BuildGroupName(this ImGui gui, PageGroup group)
        => gui.BuildTextWithNames(LSs.GroupLinkGroup.L(NamePlaceholder(0)), null, false, group.name);

    /// <summary>
    /// Draws the settings of <paramref name="goods"/> in <paramref name="group"/>, for a menu: the name of the group, the algorithm and the goal.
    /// </summary>
    public static void BuildGroupGoodsSettings(this ImGui gui, PageGroup group, IObjectWithQuality<Goods> goods) {
        gui.BuildGroupName(group);
        gui.BuildText(LSs.GroupLinkDropdownLinked.L(goods.target.locName), TextBlockDisplayStyle.WrappedText);
        // The menu may stay open while the group solves again, so it shows the settings, not the link of the last solve.
        GroupGoods? settings = group.GetGoods(goods);
        LinkAlgorithm algorithm = settings?.algorithm ?? LinkAlgorithm.Match;
        float goal = settings?.amount ?? 0;

        gui.BuildText(LSs.GroupLinkAlgorithm);

        if (gui.BuildGroupAlgorithm(algorithm, out var newAlgorithm)) {
            group.SetGoods(goods, newAlgorithm, goal);
        }

        using (gui.EnterRowWithHelpIcon(LSs.GroupLinkGoalHint)) {
            gui.BuildText(LSs.GroupLinkGoal, topOffset: 0.5f);
            DisplayAmount amount = new(goal, goods.target.flowUnitOfMeasure);

            if (gui.BuildFloatInput(amount, TextBoxDisplayStyle.DefaultTextInput)) {
                group.SetGoods(goods, algorithm, amount.Value);
            }
        }
    }

    /// <summary>
    /// Returns the name of <paramref name="algorithm"/>, as the choice of <see cref="BuildGroupAlgorithm"/> shows it.
    /// </summary>
    public static string AlgorithmName(LinkAlgorithm algorithm) => AlgorithmOptions[(int)algorithm].option;
}
