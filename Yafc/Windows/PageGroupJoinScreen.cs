using Yafc.I18n;
using Yafc.Model;
using Yafc.UI;

namespace Yafc;

/// <summary>
/// Shows what joining a page to a group changes (<see cref="PageGroupJoin"/>), so that the player chooses it before the page joins.
/// </summary>
public class PageGroupJoinScreen : PseudoScreen {
    private readonly PageGroupJoin join;
    private readonly ScrollArea choices;

    private PageGroupJoinScreen(PageGroupJoin join) : base(60f) {
        this.join = join;
        choices = new ScrollArea(40f, BuildChoices, default, true);
    }

    /// <summary>
    /// Joins <paramref name="page"/> to <paramref name="group"/> at once if that changes nothing on the page, or shows the choices first.
    /// </summary>
    public static void Show(ProjectPage page, PageGroup group) {
        PageGroupJoin join = new(page, group);

        if (join.links.Count == 0 && join.desiredProducts.Count == 0 && join.linkedGoods.Count == 0) {
            join.Apply();
        }
        else {
            MainScreen.Instance.ShowPseudoScreen(new PageGroupJoinScreen(join));
        }
    }

    public override void Build(ImGui gui) {
        BuildHeader(gui, LSs.GroupJoinHeader.L(join.group.name, join.page.name));
        choices.Build(gui);

        using (gui.EnterRow(0.5f, RectAllocator.RightRow)) {
            if (gui.BuildButton(LSs.GroupJoin)) {
                ReturnPressed();
            }

            if (gui.BuildButton(LSs.Cancel, SchemeColor.Grey)) {
                Close();
            }
        }
    }

    private void BuildChoices(ImGui gui) {
        gui.spacing = 0.5f;

        if (join.links.Count > 0) {
            gui.BuildText(LSs.GroupJoinLinks, Font.subheader);

            foreach (var choice in join.links) {
                string? algorithm = choice.link.algorithm == LinkAlgorithm.Match ? null : PageGroupWidgets.AlgorithmName(choice.link.algorithm);
                _ = gui.BuildFactorioObjectButtonWithText(choice.link.goods, algorithm);

                using (gui.EnterRow()) {
                    if (gui.BuildRadioButton(LSs.GroupJoinLinkInGroup, choice.linkInGroup)) {
                        choice.linkInGroup = true;
                    }

                    if (gui.BuildRadioButton(LSs.GroupJoinKeepOnPage, !choice.linkInGroup)) {
                        choice.linkInGroup = false;
                    }
                }
            }
        }

        if (join.desiredProducts.Count > 0) {
            gui.BuildText(LSs.GroupJoinDesiredProducts, Font.subheader);

            foreach (var choice in join.desiredProducts) {
                BuildDesiredProduct(gui, choice);
            }
        }

        if (join.linkedGoods.Count > 0) {
            gui.BuildText(LSs.GroupJoinLinkedGoods, Font.subheader);

            foreach (var choice in join.linkedGoods) {
                _ = gui.BuildFactorioObjectButtonWithText(choice.goods, choice.onlyThisPage ? LSs.GroupJoinOnlyThisPage : null);

                if (gui.BuildGroupAlgorithm(choice.algorithm, out var newAlgorithm, inRow: true)) {
                    choice.algorithm = newAlgorithm;
                }

                if (choice.existingGroupGoal != null) {
                    using (gui.EnterRowWithHelpIcon(LSs.GroupJoinExistingGoalHint, false)) {
                        gui.BuildText(LSs.GroupLinkGoal, topOffset: 0.5f);
                        DisplayAmount amount = new(choice.groupGoal, choice.goods.target.flowUnitOfMeasure);

                        if (gui.BuildFloatInput(amount, TextBoxDisplayStyle.DefaultTextInput)) {
                            choice.groupGoal = amount.Value;
                        }
                    }
                }
            }
        }
    }

    private static void BuildDesiredProduct(ImGui gui, PageGroupJoin.DesiredProductChoice choice) {
        UnitOfMeasure unit = choice.link.flowUnitOfMeasure;
        bool product = choice.link.amount > 0;
        string groupAmount = DataUtils.FormatAmount(choice.groupAmount, unit);
        string info = DataUtils.FormatAmount(choice.link.amount, unit) + ", " + (product ? LSs.GroupJoinGroupUses.L(groupAmount) : LSs.GroupJoinGroupMakes.L(groupAmount));

        if (choice.ungroupedAmount > 0) {
            string amount = DataUtils.FormatAmount(choice.ungroupedAmount, unit);
            info += ", " + (product ? LSs.GroupJoinUngroupedUse.L(amount) : LSs.GroupJoinUngroupedMake.L(amount));
        }

        if (choice.existingGroupGoal is float goal) {
            info += ", " + LSs.GroupJoinExistingGoal.L(DataUtils.FormatAmount(goal, unit));
        }

        _ = gui.BuildFactorioObjectButtonWithText(choice.link.goods, info);

        using (gui.EnterRow()) {
            if (gui.BuildRadioButton(LSs.GroupJoinDropLinkInGroup, choice.action == PageGroupJoin.DesiredProductAction.LinkInGroup)) {
                choice.action = PageGroupJoin.DesiredProductAction.LinkInGroup;
            }

            string groupGoal = choice.existingGroupGoal == null ? LSs.GroupJoinDropAddGoal : LSs.GroupJoinDropUpdateGoal;

            if (gui.BuildRadioButton(groupGoal, choice.action == PageGroupJoin.DesiredProductAction.GroupGoal)) {
                choice.action = PageGroupJoin.DesiredProductAction.GroupGoal;
            }

            if (choice.action == PageGroupJoin.DesiredProductAction.GroupGoal) {
                DisplayAmount amount = new(choice.groupGoal, unit);

                if (gui.BuildFloatInput(amount, TextBoxDisplayStyle.DefaultTextInput)) {
                    choice.groupGoal = amount.Value;
                }
            }

            if (gui.BuildRadioButton(LSs.GroupJoinKeepDesiredProduct, choice.action == PageGroupJoin.DesiredProductAction.Keep)) {
                choice.action = PageGroupJoin.DesiredProductAction.Keep;
            }
        }
    }

    protected override void ReturnPressed() {
        join.Apply();
        Close();
    }
}
