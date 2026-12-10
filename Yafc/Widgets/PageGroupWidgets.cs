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
    /// Draws the choice of the algorithm of a <see cref="GroupLink"/> in a row, and returns <see langword="true"/> if the player chose another one.
    /// </summary>
    public static bool BuildGroupAlgorithm(this ImGui gui, LinkAlgorithm algorithm, out LinkAlgorithm newAlgorithm) {
        bool changed;
        int newIndex;

        using (gui.EnterRow()) {
            changed = gui.BuildRadioGroup(AlgorithmOptions, (int)algorithm, out newIndex);
        }

        newAlgorithm = (LinkAlgorithm)newIndex;

        return changed;
    }

    /// <summary>
    /// Returns the name of <paramref name="algorithm"/>, as the choice of <see cref="BuildGroupAlgorithm"/> shows it.
    /// </summary>
    public static string AlgorithmName(LinkAlgorithm algorithm) => AlgorithmOptions[(int)algorithm].option;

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
                gui.BuildText(part, new TextBlockDisplayStyle(font, Color: isName ? SchemeColor.Primary : SchemeColor.None));
            }
        }
    }
}
