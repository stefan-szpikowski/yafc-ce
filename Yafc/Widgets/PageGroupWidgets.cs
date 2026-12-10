using System.Collections.Generic;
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
    /// Returns the name of <paramref name="algorithm"/>, as the choice of <see cref="BuildGroupAlgorithm"/> shows it.
    /// </summary>
    public static string AlgorithmName(LinkAlgorithm algorithm) => AlgorithmOptions[(int)algorithm].option;
}
